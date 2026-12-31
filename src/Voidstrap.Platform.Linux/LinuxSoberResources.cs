using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Voidstrap.Platform.Linux;

public readonly record struct LinuxSoberScope(string Unit, string CgroupDirectory);

public static partial class LinuxSoberResources
{
	private const string SoberScopePrefix = "app-flatpak-org.vinegarhq.Sober";
	private const string MocktailScopePrefix = "app-flatpak-space.bigrat.mocktail";
	private const string CgroupRoot = "/sys/fs/cgroup";
	private const int CpuSetBytes = 128;
	private const int CommandTimeoutMilliseconds = 5000;

	private const long HostScopeCacheMilliseconds = 5000;

	private static readonly Lazy<string?> Systemctl = new(() => new Voidstrap.Core.SystemProcessService().FindExecutable("systemctl"));

	private static readonly Lazy<string?> FlatpakSpawn = new(() => new Voidstrap.Core.SystemProcessService().FindExecutable("flatpak-spawn"));

	private static readonly Lazy<string?> Ionice = new(() => new Voidstrap.Core.SystemProcessService().FindExecutable("ionice"));

	private static readonly Lazy<bool> HostSupport = new(() => RunHost(["sh", "-c", "test -f /sys/fs/cgroup/cgroup.controllers && command -v systemctl >/dev/null && command -v taskset >/dev/null"], out _, 3000));

	private static readonly Lazy<bool> HostTaskset = new(() => RunHost(["sh", "-c", "command -v taskset >/dev/null"], out _, 3000));

	private static int[]? _startupCpus;

	private static readonly object HostScopeSync = new();

	private static LinuxSoberScope? _hostScope;

	private static long _hostScopeCheckedAt = long.MinValue;

	public static bool IsSupported => HostSystem.UsesLinuxHost
		&& (LinuxFlatpakHost.IsSandboxed
			? HostSupport.Value
			: File.Exists(Path.Combine(CgroupRoot, "cgroup.controllers")) && !string.IsNullOrWhiteSpace(Systemctl.Value));

	private static bool IsManagedScopeUnit(string unit) =>
		(unit.StartsWith(SoberScopePrefix, StringComparison.Ordinal) || unit.StartsWith(MocktailScopePrefix, StringComparison.Ordinal))
		&& unit.EndsWith(".scope", StringComparison.Ordinal);

	public static IReadOnlyList<int> GetAllManagedProcessIds()
	{
		HashSet<int> processIds = new(LinuxSoberProcessProbe.GetSandboxProcessIds());
		foreach (int mocktailPid in LinuxMocktailRuntimeProvider.GetMocktailProcessIds())
			processIds.Add(mocktailPid);
		return [.. processIds];
	}

	public static bool TryGetScope(out LinuxSoberScope scope)
	{
		if (LinuxFlatpakHost.IsSandboxed)
			return TryGetHostScope(out scope);

		scope = default;
		foreach (int processId in GetAllManagedProcessIds())
		{
			string? path = ReadUnifiedCgroupPath(processId);
			if (path is null)
				continue;
			string unit = Path.GetFileName(path);
			if (!IsManagedScopeUnit(unit))
				continue;
			scope = new LinuxSoberScope(unit, CgroupRoot + path);
			return Directory.Exists(scope.CgroupDirectory);
		}
		return false;
	}

	private static bool TryGetHostScope(out LinuxSoberScope scope)
	{
		lock (HostScopeSync)
		{
			long now = Environment.TickCount64;
			if (_hostScopeCheckedAt != long.MinValue && now - _hostScopeCheckedAt < HostScopeCacheMilliseconds)
			{
				scope = _hostScope ?? default;
				return _hostScope.HasValue;
			}

			_hostScopeCheckedAt = now;
			_hostScope = null;
			scope = default;
			if (!RunHost(["systemctl", "--user", "list-units", "--type=scope", "--state=running", "--plain", "--no-legend", "--no-pager", SoberScopePrefix + "*", MocktailScopePrefix + "*"], out string units))
				return false;

			foreach (string line in units.Split('\n'))
			{
				string unit = line.Trim().Split(' ', 2)[0];
				if (!IsManagedScopeUnit(unit))
					continue;
				if (!RunHost(["systemctl", "--user", "show", "--property=ControlGroup", "--value", unit], out string group))
					continue;
				group = group.Trim();
				if (!group.StartsWith('/'))
					continue;
				scope = new LinuxSoberScope(unit, CgroupRoot + group);
				_hostScope = scope;
				return true;
			}

			return false;
		}
	}

	private static void StopTimedOutProcess(Process process)
	{
		try
		{
			if (!process.HasExited)
				process.Kill(entireProcessTree: true);
		}
		catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
		{
		}

		try
		{
			process.WaitForExit(1000);
		}
		catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
		{
		}
	}

	private static bool RunHost(IReadOnlyList<string> arguments, out string output, int timeoutMilliseconds = CommandTimeoutMilliseconds)
	{
		output = "";
		string? spawn = FlatpakSpawn.Value;
		if (string.IsNullOrWhiteSpace(spawn))
			return false;

		ProcessStartInfo startInfo = new(spawn)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		startInfo.ArgumentList.Add("--host");
		startInfo.ArgumentList.Add("--directory=/");
		foreach (string argument in arguments)
			startInfo.ArgumentList.Add(argument);

		try
		{
			using Process? process = Process.Start(startInfo);
			if (process is null)
				return false;
			Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
			Task<string> standardError = process.StandardError.ReadToEndAsync();
			if (!process.WaitForExit(timeoutMilliseconds))
			{
				StopTimedOutProcess(process);
				output = "the host command did not answer in time";
				return false;
			}
			if (process.ExitCode == 0)
			{
				output = standardOutput.Wait(1000) ? standardOutput.Result : "";
				return true;
			}
			output = standardError.Wait(1000) ? standardError.Result.Trim() : "";
			return false;
		}
		catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
		{
			output = ex.Message;
			return false;
		}
	}

	public static IReadOnlyList<int> GetProcessIds(LinuxSoberScope scope)
	{
		if (!LinuxFlatpakHost.IsSandboxed)
		{
			if (!string.IsNullOrWhiteSpace(scope.CgroupDirectory))
			{
				try
				{
					string procsFile = Path.Combine(scope.CgroupDirectory, "cgroup.procs");
					if (File.Exists(procsFile))
					{
						List<int> scoped = [];
						foreach (string line in File.ReadLines(procsFile))
						{
							if (int.TryParse(line.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
								scoped.Add(pid);
						}
						if (scoped.Count > 0)
							return scoped;
					}
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
				}
			}
			return GetAllManagedProcessIds();
		}

		List<int> processIds = [];
		if (RunHost(["cat", Path.Combine(scope.CgroupDirectory, "cgroup.procs")], out string output))
		{
			foreach (string line in output.Split('\n'))
			{
				if (int.TryParse(line.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int processId))
					processIds.Add(processId);
			}
		}
		return processIds;
	}

	private const int IoprioClassShift = 13;
	private const int IoprioDataMask = 0x1fff;
	private const int IoprioClassNone = 0;
	private const int IoprioClassRealtime = 1;
	private const int IoprioClassBestEffort = 2;
	private const int IoprioClassIdle = 3;

	private static bool RunIonice(IReadOnlyList<string> arguments, out string output)
	{
		output = "";
		if (LinuxFlatpakHost.IsSandboxed)
		{
			List<string> hostArguments = ["ionice", .. arguments];
			return RunHost(hostArguments, out output, 1500);
		}

		string? ionice = Ionice.Value;
		if (string.IsNullOrWhiteSpace(ionice))
			return false;

		ProcessStartInfo startInfo = new(ionice)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		foreach (string argument in arguments)
			startInfo.ArgumentList.Add(argument);

		try
		{
			using Process? process = Process.Start(startInfo);
			if (process is null)
				return false;
			Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
			Task<string> standardError = process.StandardError.ReadToEndAsync();
			if (!process.WaitForExit(1500))
			{
				try
				{
					process.Kill(entireProcessTree: true);
				}
				catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
				{
				}
				try
				{
					process.WaitForExit(1000);
				}
				catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
				{
				}
				return false;
			}

			output = standardOutput.Wait(1000) ? standardOutput.Result : "";
			if (process.ExitCode == 0)
				return true;
			if (output.Length == 0 && standardError.Wait(1000))
				output = standardError.Result.Trim();
			return false;
		}
		catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
		{
			output = ex.Message;
			return false;
		}
	}

	private static bool TryParseIoPriority(string output, out int encoded)
	{
		encoded = 0;
		string text = output.ToLowerInvariant();
		int priorityClass =
			text.Contains("realtime", StringComparison.Ordinal) ? IoprioClassRealtime
			: text.Contains("best-effort", StringComparison.Ordinal) ? IoprioClassBestEffort
			: text.Contains("idle", StringComparison.Ordinal) ? IoprioClassIdle
			: text.Contains("none", StringComparison.Ordinal) ? IoprioClassNone
			: -1;
		if (priorityClass < 0)
			return false;

		int data = 0;
		int priorityIndex = text.IndexOf("prio ", StringComparison.Ordinal);
		if (priorityIndex >= 0)
		{
			string remainder = text[(priorityIndex + 5)..].TrimStart();
			int length = 0;
			while (length < remainder.Length && char.IsDigit(remainder[length]))
				length++;
			if (length == 0 || !int.TryParse(remainder.AsSpan(0, length), NumberStyles.None, CultureInfo.InvariantCulture, out data))
				return false;
		}
		else if (priorityClass is IoprioClassRealtime or IoprioClassBestEffort)
		{
			return false;
		}

		if (priorityClass == IoprioClassIdle)
			data = 0;
		if (data < 0 || data > IoprioDataMask)
			return false;
		encoded = (priorityClass << IoprioClassShift) | data;
		return true;
	}

	public static IReadOnlyList<int> GetThreadIds(int processId)
	{
		if (processId <= 0)
			return [];

		if (LinuxFlatpakHost.IsSandboxed)
		{
			string command =
				"for entry in /proc/$1/task/*; do "
				+ "[ -d \"$entry\" ] || continue; "
				+ "printf '%s\\n' \"${entry##*/}\"; "
				+ "done";
			if (!RunHost(["sh", "-c", command, "sh", processId.ToString(CultureInfo.InvariantCulture)], out string output))
				return [];

			return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
				.Select(raw => int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int tid) ? tid : 0)
				.Where(tid => tid > 0)
				.Distinct()
				.Order()
				.ToArray();
		}

		string taskRoot = "/proc/" + processId.ToString(CultureInfo.InvariantCulture) + "/task";
		try
		{
			return Directory.EnumerateDirectories(taskRoot)
				.Select(path => int.TryParse(Path.GetFileName(path), NumberStyles.None, CultureInfo.InvariantCulture, out int tid) ? tid : 0)
				.Where(tid => tid > 0)
				.Distinct()
				.Order()
				.ToArray();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return [];
		}
	}

	public static bool TryGetIoPriority(int processId, out int encoded)
	{
		encoded = 0;
		if (!HostSystem.UsesLinuxHost || processId <= 0)
			return false;
		if (!RunIonice(["-p", processId.ToString(CultureInfo.InvariantCulture)], out string output))
			return false;
		return TryParseIoPriority(output, out encoded);
	}

	public static bool TrySetIoPriority(int processId, int encoded)
	{
		if (!HostSystem.UsesLinuxHost || processId <= 0)
			return false;
		int priorityClass = (encoded >> IoprioClassShift) & 0x7;
		int data = encoded & IoprioDataMask;
		if (priorityClass is < IoprioClassNone or > IoprioClassIdle)
			return false;

		List<string> arguments = ["-c", priorityClass.ToString(CultureInfo.InvariantCulture)];
		if (priorityClass is IoprioClassRealtime or IoprioClassBestEffort)
		{
			if (data > 7)
				return false;
			arguments.Add("-n");
			arguments.Add(data.ToString(CultureInfo.InvariantCulture));
		}
		arguments.Add("-p");
		arguments.Add(processId.ToString(CultureInfo.InvariantCulture));
		return RunIonice(arguments, out _);
	}

	public static bool TrySetBestEffortIoPriority(IReadOnlyList<int> processIds, int priority = 0)
	{
		if (!HostSystem.UsesLinuxHost || processIds.Count == 0)
			return false;
		int clamped = Math.Clamp(priority, 0, 7);
		int encoded = (IoprioClassBestEffort << IoprioClassShift) | clamped;
		bool applied = false;
		foreach (int processId in processIds)
		{
			if (processId > 0 && TrySetIoPriority(processId, encoded))
				applied = true;
		}
		return applied;
	}

	private static string FormatMask(byte[] mask)
	{
		StringBuilder builder = new();
		for (int index = mask.Length - 1; index >= 0; index--)
			builder.Append(mask[index].ToString("x2", CultureInfo.InvariantCulture));
		string hex = builder.ToString().TrimStart('0');
		return hex.Length == 0 ? "0" : hex;
	}

	private static byte[]? ParseMask(string hex)
	{
		hex = hex.Replace(",", "", StringComparison.Ordinal).Trim();
		if (hex.Length == 0 || hex.Length > CpuSetBytes * 2)
			return null;
		if (hex.Length % 2 == 1)
			hex = "0" + hex;
		byte[] mask = new byte[CpuSetBytes];
		for (int index = 0; index < hex.Length / 2; index++)
		{
			if (!byte.TryParse(hex.AsSpan(hex.Length - (index + 1) * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte value))
				return null;
			mask[index] = value;
		}
		return mask;
	}

	public static bool TrySetProperties(LinuxSoberScope scope, IReadOnlyList<string> assignments, out string error)
	{
		error = "";
		if (LinuxFlatpakHost.IsSandboxed)
		{
			if (assignments.Count == 0)
			{
				error = "no properties were requested";
				return false;
			}
			List<string> hostArguments = ["systemctl", "--user", "set-property", "--runtime", scope.Unit, .. assignments];
			if (RunHost(hostArguments, out string output))
				return true;
			error = output.Length == 0 ? "systemctl failed on the host" : output;
			return false;
		}

		string? systemctl = Systemctl.Value;
		if (string.IsNullOrWhiteSpace(systemctl) || assignments.Count == 0)
		{
			error = "systemctl is unavailable";
			return false;
		}

		ProcessStartInfo startInfo = new(systemctl)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		startInfo.ArgumentList.Add("--user");
		startInfo.ArgumentList.Add("set-property");
		startInfo.ArgumentList.Add("--runtime");
		startInfo.ArgumentList.Add(scope.Unit);
		foreach (string assignment in assignments)
			startInfo.ArgumentList.Add(assignment);

		try
		{
			using Process? process = Process.Start(startInfo);
			if (process is null)
			{
				error = "systemctl could not start";
				return false;
			}
			Task<string> errorText = process.StandardError.ReadToEndAsync();
			_ = process.StandardOutput.ReadToEndAsync();
			if (!process.WaitForExit(CommandTimeoutMilliseconds))
			{
				StopTimedOutProcess(process);
				error = "systemctl did not answer in time";
				return false;
			}
			if (process.ExitCode == 0)
				return true;
			error = errorText.Wait(1000) ? errorText.Result.Trim() : "systemctl failed";
			return false;
		}
		catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
		{
			error = ex.Message;
			return false;
		}
	}

	private static string? GetCgroupPropertyFile(string property) => property switch
	{
		"CPUWeight" => "cpu.weight",
		"IOWeight" => "io.weight",
		"MemoryHigh" => "memory.high",
		_ => null,
	};

	private static string NormalizeCgroupPropertyValue(string property, string raw)
	{
		raw = raw.Trim();
		if (property.Equals("MemoryHigh", StringComparison.OrdinalIgnoreCase) && raw.Equals("max", StringComparison.OrdinalIgnoreCase))
			return "infinity";

		if (property.Equals("IOWeight", StringComparison.OrdinalIgnoreCase))
		{
			foreach (string line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
				if (
					parts.Length >= 2
					&& parts[0].Equals("default", StringComparison.OrdinalIgnoreCase)
					&& int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int weight)
					&& weight is >= 1 and <= 10000
				)
					return weight.ToString(CultureInfo.InvariantCulture);
			}
			throw new InvalidDataException("The default I/O weight could not be parsed from cgroup v2 io.weight");
		}

		return raw;
	}

	/// <summary>Reads the original cgroup v2 values used by the resource optimizer.</summary>
	public static Dictionary<string, string> ReadProperties(
		LinuxSoberScope scope,
		IReadOnlyList<string> propertyNames,
		out List<string> failures
	)
	{
		Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
		failures = [];

		List<(string Property, string Path)> requested = [];
		foreach (string property in propertyNames)
		{
			string? fileName = GetCgroupPropertyFile(property);
			if (fileName == null)
			{
				failures.Add(property + ": unsupported cgroup property");
				continue;
			}
			requested.Add((property, Path.Combine(scope.CgroupDirectory, fileName)));
		}

		if (LinuxFlatpakHost.IsSandboxed)
		{
			if (requested.Count == 0)
				return values;

			string command =
				"while [ \"$#\" -gt 1 ]; do "
				+ "property=\"$1\"; file=\"$2\"; shift 2; "
				+ "if [ ! -r \"$file\" ]; then printf '%s=__UNREADABLE__\\n' \"$property\"; continue; fi; "
				+ "if [ \"$property\" = IOWeight ]; then "
				+ "value=; while read -r device weight rest; do if [ \"$device\" = default ]; then value=\"$weight\"; break; fi; done < \"$file\"; "
				+ "[ -n \"$value\" ] || exit 1; "
				+ "else value=$(cat \"$file\") || exit 1; fi; "
				+ "printf '%s=%s\\n' \"$property\" \"$value\"; "
				+ "done";
			List<string> arguments = ["sh", "-c", command, "sh"];
			foreach ((string property, string file) in requested)
			{
				arguments.Add(property);
				arguments.Add(file);
			}

			if (!RunHost(arguments, out string output))
			{
				failures.Add("host cgroup properties could not be read: " + output);
				return values;
			}

			foreach (string raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
			{
				int separator = raw.IndexOf('=');
				if (separator <= 0)
					continue;
				string property = raw[..separator];
				string value = raw[(separator + 1)..].Trim();
				if (value == "__UNREADABLE__")
				{
					failures.Add(property + ": cgroup file could not be read");
					continue;
				}
				try
				{
					values[property] = NormalizeCgroupPropertyValue(property, value);
				}
				catch (InvalidDataException ex)
				{
					failures.Add(property + ": " + ex.Message);
				}
			}
			return values;
		}

		foreach ((string property, string file) in requested)
		{
			try
			{
				values[property] = NormalizeCgroupPropertyValue(property, File.ReadAllText(file));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				failures.Add(property + ": " + ex.Message);
			}
		}
		return values;
	}

	public static byte[]? TryReadAffinity(int processId)
	{
		if (LinuxFlatpakHost.IsSandboxed)
		{
			if (!RunHost(["taskset", "-p", processId.ToString(CultureInfo.InvariantCulture)], out string output))
				return null;
			int separator = output.LastIndexOf(':');
			return separator < 0 ? null : ParseMask(output[(separator + 1)..]);
		}

		byte[] mask = new byte[CpuSetBytes];
		return sched_getaffinity(processId, (nuint)mask.Length, mask) == 0 ? mask : null;
	}

	public static byte[] CreateAffinity(IEnumerable<int> cpus)
	{
		byte[] mask = new byte[CpuSetBytes];
		foreach (int cpu in cpus)
		{
			if (cpu >= 0 && cpu < CpuSetBytes * 8)
				mask[cpu / 8] |= (byte)(1 << (cpu % 8));
		}
		return mask;
	}

	public static void CaptureStartupAffinity()
	{
		int[] cpus = ReadOwnAffinity();
		if (cpus.Length > 0)
			Interlocked.CompareExchange(ref _startupCpus, cpus, null);
	}

	public static bool TryGetLaunchCpuList(out string cpuList)
	{
		cpuList = "";
		if (!HostSystem.UsesLinuxHost)
			return false;
		CaptureStartupAffinity();
		int[]? startup = _startupCpus;
		if (startup is null || LinuxFlatpakHost.IsSandboxed && !HostTaskset.Value)
			return false;
		cpuList = string.Join(',', startup);
		return true;
	}

	private static int[] ReadOwnAffinity()
	{
		byte[] mask = new byte[CpuSetBytes];
		if (sched_getaffinity(0, (nuint)mask.Length, mask) != 0)
			return [];
		return Enumerable.Range(0, CpuSetBytes * 8).Where(cpu => (mask[cpu / 8] & (1 << (cpu % 8))) != 0).ToArray();
	}

	/// <summary>Reads the affinity mask of every current thread in a process.</summary>
	public static Dictionary<int, byte[]>? TryReadThreadAffinities(int processId)
	{
		if (processId <= 0)
			return null;

		Dictionary<int, byte[]> masks = [];
		if (LinuxFlatpakHost.IsSandboxed)
		{
			string command =
				"for entry in /proc/$1/task/*; do "
				+ "[ -d \"$entry\" ] || continue; "
				+ "tid=${entry##*/}; "
				+ "taskset -p \"$tid\" || exit 1; "
				+ "done";
			if (!RunHost(["sh", "-c", command, "sh", processId.ToString(CultureInfo.InvariantCulture)], out string output))
				return null;

			foreach (string raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
			{
				string line = raw.Trim();
				int pidStart = line.IndexOf(' ');
				int pidEnd = line.IndexOf('\'', pidStart + 1);
				int separator = line.LastIndexOf(':');
				if (
					pidStart < 0
					|| pidEnd <= pidStart + 1
					|| separator < 0
					|| !int.TryParse(line.AsSpan(pidStart + 1, pidEnd - pidStart - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int threadId)
				)
					continue;

				byte[]? mask = ParseMask(line[(separator + 1)..]);
				if (mask != null)
					masks[threadId] = mask;
			}
			return masks.Count > 0 ? masks : null;
		}

		string taskRoot = "/proc/" + processId.ToString(CultureInfo.InvariantCulture) + "/task";
		try
		{
			foreach (string thread in Directory.EnumerateDirectories(taskRoot))
			{
				if (!int.TryParse(Path.GetFileName(thread), NumberStyles.None, CultureInfo.InvariantCulture, out int threadId))
					continue;
				byte[] mask = new byte[CpuSetBytes];
				if (sched_getaffinity(threadId, (nuint)mask.Length, mask) == 0)
					masks[threadId] = mask;
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
		return masks.Count > 0 ? masks : null;
	}

	/// <summary>Applies an independently captured mask to each specified thread and returns the TIDs changed successfully.</summary>
	public static HashSet<int> ApplyThreadAffinities(IReadOnlyDictionary<int, byte[]> threadMasks)
	{
		HashSet<int> applied = [];
		if (threadMasks.Count == 0)
			return applied;

		if (LinuxFlatpakHost.IsSandboxed)
		{
			string command =
				"for spec in \"$@\"; do "
				+ "mask=${spec%%:*}; "
				+ "tid=${spec#*:}; "
				+ "if taskset -p \"$mask\" \"$tid\" >/dev/null 2>&1; then echo \"$tid\"; fi; "
				+ "done";
			List<string> arguments = ["sh", "-c", command, "sh"];
			foreach (KeyValuePair<int, byte[]> pair in threadMasks)
			{
				if (pair.Key > 0 && pair.Value.Length > 0)
					arguments.Add(FormatMask(pair.Value) + ":" + pair.Key.ToString(CultureInfo.InvariantCulture));
			}
			if (RunHost(arguments, out string output))
			{
				foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
				{
					if (int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out int threadId))
						applied.Add(threadId);
				}
			}
			return applied;
		}

		foreach (KeyValuePair<int, byte[]> pair in threadMasks)
		{
			if (pair.Key > 0 && pair.Value.Length > 0
				&& sched_setaffinity(pair.Key, (nuint)pair.Value.Length, pair.Value) == 0)
				applied.Add(pair.Key);
		}
		return applied;
	}

	public static int ApplyAffinity(IReadOnlyList<int> processIds, byte[] mask)
	{
		if (LinuxFlatpakHost.IsSandboxed)
		{
			if (processIds.Count == 0)
				return 0;
			List<string> hostArguments = ["sh", "-c", "m=$1; shift; n=0; for p in \"$@\"; do if taskset -a -p \"$m\" \"$p\" >/dev/null 2>&1; then n=$((n + $(ls /proc/$p/task | wc -l))); fi; done; echo $n", "sh", FormatMask(mask)];
			foreach (int processId in processIds)
				hostArguments.Add(processId.ToString(CultureInfo.InvariantCulture));
			return RunHost(hostArguments, out string output)
				&& int.TryParse(output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int threads)
				? threads
				: 0;
		}

		int applied = 0;
		foreach (int processId in processIds)
		{
			IEnumerable<string> threads;
			try
			{
				threads = Directory.EnumerateDirectories("/proc/" + processId.ToString(CultureInfo.InvariantCulture) + "/task");
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				continue;
			}

			foreach (string thread in threads)
			{
				if (int.TryParse(Path.GetFileName(thread), NumberStyles.None, CultureInfo.InvariantCulture, out int threadId)
					&& sched_setaffinity(threadId, (nuint)mask.Length, mask) == 0)
					applied++;
			}
		}
		return applied;
	}

	public static long ReadMemoryCurrent(LinuxSoberScope scope)
	{
		if (LinuxFlatpakHost.IsSandboxed)
		{
			return RunHost(["cat", Path.Combine(scope.CgroupDirectory, "memory.current")], out string output)
				&& long.TryParse(output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long hostBytes)
				? hostBytes
				: 0;
		}

		try
		{
			return long.TryParse(File.ReadAllText(Path.Combine(scope.CgroupDirectory, "memory.current")).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long bytes)
				? bytes
				: 0;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return 0;
		}
	}

	public static bool TryReclaimMemory(LinuxSoberScope scope, long bytes)
	{
		if (bytes <= 0)
			return false;
		if (LinuxFlatpakHost.IsSandboxed)
			return RunHost(["sh", "-c", "printf '%s' \"$1\" > \"$2\"", "sh", bytes.ToString(CultureInfo.InvariantCulture), Path.Combine(scope.CgroupDirectory, "memory.reclaim")], out _);
		try
		{
			File.WriteAllText(Path.Combine(scope.CgroupDirectory, "memory.reclaim"), bytes.ToString(CultureInfo.InvariantCulture));
			return true;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	private static string? ReadUnifiedCgroupPath(int processId)
	{
		try
		{
			foreach (string line in File.ReadLines("/proc/" + processId.ToString(CultureInfo.InvariantCulture) + "/cgroup"))
			{
				if (line.StartsWith("0::", StringComparison.Ordinal))
					return line[3..].Trim();
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
		return null;
	}

	[LibraryImport("libc", SetLastError = true)]
	private static partial int sched_setaffinity(int pid, nuint cpusetsize, byte[] mask);

	[LibraryImport("libc", SetLastError = true)]
	private static partial int sched_getaffinity(int pid, nuint cpusetsize, byte[] mask);
}

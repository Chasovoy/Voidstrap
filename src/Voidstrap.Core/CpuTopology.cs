using Voidstrap.Platform;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Voidstrap.Core;

public static class CpuTopology
{
	private const string CpuRoot = "/sys/devices/system/cpu/";

	private static readonly Lazy<int[]> Online = new(ReadOnline);

	private static readonly Lazy<int[]> Isolated = new(ReadIsolated);

	private static readonly Lazy<int[]> Affinity = new(ReadAffinity);

	public static IReadOnlyList<int> OnlineCpus => Online.Value;

	public static IReadOnlyList<int> IsolatedCpus => Isolated.Value;

	/// <summary>Online CPUs allowed for this process and representable by Process.ProcessorAffinity.</summary>
	public static IReadOnlyList<int> AffinityCpus => Affinity.Value;

	public static IReadOnlyList<int> Select(int count) => SelectFrom(count, Online.Value);

	/// <summary>Chooses CPUs from an existing process mask while preserving the topology preference.</summary>
	public static IReadOnlyList<int> Select(int count, IReadOnlyCollection<int> allowedCpus)
	{
		int[] available = Affinity.Value.Where(allowedCpus.Contains).ToArray();
		return SelectFrom(count, available);
	}

	private static IReadOnlyList<int> SelectFrom(int count, int[] available)
	{
		if (available.Length == 0)
			return [];

		int[] isolated = Isolated.Value.Intersect(available).ToArray();
		return isolated
			.Concat(available.Except(isolated).Reverse())
			.Take(Math.Clamp(count, 1, available.Length))
			.Order()
			.ToArray();
	}

	public static int[] ParseList(string? text)
	{
		SortedSet<int> cpus = [];
		foreach (string part in (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			string[] range = part.Split('-');
			if (range.Length > 2
				|| !int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first))
				return [];
			int last = first;
			if (range.Length == 2 && !int.TryParse(range[1], NumberStyles.None, CultureInfo.InvariantCulture, out last))
				return [];
			if (last < first || last - first > 8192)
				return [];
			for (int cpu = first; ; cpu++)
			{
				cpus.Add(cpu);
				if (cpu == last)
					break;
			}
		}
		return [.. cpus];
	}

	private static int[] ReadOnline()
	{
		int[] online = ReadList("online");
		if (online.Length > 0)
			return online;

		int[] allowed = ReadProcessAllowed();
		return allowed.Length > 0 ? allowed : Enumerable.Range(0, Environment.ProcessorCount).ToArray();
	}

	private static int[] ReadAffinity()
	{
		int[] online = Online.Value;
		int[] allowed = ReadProcessAllowed();
		if (allowed.Length == 0)
			return [];

		int pointerBits = IntPtr.Size * 8;
		return allowed.Intersect(online)
			.Where(cpu => cpu >= 0 && cpu < pointerBits)
			.Distinct()
			.Order()
			.ToArray();
	}

	private static int[] ReadProcessAllowed()
	{
		if (!HostSystem.UsesLinuxHost)
			return [];

		const string Prefix = "Cpus_allowed_list:";
		try
		{
			foreach (string line in File.ReadLines("/proc/self/status"))
			{
				if (line.StartsWith(Prefix, StringComparison.Ordinal))
					return ParseList(line[Prefix.Length..]);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
		}

		return [];
	}

	private static int[] ReadIsolated()
	{
		int[] online = Online.Value;
		return ReadList("isolated").Union(ReadList("nohz_full")).Where(online.Contains).Order().ToArray();
	}

	private static int[] ReadList(string name)
	{
		string path = CpuRoot + name;
		if (!HostSystem.UsesLinuxHost || !File.Exists(path))
			return [];
		try
		{
			return ParseList(File.ReadAllText(path));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
			return [];
		}
	}
}

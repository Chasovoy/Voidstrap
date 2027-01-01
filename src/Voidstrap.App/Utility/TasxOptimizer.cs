using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Voidstrap.Extensions;
using Voidstrap.Models.Persistable;

namespace Voidstrap.Utility;

internal sealed partial class TasxOptimizer : IDisposable
{
    private const string LogIdent = "TasxOptimizer";

    private const string TargetProcessName = "RobloxPlayerBeta";

    private const int TickIntervalMs = 500;

    private const int ScanEveryTicks = 4;

    private const bool MinimizedMemoryTrimming = true;

    private const int ProcessPowerThrottling = 4;

    private const uint PowerThrottlingCurrentVersion = 1;

    private const uint ExecutionSpeed = 0x1;

    private const uint MemoryPriorityLow = 2;

    private readonly Dictionary<int, Instance> _instances = new Dictionary<int, Instance>();

    private readonly CancellationTokenSource _cancellationTokenSource = new CancellationTokenSource();

    private Task? _loopTask;

    private int _started;

    private bool _disposed;

    private sealed class Instance
    {
        public Instance(Process process)
        {
            Process = process;
        }

        public Process Process { get; }

        public ProcessPriorityClass OriginalPriority { get; set; } = ProcessPriorityClass.Normal;

        public uint? OriginalMemoryPriority { get; set; }

        public PowerThrottlingState? OriginalPowerThrottling { get; set; }

        public bool PriorityChanged { get; set; }

        public bool MemoryPriorityChanged { get; set; }

        public bool PowerThrottlingChanged { get; set; }

        // Used only when this Windows version cannot query the original power-throttling state.
        public bool PowerThrottlingFallbackApplied { get; set; }

        public bool? Focused { get; set; }

        public ProcessPriorityClass? AppliedPriority { get; set; }

        public string? PriorityError { get; set; }

        public bool WasEverFocused { get; set; }

        public bool TrimmedWhileMinimized { get; set; }

        public bool Hardened { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;

        public uint ControlMask;

        public uint StateMask;
    }

    [LibraryImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyWorkingSet(IntPtr hProcess);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [LibraryImport("kernel32.dll", EntryPoint = "GetProcessInformation", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessPowerThrottling(
        IntPtr hProcess,
        int informationClass,
        ref PowerThrottlingState information,
        uint size
    );

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessInformation(
        IntPtr hProcess,
        int informationClass,
        ref PowerThrottlingState information,
        uint size
    );

    public static bool ShouldRun(AppSettings? settings)
    {
        return Platform.IsWindows && settings != null && settings.TasxOptimization;
    }

    public void Start()
    {
        if (_disposed || !Platform.IsWindows || Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }
        App.Logger.WriteLine(LogIdent, "TASX optimization started");
        _loopTask = Task.Run(() => RunAsync(_cancellationTokenSource.SafeToken()));
    }

    private async Task RunAsync(CancellationToken token)
    {
        int tick = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (tick % ScanEveryTicks == 0)
                {
                    Scan();
                }
                ApplyFocusState(tick % ScanEveryTicks == 0);
                tick++;
                await Task.Delay(TickIntervalMs, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.Logger.WriteLine(LogIdent, "Optimizer loop failed: " + ex.Message);
        }
        finally
        {
            ReleaseAll();
        }
    }

    private void Scan()
    {
        try
        {
            foreach (Process process in Process.GetProcessesByName(TargetProcessName))
            {
                if (_instances.ContainsKey(process.Id) || HasExited(process))
                {
                    process.Dispose();
                    continue;
                }
                Track(process);
            }
        }
        catch (Exception ex)
        {
            App.Logger.WriteLine(LogIdent, "Process scan failed: " + ex.Message);
        }

        List<int>? exited = null;
        foreach (KeyValuePair<int, Instance> pair in _instances)
        {
            if (HasExited(pair.Value.Process))
            {
                (exited ??= new List<int>()).Add(pair.Key);
            }
        }
        Forget(exited);
    }

    private void Forget(List<int>? processIds)
    {
        if (processIds == null)
        {
            return;
        }
        foreach (int processId in processIds)
        {
            if (_instances.Remove(processId, out Instance? instance))
            {
                Release(instance);
                App.Logger.WriteLine(LogIdent, "Roblox process " + processId + " exited");
            }
        }
    }

    private void Track(Process process)
    {
        Instance instance = new Instance(process);
        if (RobloxProcessOptimizer.TryGetLaunchOriginalPriority(process.Id, out ProcessPriorityClass launchPriority))
        {
            instance.OriginalPriority = launchPriority;
        }
        else
        {
            try
            {
                process.Refresh();
                instance.OriginalPriority = process.PriorityClass;
            }
            catch (Exception ex)
            {
                // Without the original priority, do not change this process: it could not be restored safely.
                instance.Hardened = true;
                App.Logger.WriteLine(
                    LogIdent,
                    "Could not capture the original priority of process " + process.Id + "; process tuning was skipped: " + ex.Message
                );
            }
        }

        if (!instance.Hardened)
        {
            if (RobloxProcessOptimizer.TryGetMemoryPriority(process, out uint memoryPriority))
                instance.OriginalMemoryPriority = memoryPriority;
            else
                App.Logger.WriteLine(
                    LogIdent,
                    "Could not capture the original memory priority of process " + process.Id + "; memory-priority tuning was skipped"
                );

            if (TryGetPowerThrottling(process, out PowerThrottlingState powerThrottling))
                instance.OriginalPowerThrottling = powerThrottling;
            else
                App.Logger.WriteLine(
                    LogIdent,
                    "Could not capture the original power-throttling state of process " + process.Id + "; power-throttling tuning was skipped"
                );
        }

        _instances[process.Id] = instance;
        App.Logger.WriteLine(
            LogIdent,
            instance.Hardened
                ? "Roblox process " + process.Id + " could not be safely tuned because its original priority could not be captured"
                : "Now managing Roblox process " + process.Id
        );
    }


    private void ApplyFocusState(bool refreshPriority)
    {
        uint foregroundProcessId = GetForegroundProcessId();
        List<int>? exited = null;
        foreach (KeyValuePair<int, Instance> pair in _instances)
        {
            Instance instance = pair.Value;
            if (HasExited(instance.Process))
            {
                (exited ??= new List<int>()).Add(pair.Key);
                continue;
            }
            bool focused =
                foregroundProcessId != 0 && (uint)pair.Key == foregroundProcessId
                || Voidstrap.Integrations.Overlays.RobloxWindowTracker.IsProcessForeground(pair.Key);
            if (focused)
            {
                instance.WasEverFocused = true;
            }
            if (RobloxProcessOptimizer.IsStillLaunching(instance.Process))
            {
                continue;
            }
            bool alive = true;
            if (
                instance.Focused != focused
                || (
                    refreshPriority && instance.AppliedPriority != RobloxProcessOptimizer.ResolveRuntimePriority(App.Settings.Prop, focused)
                )
            )
            {
                instance.Focused = focused;
                alive = Apply(instance, focused);
            }
            if (alive && refreshPriority && !instance.Hardened)
            {
                ProcessPriorityClass priority = RobloxProcessOptimizer.ResolveRuntimePriority(App.Settings.Prop, focused);
                string? error = SetPriority(instance.Process, priority);
                if (error != null && error != instance.PriorityError)
                    App.Logger.WriteLine(LogIdent, error);
                instance.PriorityError = error;
                if (error == null)
                {
                    instance.AppliedPriority = priority;
                    instance.PriorityChanged = priority != instance.OriginalPriority;
                }
            }
            if (alive && MinimizedMemoryTrimming && instance.WasEverFocused)
            {
                alive = TrimWhenMinimized(instance, focused);
            }
            if (!alive)
            {
                (exited ??= new List<int>()).Add(pair.Key);
            }
        }
        Forget(exited);
    }

    private static bool Apply(Instance instance, bool focused)
    {
        Process process = instance.Process;
        if (instance.Hardened)
            return true;

        List<string> errors = new List<string>(3);
        ProcessPriorityClass priority = RobloxProcessOptimizer.ResolveRuntimePriority(App.Settings.Prop, focused);
        string? priorityError = SetPriority(process, priority);
        AddError(errors, priorityError);
        instance.PriorityError = priorityError;
        if (priorityError == null)
        {
            instance.AppliedPriority = priority;
            instance.PriorityChanged = priority != instance.OriginalPriority;
        }

        PowerThrottlingState desiredPower = CreateFullSpeedState();
        if (instance.OriginalPowerThrottling is PowerThrottlingState originalPower)
        {
            string? powerError = SetPowerThrottling(process, desiredPower);
            AddError(errors, powerError);
            if (powerError == null)
                instance.PowerThrottlingChanged = !SamePowerThrottlingState(originalPower, desiredPower);
        }
        else
        {
            // Older supported Windows versions may let us set execution-speed throttling
            // without exposing a query for its original state. Preserve the legacy TASX
            // behavior, but track it separately because exact restoration is impossible.
            string? powerError = SetPowerThrottling(process, desiredPower);
            AddError(errors, powerError);
            if (powerError == null)
                instance.PowerThrottlingFallbackApplied = true;
        }

        if (instance.OriginalMemoryPriority is uint originalMemoryPriority)
        {
            uint desiredMemoryPriority = focused ? originalMemoryPriority : MemoryPriorityLow;
            if (RobloxProcessOptimizer.SetMemoryPriority(process, desiredMemoryPriority))
                instance.MemoryPriorityChanged = desiredMemoryPriority != originalMemoryPriority;
            else
                errors.Add("Memory priority change failed for process " + process.Id);
        }

        if (errors.Count > 0 && IsExiting(process))
            return false;

        foreach (string error in errors)
            App.Logger.WriteLine(LogIdent, error);

        if (errors.Count == 0)
        {
            App.Logger.WriteLine(
                LogIdent,
                "Roblox process "
                    + process.Id
                    + (focused ? " is focused, captured settings restored" : " lost focus, lower priority applied while preserving other process settings")
            );
        }
        return true;
    }

    private static void AddError(List<string> errors, string? error)
    {
        if (error != null)
        {
            errors.Add(error);
        }
    }

    private static bool TrimWhenMinimized(Instance instance, bool focused)
    {
        if (focused || !RobloxProcessOptimizer.IsMinimized(instance.Process))
        {
            instance.TrimmedWhileMinimized = false;
            return true;
        }
        if (instance.TrimmedWhileMinimized || instance.Hardened)
        {
            return true;
        }
        instance.TrimmedWhileMinimized = true;
        try
        {
            if (EmptyWorkingSet(instance.Process.Handle))
            {
                instance.Process.Refresh();
                App.Logger.WriteLine(
                    LogIdent,
                    "Trimmed minimized Roblox process " + instance.Process.Id + " to " + instance.Process.WorkingSet64 / 1048576 + " MB"
                );
                return true;
            }
            int code = Marshal.GetLastWin32Error();
            if (IsExiting(instance.Process))
            {
                return false;
            }
            App.Logger.WriteLine(LogIdent, "Memory trim failed for process " + instance.Process.Id + " with code " + code);
        }
        catch (Exception ex)
        {
            if (IsExiting(instance.Process))
            {
                return false;
            }
            App.Logger.WriteLine(LogIdent, "Memory trim failed for process " + instance.Process.Id + ": " + ex.Message);
        }
        return true;
    }

    private static string? SetPriority(Process process, ProcessPriorityClass priority)
    {
        try
        {
            process.Refresh();
            if (process.PriorityClass != priority)
            {
                process.PriorityClass = priority;
                process.Refresh();
                if (process.PriorityClass != priority)
                    throw new InvalidOperationException("Windows did not retain the requested Roblox priority");
            }
            return null;
        }
        catch (Exception ex)
        {
            return "Priority change failed for process " + process.Id + ": " + ex.Message;
        }
    }

    private static bool TryGetPowerThrottling(Process process, out PowerThrottlingState state)
    {
        state = new PowerThrottlingState();
        try
        {
            return GetProcessPowerThrottling(
                process.Handle,
                ProcessPowerThrottling,
                ref state,
                (uint)Marshal.SizeOf<PowerThrottlingState>()
            );
        }
        catch
        {
            return false;
        }
    }

    private static PowerThrottlingState CreateFullSpeedState() =>
        new()
        {
            Version = PowerThrottlingCurrentVersion,
            ControlMask = ExecutionSpeed,
            StateMask = 0u,
        };

    private static bool SamePowerThrottlingState(PowerThrottlingState left, PowerThrottlingState right) =>
        left.Version == right.Version && left.ControlMask == right.ControlMask && left.StateMask == right.StateMask;

    private static string? SetPowerThrottling(Process process, PowerThrottlingState state)
    {
        try
        {
            if (!SetProcessInformation(
                process.Handle,
                ProcessPowerThrottling,
                ref state,
                (uint)Marshal.SizeOf<PowerThrottlingState>()
            ))
            {
                int code = Marshal.GetLastWin32Error();
                return "Power throttling change failed for process " + process.Id + " with code " + code;
            }
            return null;
        }
        catch (Exception ex)
        {
            return "Power throttling change failed for process " + process.Id + ": " + ex.Message;
        }
    }

    private static uint GetForegroundProcessId()
    {
        try
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero)
            {
                return 0u;
            }
            GetWindowThreadProcessId(window, out uint processId);
            return processId;
        }
        catch
        {
            return 0u;
        }
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsExiting(Process process)
    {
        try
        {
            return process.WaitForExit(250);
        }
        catch
        {
            return true;
        }
    }

    private static void Release(Instance instance)
    {
        Process process = instance.Process;
        if (!HasExited(process) && !instance.Hardened)
        {
            List<string> errors = new List<string>(3);
            if (instance.PowerThrottlingChanged && instance.OriginalPowerThrottling is PowerThrottlingState originalPower)
            {
                AddError(errors, SetPowerThrottling(process, originalPower));
            }
            else if (instance.PowerThrottlingFallbackApplied)
            {
                // Legacy fallback: the original state was not queryable, so restore the
                // default execution-speed policy that the previous TASX implementation used.
                PowerThrottlingState defaultPower = new()
                {
                    Version = PowerThrottlingCurrentVersion,
                    ControlMask = 0u,
                    StateMask = 0u,
                };
                AddError(errors, SetPowerThrottling(process, defaultPower));
            }

            if (instance.PriorityChanged)
                AddError(errors, SetPriority(process, instance.OriginalPriority));

            if (
                instance.MemoryPriorityChanged
                && instance.OriginalMemoryPriority is uint originalMemoryPriority
                && !RobloxProcessOptimizer.SetMemoryPriority(process, originalMemoryPriority)
            )
            {
                errors.Add("Original memory priority could not be restored for process " + process.Id);
            }

            if (errors.Count > 0 && !IsExiting(process))
            {
                foreach (string error in errors)
                    App.Logger.WriteLine(LogIdent, error);
            }
        }
        process.Dispose();
    }

    private void ReleaseAll()
    {
        foreach (Instance instance in _instances.Values)
        {
            Release(instance);
        }
        _instances.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _cancellationTokenSource.Cancel();
        try
        {
            _loopTask?.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.Logger.WriteLine(LogIdent, "Shutdown failed: " + ex.Message);
        }
        _loopTask = null;
        _cancellationTokenSource.Dispose();
        App.Logger.WriteLine(LogIdent, "TASX optimization stopped");
        GC.SuppressFinalize(this);
    }
}

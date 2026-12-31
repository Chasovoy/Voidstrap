using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Voidstrap.Core;
using Voidstrap.Extensions;
using Voidstrap.Models.Persistable;
using Voidstrap.Platform.Linux;

namespace Voidstrap.Utility;

internal sealed class LinuxRobloxResourceOptimizer : IDisposable
{
    private const string LogIdent = "LinuxResourceOptimizer";

    private const int PollIntervalMs = 2000;

    private const int TrimAfterUnfocusedMs = 60000;

    private const int DefaultWeight = 100;

    private static readonly string[] ManagedScopeProperties = ["CPUWeight", "IOWeight", "MemoryHigh"];

    private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();

    private Task? _loopTask;

    private int _started;

    private bool _disposed;

    private LinuxSoberScope? _scope;

    private readonly Dictionary<string, string> _originalScopeProperties = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, string> _appliedScopeProperties = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _externallyManagedScopeProperties = new(StringComparer.OrdinalIgnoreCase);

    private bool _scopePropertiesCaptured;

    private sealed class ProcessAffinityState
    {
        public Dictionary<int, byte[]> OriginalThreadMasks { get; } = [];

        public Dictionary<int, byte[]> AppliedThreadMasks { get; } = [];

        public int? LastReportedLimit { get; set; }
    }

    private readonly Dictionary<int, ProcessAffinityState> _affinitiesByPid = [];

    private readonly HashSet<int> _affinityCaptureFailures = [];

    private readonly HashSet<int> _affinityApplyFailures = [];

    private long _unfocusedSince;

    private bool _foregroundLimitExplained;

    private bool _trimmed;

    private sealed class IoPriorityState
    {
        public int Original { get; set; }

        public int Applied { get; set; }
    }

    private readonly Dictionary<int, Dictionary<int, IoPriorityState>> _ioPrioritiesByProcess = [];

    private readonly Dictionary<int, HashSet<int>> _ioPriorityExternalOverridesByProcess = [];

    private readonly HashSet<int> _ioPriorityApplyFailures = [];

    private readonly HashSet<int> _ioPriorityRestoreFailures = [];

    private string? _lastFailure;

    public static bool ShouldRun(AppSettings? settings)
    {
        return Platform.UsesLinuxHost
            && settings != null
            && LinuxSoberResources.IsSupported
            && (
                settings.TasxOptimization
                || RobloxProcessOptimizer.ShouldRun(settings)
                || MocktailPerformanceEngine.IsPowerBoostActiveForMocktail(settings)
            );
    }

    public void Start()
    {
        if (_disposed || Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }
        _loopTask = Task.Run(() => RunAsync(_cancellation.SafeToken()));
    }

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                Apply();
                await Task.Delay(PollIntervalMs, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.Logger.WriteLine(LogIdent, "The Linux resource optimizer stopped: " + ex.Message);
        }
        finally
        {
            Restore();
        }
    }

    private void Apply()
    {
        AppSettings settings = App.Settings.Prop;
        bool mocktailPowerBoost = MocktailPerformanceEngine.IsPowerBoostActiveForMocktail(settings);
        if (!LinuxSoberResources.TryGetScope(out LinuxSoberScope scope))
        {
            IReadOnlyList<int> directPids = LinuxMocktailRuntimeProvider.GetMocktailProcessIds();
            if (_scope.HasValue)
            {
                if (!RestoreScopeProperties(_scope.Value))
                {
                    RestoreAffinity();
                    ApplyIoPriorityForProcesses(directPids, mocktailPowerBoost);
                    return;
                }
                _scope = null;
                _originalScopeProperties.Clear();
                _externallyManagedScopeProperties.Clear();
                _scopePropertiesCaptured = false;
            }

            ApplyIoPriorityForProcesses(directPids, mocktailPowerBoost);
            if (directPids.Count > 0)
            {
                ApplyCpuLimitForProcesses(settings, directPids);
                return;
            }

            RestoreAffinity();
            ResetApplied();
            return;
        }

        if (_scope != scope)
        {
            if (_scope.HasValue && !RestoreScopeProperties(_scope.Value))
            {
                RestoreAffinity();
                ApplyIoPriorityForProcesses(LinuxSoberResources.GetProcessIds(scope), mocktailPowerBoost);
                return;
            }

            RestoreAffinity();
            _scope = scope;
            _originalScopeProperties.Clear();
            _appliedScopeProperties.Clear();
            _externallyManagedScopeProperties.Clear();
            _scopePropertiesCaptured = false;
            CaptureOriginalScopeProperties(scope);
            ResetApplied();
        }
        else if (!_scopePropertiesCaptured)
        {
            CaptureOriginalScopeProperties(scope);
        }

        bool focused = IsFocused();
        int weight = ResolveWeight(settings, focused, mocktailPowerBoost);
        if (settings.RobloxMemoryLimitEnabled && focused && !_foregroundLimitExplained)
        {
            _foregroundLimitExplained = true;
            App.Logger.WriteLine(
                LogIdent,
                "The Roblox memory limit only applies while Roblox is in the background, a Linux memory cap makes the kernel stall the game when it gets close"
            );
        }

        ApplyScopeProperties(scope, settings, weight, mocktailPowerBoost, focused);

        IReadOnlyList<int> scopePids = LinuxSoberResources.GetProcessIds(scope);
        ApplyIoPriorityForProcesses(scopePids, mocktailPowerBoost);
        ApplyCpuLimitForProcesses(settings, scopePids);
        ApplyTrim(settings, focused, scope);
    }

    private void ApplyIoPriorityForProcesses(IReadOnlyList<int> processIds, bool boost)
    {
        HashSet<int> activePids = processIds.Where(pid => pid > 0).ToHashSet();
        foreach (int stalePid in _ioPrioritiesByProcess.Keys.Where(pid => !activePids.Contains(pid)).ToArray())
            RestoreIoPriorityForProcess(stalePid);
        foreach (int stalePid in _ioPriorityExternalOverridesByProcess.Keys.Where(pid => !activePids.Contains(pid)).ToArray())
            _ioPriorityExternalOverridesByProcess.Remove(stalePid);

        int desired = (2 << 13); // Best-effort class, priority 0.
        foreach (int processId in activePids)
        {
            IReadOnlyList<int> threadIds = LinuxSoberResources.GetThreadIds(processId);
            if (!boost)
            {
                _ioPriorityExternalOverridesByProcess.Remove(processId);
                _ioPriorityApplyFailures.Remove(processId);
                RestoreIoPriorityForProcess(processId);
                continue;
            }
            if (threadIds.Count == 0)
                continue;

            if (!_ioPrioritiesByProcess.TryGetValue(processId, out Dictionary<int, IoPriorityState>? tracked))
            {
                tracked = [];
                _ioPrioritiesByProcess[processId] = tracked;
            }
            if (!_ioPriorityExternalOverridesByProcess.TryGetValue(processId, out HashSet<int>? externallyManaged))
            {
                externallyManaged = [];
                _ioPriorityExternalOverridesByProcess[processId] = externallyManaged;
            }

            HashSet<int> activeTids = threadIds.ToHashSet();
            foreach (int staleTid in tracked.Keys.Where(tid => !activeTids.Contains(tid)).ToArray())
                tracked.Remove(staleTid);
            externallyManaged.RemoveWhere(tid => !activeTids.Contains(tid));

            bool appliedAny = false;
            foreach (int threadId in activeTids)
            {
                if (externallyManaged.Contains(threadId))
                    continue;

                if (tracked.TryGetValue(threadId, out IoPriorityState? appliedState))
                {
                    if (!LinuxSoberResources.TryGetIoPriority(threadId, out int current))
                        continue;

                    if (current == appliedState.Applied)
                        continue;

                    // Another scheduler changed this task after Voidstrap. Preserve
                    // its new value and do not reapply our override until re-enabled.
                    tracked.Remove(threadId);
                    externallyManaged.Add(threadId);
                    continue;
                }

                if (!LinuxSoberResources.TryGetIoPriority(threadId, out int original))
                {
                    if (_ioPriorityApplyFailures.Add(processId))
                        App.Logger.WriteLine(
                            LogIdent,
                            "Mocktail I/O priority boost skipped for process " + processId + " because an original thread priority could not be read"
                        );
                    continue;
                }

                if (original == desired)
                {
                    _ioPriorityApplyFailures.Remove(processId);
                    continue;
                }

                if (LinuxSoberResources.TrySetIoPriority(threadId, desired))
                {
                    tracked[threadId] = new IoPriorityState
                    {
                        Original = original,
                        Applied = desired
                    };
                    appliedAny = true;
                    _ioPriorityApplyFailures.Remove(processId);
                    _ioPriorityRestoreFailures.Remove(processId);
                }
                else if (_ioPriorityApplyFailures.Add(processId))
                {
                    App.Logger.WriteLine(
                        LogIdent,
                        "Mocktail I/O priority could not be raised for process " + processId + "; the optimizer will retry"
                    );
                }
            }

            if (tracked.Count == 0)
                _ioPrioritiesByProcess.Remove(processId);
            if (appliedAny)
                App.Logger.WriteLine(LogIdent, "Raised Mocktail I/O priority for process " + processId + " threads to best-effort class 0");
        }
    }

    private void RestoreIoPriorityForProcess(int processId)
    {
        if (!ProcessScan.IsAlive(processId))
        {
            _ioPrioritiesByProcess.Remove(processId);
            _ioPriorityExternalOverridesByProcess.Remove(processId);
            _ioPriorityApplyFailures.Remove(processId);
            _ioPriorityRestoreFailures.Remove(processId);
            return;
        }

        HashSet<int> activeTids = LinuxSoberResources.GetThreadIds(processId).ToHashSet();
        if (activeTids.Count == 0)
            return;

        if (_ioPriorityExternalOverridesByProcess.TryGetValue(processId, out HashSet<int>? externallyManaged))
        {
            externallyManaged.RemoveWhere(tid => !activeTids.Contains(tid));
            if (externallyManaged.Count == 0)
                _ioPriorityExternalOverridesByProcess.Remove(processId);
        }

        if (!_ioPrioritiesByProcess.TryGetValue(processId, out Dictionary<int, IoPriorityState>? tracked))
        {
            _ioPriorityRestoreFailures.Remove(processId);
            return;
        }

        foreach (int staleTid in tracked.Keys.Where(tid => !activeTids.Contains(tid)).ToArray())
            tracked.Remove(staleTid);

        foreach (KeyValuePair<int, IoPriorityState> entry in tracked.ToArray())
        {
            int threadId = entry.Key;
            IoPriorityState state = entry.Value;
            if (!LinuxSoberResources.TryGetIoPriority(threadId, out int current))
                continue;

            if (current != state.Applied)
            {
                // A later tool changed this task; preserve its new value.
                tracked.Remove(threadId);
                if (!_ioPriorityExternalOverridesByProcess.TryGetValue(processId, out externallyManaged))
                {
                    externallyManaged = [];
                    _ioPriorityExternalOverridesByProcess[processId] = externallyManaged;
                }
                externallyManaged.Add(threadId);
                continue;
            }

            if (LinuxSoberResources.TrySetIoPriority(threadId, state.Original))
                tracked.Remove(threadId);
        }

        if (tracked.Count == 0)
        {
            _ioPrioritiesByProcess.Remove(processId);
            _ioPriorityRestoreFailures.Remove(processId);
            App.Logger.WriteLine(LogIdent, "Restored original I/O priority for process " + processId + " threads");
        }
        else if (_ioPriorityRestoreFailures.Add(processId))
        {
            App.Logger.WriteLine(
                LogIdent,
                "Original I/O priority could not be restored for some threads in process " + processId + "; restoration will be retried"
            );
        }
    }

    private void RestoreIoPriorities()
    {
        foreach (int processId in _ioPrioritiesByProcess.Keys.ToArray())
            RestoreIoPriorityForProcess(processId);
    }

    private void RestoreIoPrioritiesBeforeShutdown()
    {
        RestoreIoPriorities();
        for (int attempt = 0; _ioPrioritiesByProcess.Count > 0 && attempt < 2; attempt++)
        {
            Thread.Sleep(200);
            RestoreIoPriorities();
        }

        if (_ioPrioritiesByProcess.Count > 0)
        {
            App.Logger.WriteLine(
                LogIdent,
                "Original I/O priority could not be restored for "
                    + _ioPrioritiesByProcess.Count
                    + " process(es); their remaining thread priorities may persist until those tasks exit"
            );
        }
    }

    private void CaptureOriginalScopeProperties(LinuxSoberScope scope)
    {
        Dictionary<string, string> captured = LinuxSoberResources.ReadProperties(
            scope,
            ManagedScopeProperties,
            out List<string> failures
        );
        foreach (KeyValuePair<string, string> pair in captured)
            _originalScopeProperties[pair.Key] = pair.Value;

        foreach (string failure in failures)
            App.Logger.WriteLine(LogIdent, "Could not capture the original cgroup setting: " + failure);

        if (captured.Count == 0)
            App.Logger.WriteLine(LogIdent, "No original cgroup resource settings could be read; CPU share, I/O share and memory-high overrides will be skipped");

        _scopePropertiesCaptured = true;
    }

    private void ApplyScopeProperties(
        LinuxSoberScope scope,
        AppSettings settings,
        int weight,
        bool mocktailPowerBoost,
        bool focused
    )
    {
        if (_originalScopeProperties.Count == 0)
            return;

        if (_appliedScopeProperties.Count > 0)
        {
            Dictionary<string, string> currentValues = LinuxSoberResources.ReadProperties(
                scope,
                _appliedScopeProperties.Keys.ToArray(),
                out List<string> failures
            );
            if (failures.Count > 0)
            {
                if (_lastFailure != failures[0])
                {
                    _lastFailure = failures[0];
                    App.Logger.WriteLine(LogIdent, "Could not verify ownership of Linux resource settings: " + string.Join("; ", failures));
                }
                return;
            }

            foreach (KeyValuePair<string, string> applied in _appliedScopeProperties.ToArray())
            {
                if (!currentValues.TryGetValue(applied.Key, out string? current))
                    return;

                if (!string.Equals(current, applied.Value, StringComparison.Ordinal))
                {
                    _appliedScopeProperties.Remove(applied.Key);
                    _externallyManagedScopeProperties.Add(applied.Key);
                    App.Logger.WriteLine(
                        LogIdent,
                        "Another manager changed " + applied.Key + " after Voidstrap applied it; preserving the external value"
                    );
                }
            }
        }

        Dictionary<string, string> overrides = new(StringComparer.OrdinalIgnoreCase);
        if (weight != DefaultWeight)
            overrides["CPUWeight"] = weight.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (mocktailPowerBoost && focused)
            overrides["IOWeight"] = "500";
        if (settings.RobloxMemoryLimitEnabled && !focused)
            overrides["MemoryHigh"] = RobloxMemoryLimit.Clamp(settings.RobloxMemoryLimitMb) + "M";

        List<(string Property, string Value)> changes = [];
        foreach (KeyValuePair<string, string> original in _originalScopeProperties)
        {
            if (_externallyManagedScopeProperties.Contains(original.Key))
                continue;

            string desired = overrides.TryGetValue(original.Key, out string? requested)
                ? requested
                : original.Value;

            if (_appliedScopeProperties.TryGetValue(original.Key, out string? previouslyApplied))
            {
                if (string.Equals(previouslyApplied, desired, StringComparison.Ordinal))
                    continue;
            }
            else if (string.Equals(original.Value, desired, StringComparison.Ordinal))
            {
                continue;
            }

            changes.Add((original.Key, desired));
        }

        if (changes.Count == 0)
            return;

        List<string> assignments = changes
            .Select(change => change.Property + "=" + change.Value)
            .ToList();
        if (!LinuxSoberResources.TrySetProperties(scope, assignments, out string error))
        {
            if (_lastFailure != error)
            {
                _lastFailure = error;
                App.Logger.WriteLine(LogIdent, "Roblox resource controls could not be applied: " + error);
            }
            return;
        }

        foreach ((string property, string value) in changes)
        {
            string original = _originalScopeProperties[property];
            if (string.Equals(value, original, StringComparison.Ordinal))
                _appliedScopeProperties.Remove(property);
            else
                _appliedScopeProperties[property] = value;

            if (property == "CPUWeight")
                App.Logger.WriteLine(LogIdent, "Roblox CPU share set to " + value + (focused ? " while Roblox is focused" : " while Roblox is unfocused"));
            else if (property == "IOWeight" && value != original)
                App.Logger.WriteLine(LogIdent, "Roblox I/O share boosted to " + value + " while focused");
            else if (property == "MemoryHigh")
                App.Logger.WriteLine(
                    LogIdent,
                    value == original ? "Restored original Roblox memory-high limit" : "Roblox memory-high limit set to " + value
                );
        }
        _lastFailure = null;
    }

    private bool RestoreScopeProperties(LinuxSoberScope scope)
    {
        if (_appliedScopeProperties.Count == 0)
            return true;

        Dictionary<string, string> currentValues = LinuxSoberResources.ReadProperties(
            scope,
            _appliedScopeProperties.Keys.ToArray(),
            out List<string> failures
        );
        if (failures.Count > 0)
        {
            string error = string.Join("; ", failures);
            if (_lastFailure != error)
            {
                _lastFailure = error;
                App.Logger.WriteLine(LogIdent, "Original cgroup resource settings could not be checked before restoration: " + error);
            }
            return false;
        }

        List<string> assignments = [];
        foreach (KeyValuePair<string, string> applied in _appliedScopeProperties.ToArray())
        {
            if (!currentValues.TryGetValue(applied.Key, out string? current))
                return false;

            if (!string.Equals(current, applied.Value, StringComparison.Ordinal))
            {
                // A different manager took ownership of this property. Do not
                // overwrite its newer value with the snapshot captured at launch.
                _appliedScopeProperties.Remove(applied.Key);
                _externallyManagedScopeProperties.Add(applied.Key);
                App.Logger.WriteLine(
                    LogIdent,
                    "Another manager changed " + applied.Key + " before shutdown; preserving the external value"
                );
                continue;
            }

            if (_originalScopeProperties.TryGetValue(applied.Key, out string? original))
                assignments.Add(applied.Key + "=" + original);
        }

        if (assignments.Count == 0)
        {
            _lastFailure = null;
            return true;
        }

        if (!LinuxSoberResources.TrySetProperties(scope, assignments, out string setError))
        {
            if (_lastFailure != setError)
            {
                _lastFailure = setError;
                App.Logger.WriteLine(LogIdent, "Original cgroup resource settings could not be restored: " + setError);
            }
            return false;
        }

        foreach (string assignment in assignments)
        {
            int separator = assignment.IndexOf('=');
            if (separator > 0)
                _appliedScopeProperties.Remove(assignment[..separator]);
        }

        _lastFailure = null;
        App.Logger.WriteLine(LogIdent, "Original cgroup CPU, I/O and memory-high settings restored");
        return true;
    }

    private void ApplyCpuLimitForProcesses(AppSettings settings, IReadOnlyList<int> processIds)
    {
        int? limit = RobloxProcessOptimizer.GetCpuLimit(settings.SelectedCpuPriority);
        if (!limit.HasValue)
        {
            if (_affinitiesByPid.Count > 0)
            {
                RestoreAffinity();
                if (_affinitiesByPid.Count == 0)
                    App.Logger.WriteLine(LogIdent, "Roblox CPU affinity limits removed and original per-thread masks restored");
            }
            return;
        }

        HashSet<int> activePids = processIds.Where(pid => pid > 0).ToHashSet();
        foreach (int stalePid in _affinitiesByPid.Keys.Where(pid => !activePids.Contains(pid)).ToArray())
            RestoreAffinityForProcess(stalePid);

        foreach (int processId in activePids)
        {
            if (!_affinitiesByPid.TryGetValue(processId, out ProcessAffinityState? state))
            {
                Dictionary<int, byte[]>? original = LinuxSoberResources.TryReadThreadAffinities(processId);
                if (original == null || original.Count == 0)
                {
                    if (_affinityCaptureFailures.Add(processId))
                        App.Logger.WriteLine(
                            LogIdent,
                            "CPU affinity limit skipped for process " + processId + " because its original per-thread masks could not be captured safely"
                        );
                    continue;
                }

                state = new ProcessAffinityState();
                foreach (KeyValuePair<int, byte[]> pair in original)
                    state.OriginalThreadMasks[pair.Key] = (byte[])pair.Value.Clone();
                _affinitiesByPid[processId] = state;
                _affinityCaptureFailures.Remove(processId);
            }

            Dictionary<int, byte[]>? currentThreads = LinuxSoberResources.TryReadThreadAffinities(processId);
            if (currentThreads == null || currentThreads.Count == 0)
            {
                if (_affinityApplyFailures.Add(processId))
                    App.Logger.WriteLine(LogIdent, "CPU affinity update skipped for process " + processId + " because its current thread masks could not be read");
                continue;
            }

            Dictionary<int, byte[]> requestedMasks = [];
            foreach (KeyValuePair<int, byte[]> current in currentThreads)
            {
                if (!state.OriginalThreadMasks.TryGetValue(current.Key, out byte[]? originalMask))
                {
                    // New threads inherit the creator's current mask. Infer the creator's
                    // original mask from a tracked thread with the same applied mask; if that
                    // is ambiguous, use only the intersection of those original masks.
                    originalMask = TryResolveNewThreadOriginalMask(current.Value, state);
                    if (originalMask == null)
                        continue;

                    state.OriginalThreadMasks[current.Key] = originalMask;
                    if (!current.Value.SequenceEqual(originalMask))
                        state.AppliedThreadMasks[current.Key] = (byte[])current.Value.Clone();
                }

                IReadOnlyList<int> allowedCpus = GetAllowedCpus(originalMask);
                if (allowedCpus.Count == 0)
                    continue;

                IReadOnlyList<int> selectedCpus = SelectCpus(limit.Value, allowedCpus);
                byte[] desiredMask = selectedCpus.Count >= allowedCpus.Count
                    ? originalMask
                    : LinuxSoberResources.CreateAffinity(selectedCpus);

                if (
                    state.AppliedThreadMasks.TryGetValue(current.Key, out byte[]? previouslyApplied)
                        ? previouslyApplied.SequenceEqual(desiredMask)
                        : desiredMask.SequenceEqual(originalMask)
                )
                {
                    continue;
                }

                requestedMasks[current.Key] = desiredMask;
            }

            HashSet<int> currentThreadIds = currentThreads.Keys.ToHashSet();
            foreach (int staleThreadId in state.OriginalThreadMasks.Keys.Where(threadId => !currentThreadIds.Contains(threadId)).ToArray())
            {
                state.OriginalThreadMasks.Remove(staleThreadId);
                state.AppliedThreadMasks.Remove(staleThreadId);
            }

            if (requestedMasks.Count == 0)
                continue;

            HashSet<int> appliedThreads = LinuxSoberResources.ApplyThreadAffinities(requestedMasks);
            foreach (int threadId in appliedThreads)
            {
                byte[] desiredMask = requestedMasks[threadId];
                byte[] originalMask = state.OriginalThreadMasks[threadId];
                if (desiredMask.SequenceEqual(originalMask))
                    state.AppliedThreadMasks.Remove(threadId);
                else
                    state.AppliedThreadMasks[threadId] = desiredMask;
            }

            if (appliedThreads.Count > 0)
            {
                _affinityApplyFailures.Remove(processId);
                if (state.LastReportedLimit != limit.Value)
                {
                    state.LastReportedLimit = limit.Value;
                    App.Logger.WriteLine(
                        LogIdent,
                        "Roblox CPU limit set to "
                            + limit.Value
                            + " logical processors within each thread's original allowed CPU mask for process "
                            + processId
                            + " ("
                            + appliedThreads.Count
                            + " threads updated)"
                    );
                }
            }
            else if (_affinityApplyFailures.Add(processId))
            {
                App.Logger.WriteLine(LogIdent, "CPU affinity could not be applied to process " + processId + "; the optimizer will retry");
            }

        }
    }

    private static byte[]? TryResolveNewThreadOriginalMask(byte[] currentMask, ProcessAffinityState state)
    {
        List<byte[]> inheritedFrom = [];
        foreach (KeyValuePair<int, byte[]> applied in state.AppliedThreadMasks)
        {
            if (
                applied.Value.SequenceEqual(currentMask)
                && state.OriginalThreadMasks.TryGetValue(applied.Key, out byte[]? original)
            )
            {
                inheritedFrom.Add(original);
            }
        }

        if (inheritedFrom.Count == 0)
            return (byte[])currentMask.Clone();

        int length = inheritedFrom.Min(mask => mask.Length);
        byte[] common = new byte[length];
        for (int index = 0; index < length; index++)
        {
            byte value = inheritedFrom[0][index];
            for (int candidate = 1; candidate < inheritedFrom.Count; candidate++)
                value &= inheritedFrom[candidate][index];
            common[index] = value;
        }

        return common.Any(value => value != 0) ? common : null;
    }

    private static IReadOnlyList<int> GetAllowedCpus(byte[] affinityMask)
    {
        if (affinityMask.Length == 0)
            return [];

        return CpuTopology.OnlineCpus
            .Where(cpu =>
                cpu >= 0
                && cpu < affinityMask.Length * 8
                && (affinityMask[cpu / 8] & (1 << (cpu % 8))) != 0
            )
            .Distinct()
            .Order()
            .ToArray();
    }

    private static IReadOnlyList<int> SelectCpus(int count, IReadOnlyList<int> allowedCpus)
    {
        if (allowedCpus.Count == 0)
            return [];

        int[] isolated = CpuTopology.IsolatedCpus.Intersect(allowedCpus).ToArray();
        return isolated
            .Concat(allowedCpus.Except(isolated).Reverse())
            .Take(Math.Clamp(count, 1, allowedCpus.Count))
            .Order()
            .ToArray();
    }

    private void RestoreAffinity()
    {
        foreach (int processId in _affinitiesByPid.Keys.ToArray())
            RestoreAffinityForProcess(processId);
    }

    private void RestoreAffinityForProcess(int processId)
    {
        if (!_affinitiesByPid.TryGetValue(processId, out ProcessAffinityState? state))
            return;

        Dictionary<int, byte[]>? currentThreads = LinuxSoberResources.TryReadThreadAffinities(processId);
        if (currentThreads == null || currentThreads.Count == 0)
        {
            // The process has exited or its thread list is temporarily unavailable.
            if (!ProcessScan.IsAlive(processId))
                _affinitiesByPid.Remove(processId);
            return;
        }

        if (state.AppliedThreadMasks.Count == 0)
        {
            _affinitiesByPid.Remove(processId);
            _affinityApplyFailures.Remove(processId);
            return;
        }

        HashSet<int> currentThreadIds = currentThreads.Keys.ToHashSet();

        // A new thread may have inherited an already-limited mask since the previous
        // poll. Infer its baseline from a tracked parent thread when possible; never
        // broaden an unknown thread's allowed CPUs by guessing.
        Dictionary<int, byte[]> restoreMasks = [];
        foreach (KeyValuePair<int, byte[]> current in currentThreads)
        {
            if (!state.OriginalThreadMasks.TryGetValue(current.Key, out byte[]? originalMask))
            {
                originalMask = TryResolveNewThreadOriginalMask(current.Value, state);
                if (originalMask == null)
                    continue;

                state.OriginalThreadMasks[current.Key] = originalMask;
                if (!current.Value.SequenceEqual(originalMask))
                    state.AppliedThreadMasks[current.Key] = (byte[])current.Value.Clone();
            }

            if (state.AppliedThreadMasks.ContainsKey(current.Key))
                restoreMasks[current.Key] = originalMask;
        }

        // Only discard exited parent TIDs after descendants have been resolved.
        foreach (int staleThreadId in state.OriginalThreadMasks.Keys.Where(threadId => !currentThreadIds.Contains(threadId)).ToArray())
        {
            state.OriginalThreadMasks.Remove(staleThreadId);
            state.AppliedThreadMasks.Remove(staleThreadId);
        }

        HashSet<int> restoredThreads = LinuxSoberResources.ApplyThreadAffinities(restoreMasks);
        foreach (int threadId in restoredThreads)
            state.AppliedThreadMasks.Remove(threadId);

        if (state.AppliedThreadMasks.Count == 0)
        {
            _affinitiesByPid.Remove(processId);
            _affinityApplyFailures.Remove(processId);
            App.Logger.WriteLine(LogIdent, "Restored original CPU affinity for process " + processId);
        }
        else if (_affinityApplyFailures.Add(processId))
        {
            App.Logger.WriteLine(
                LogIdent,
                "Some original thread affinity masks could not be restored for process " + processId + "; restoration will be retried"
            );
        }
    }

    private void ApplyTrim(AppSettings settings, bool focused, LinuxSoberScope scope)
    {
        if (!settings.MultiAccount || focused)
        {
            _unfocusedSince = 0;
            _trimmed = false;
            return;
        }
        long now = Environment.TickCount64;
        if (_unfocusedSince == 0)
        {
            _unfocusedSince = now;
            return;
        }
        if (_trimmed || now - _unfocusedSince < TrimAfterUnfocusedMs)
        {
            return;
        }
        _trimmed = true;
        long before = LinuxSoberResources.ReadMemoryCurrent(scope);
        LinuxSoberResources.TryReclaimMemory(scope, before / 4);
        long after = LinuxSoberResources.ReadMemoryCurrent(scope);
        App.Logger.WriteLine(LogIdent, "Released " + Math.Max(0, before - after) / 1048576 + " MB from Roblox after it stayed unfocused");
    }

    private void RestoreAffinityBeforeShutdown()
    {
        RestoreAffinity();
        for (int attempt = 0; _affinitiesByPid.Count > 0 && attempt < 2; attempt++)
        {
            Thread.Sleep(200);
            RestoreAffinity();
        }

        if (_affinitiesByPid.Count > 0)
        {
            App.Logger.WriteLine(
                LogIdent,
                "CPU affinity restoration remains incomplete for "
                    + _affinitiesByPid.Count
                    + " Roblox process(es); their remaining thread masks may stay restricted until those processes exit"
            );
        }
    }

    private void RestoreScopePropertiesBeforeShutdown()
    {
        if (!_scope.HasValue)
            return;

        LinuxSoberScope scope = _scope.Value;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (RestoreScopeProperties(scope))
            {
                _scope = null;
                _originalScopeProperties.Clear();
                _externallyManagedScopeProperties.Clear();
                _scopePropertiesCaptured = false;
                return;
            }

            if (attempt < 2)
                Thread.Sleep(200);
        }

        App.Logger.WriteLine(
            LogIdent,
            "Could not restore the original cgroup properties before shutdown; the cgroup may retain the last applied values until it exits"
        );
    }

    private void Restore()
    {
        RestoreScopePropertiesBeforeShutdown();
        RestoreAffinityBeforeShutdown();
        RestoreIoPrioritiesBeforeShutdown();
        ResetApplied();
    }

    private void ResetApplied()
    {
        _affinityCaptureFailures.Clear();
        _affinityApplyFailures.Clear();
        _unfocusedSince = 0;
        _trimmed = false;
        _ioPriorityApplyFailures.Clear();
        _ioPriorityRestoreFailures.Clear();
    }

    private static bool IsFocused()
    {
        LinuxWindowGeometry geometry = LinuxWindowInterop.FindRuntimeWindow();
        return !geometry.Valid || geometry.Focused;
    }

    private static int ResolveWeight(AppSettings settings, bool focused, bool mocktailPowerBoost)
    {
        if (mocktailPowerBoost && focused)
            return 500;
        return RobloxProcessOptimizer.ResolveRuntimePriority(settings, focused) switch
        {
            ProcessPriorityClass.Idle => 10,
            ProcessPriorityClass.BelowNormal => 50,
            ProcessPriorityClass.AboveNormal => 200,
            ProcessPriorityClass.High => 400,
            ProcessPriorityClass.RealTime => 400,
            _ => DefaultWeight,
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _cancellation.Cancel();
        try
        {
            // Resource helper commands have their own bounded process timeouts.
            // Wait for RunAsync to finish its final affinity restoration before
            // disposing the cancellation source or returning to application shutdown.
            _loopTask?.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.Logger.WriteLine(LogIdent, "Shutdown failed: " + ex.Message);
        }
        _loopTask = null;
        _cancellation.Dispose();
        GC.SuppressFinalize(this);
    }
}

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Voidstrap.Utility;

/// <summary>
/// Applies reversible, per-user Windows gaming preferences.
/// The original system values are stored separately from AppSettings so settings
/// profiles cannot accidentally apply or roll back operating-system changes.
/// </summary>
internal static partial class WindowsGamingOptimizations
{
    private const string GameBarKey = @"Software\Microsoft\GameBar";
    private const string GameDvrKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string GameModeValue = "AutoGameModeEnabled";
    private const string HistoricalVideoValue = "VKMSaveHistoricalVideo";
    private const uint ErrorSuccess = 0;

    private static readonly Guid HighPerformanceScheme = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly object Gate = new();

    private sealed class State
    {
        public State() { }

        public bool GameModeOverrideActive { get; set; }
        public bool GameModeOriginalValueExists { get; set; }
        public int GameModeOriginalValue { get; set; }

        public bool GameDvrOverrideActive { get; set; }
        public bool GameDvrOriginalValueExists { get; set; }
        public int GameDvrOriginalValue { get; set; }

        public bool PowerPlanOverrideActive { get; set; }
        public string OriginalPowerPlanGuid { get; set; } = "";

        public bool WindowedGameOptimizationOverrideActive { get; set; }
        public int WindowedGameOptimizationConfiguredMode { get; set; }
        public bool WindowedGameOptimizationOriginalValueExists { get; set; }
        public int WindowedGameOptimizationOriginalValueKind { get; set; } = (int)RegistryValueKind.String;
        public string WindowedGameOptimizationOriginalValue { get; set; } = "";
        public List<string> WindowedGameOptimizationOriginalEntries { get; set; } = [];

        public bool HagsOverrideActive { get; set; }
        public int HagsConfiguredMode { get; set; }
        public bool HagsOriginalValueExists { get; set; }
        public int HagsOriginalValue { get; set; }
    }

    private readonly record struct RegistrySnapshot(bool Exists, int Value);

    private readonly record struct RegistryStringSnapshot(bool Exists, RegistryValueKind Kind, string Value);

    [LibraryImport("PowrProf.dll", EntryPoint = "PowerGetActiveScheme")]
    private static partial uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [LibraryImport("PowrProf.dll", EntryPoint = "PowerSetActiveScheme")]
    private static partial uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [LibraryImport("kernel32.dll", EntryPoint = "LocalFree")]
    private static partial IntPtr LocalFree(IntPtr memory);

    private static string StatePath => Path.Combine(Paths.Config, "WindowsGamingOptimizations.json");

    public static bool IsGameModeOverrideActive
    {
        get
        {
            lock (Gate)
                return Platform.IsWindows && LoadState().GameModeOverrideActive;
        }
    }

    public static bool IsGameDvrOverrideActive
    {
        get
        {
            lock (Gate)
                return Platform.IsWindows && LoadState().GameDvrOverrideActive;
        }
    }

    public static bool IsHighPerformancePowerPlanActive
    {
        get
        {
            lock (Gate)
                return Platform.IsWindows && LoadState().PowerPlanOverrideActive;
        }
    }

    public static string WindowedGameOptimizationSelection
    {
        get
        {
            lock (Gate)
            {
                if (!Platform.IsWindows)
                    return "Default";
                State state = LoadState();
                return !state.WindowedGameOptimizationOverrideActive
                    ? "Default"
                    : state.WindowedGameOptimizationConfiguredMode == 1 ? "Enabled"
                    : state.WindowedGameOptimizationConfiguredMode == 2 ? "Disabled"
                    : "Default";
            }
        }
    }

    public static string HagsSelection
    {
        get
        {
            lock (Gate)
            {
                if (!Platform.IsWindows)
                    return "Default";
                State state = LoadState();
                return !state.HagsOverrideActive
                    ? "Default"
                    : state.HagsConfiguredMode == 2 ? "Enabled"
                    : state.HagsConfiguredMode == 1 ? "Disabled"
                    : "Default";
            }
        }
    }

    public static void RestoreAll()
    {
        EnsureWindows();
        List<Exception> failures = [];
        TryRestore(() => SetGameModeOverride(false), failures);
        TryRestore(() => SetBackgroundRecordingDisabled(false), failures);
        TryRestore(() => SetHighPerformancePowerPlan(false), failures);
        TryRestore(() => SetWindowedGameOptimizations(0), failures);
        TryRestore(() => SetHagsMode(0), failures);
        if (failures.Count > 0)
            throw new AggregateException("One or more Windows gaming settings could not be restored. Keep the Voidstrap data folder until they are restored.", failures);
    }

    public static async Task RestoreAllAsync()
    {
        EnsureWindows();
        List<Exception> failures = [];
        TryRestore(() => SetGameModeOverride(false), failures);
        TryRestore(() => SetBackgroundRecordingDisabled(false), failures);
        TryRestore(() => SetHighPerformancePowerPlan(false), failures);
        TryRestore(() => SetWindowedGameOptimizations(0), failures);
        try
        {
            await SetHagsModeAsync("default").ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }

        if (failures.Count > 0)
            throw new AggregateException("One or more Windows gaming settings could not be restored. Keep the Voidstrap data folder until they are restored.", failures);
    }

    private static void TryRestore(Action restore, List<Exception> failures)
    {
        try
        {
            restore();
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }
    }

    public static void SetGameModeOverride(bool enabled)
    {
        lock (Gate)
        {
            EnsureWindows();
            State state = LoadState();
            if (state.GameModeOverrideActive == enabled)
                return;

            if (enabled)
            {
                RegistrySnapshot original = ReadDword(GameBarKey, GameModeValue);
                state.GameModeOriginalValueExists = original.Exists;
                state.GameModeOriginalValue = original.Value;
                state.GameModeOverrideActive = true;
                SaveState(state);
                try
                {
                    WriteDword(GameBarKey, GameModeValue, 1);
                }
                catch (Exception applyFailure)
                {
                    RollbackRegistryOverride(
                        state,
                        GameBarKey,
                        GameModeValue,
                        original,
                        () =>
                        {
                            state.GameModeOverrideActive = false;
                            state.GameModeOriginalValueExists = false;
                            state.GameModeOriginalValue = 0;
                        },
                        applyFailure
                    );
                    throw;
                }
                return;
            }

            RestoreDword(
                GameBarKey,
                GameModeValue,
                new RegistrySnapshot(state.GameModeOriginalValueExists, state.GameModeOriginalValue)
            );
            state.GameModeOverrideActive = false;
            state.GameModeOriginalValueExists = false;
            state.GameModeOriginalValue = 0;
            SaveState(state);
        }
    }

    public static void SetBackgroundRecordingDisabled(bool disabled)
    {
        lock (Gate)
        {
            EnsureWindows();
            State state = LoadState();
            if (state.GameDvrOverrideActive == disabled)
                return;

            if (disabled)
            {
                RegistrySnapshot original = ReadDword(GameDvrKey, HistoricalVideoValue);
                state.GameDvrOriginalValueExists = original.Exists;
                state.GameDvrOriginalValue = original.Value;
                state.GameDvrOverrideActive = true;
                SaveState(state);
                try
                {
                    WriteDword(GameDvrKey, HistoricalVideoValue, 0);
                }
                catch (Exception applyFailure)
                {
                    RollbackRegistryOverride(
                        state,
                        GameDvrKey,
                        HistoricalVideoValue,
                        original,
                        () =>
                        {
                            state.GameDvrOverrideActive = false;
                            state.GameDvrOriginalValueExists = false;
                            state.GameDvrOriginalValue = 0;
                        },
                        applyFailure
                    );
                    throw;
                }
                return;
            }

            RestoreDword(
                GameDvrKey,
                HistoricalVideoValue,
                new RegistrySnapshot(state.GameDvrOriginalValueExists, state.GameDvrOriginalValue)
            );
            state.GameDvrOverrideActive = false;
            state.GameDvrOriginalValueExists = false;
            state.GameDvrOriginalValue = 0;
            SaveState(state);
        }
    }

    public static void SetHighPerformancePowerPlan(bool enabled)
    {
        lock (Gate)
        {
            EnsureWindows();
            State state = LoadState();
            if (state.PowerPlanOverrideActive == enabled)
                return;

            if (enabled)
            {
                Guid original = GetActivePowerScheme();
                state.OriginalPowerPlanGuid = original.ToString("D");
                state.PowerPlanOverrideActive = true;
                SaveState(state);
                try
                {
                    SetPowerScheme(HighPerformanceScheme);
                    if (GetActivePowerScheme() != HighPerformanceScheme)
                        throw new IOException("Windows did not retain the High performance power plan");
                }
                catch (Exception applyFailure)
                {
                    try
                    {
                        SetPowerScheme(original);
                        state.PowerPlanOverrideActive = false;
                        state.OriginalPowerPlanGuid = "";
                        SaveState(state);
                    }
                    catch (Exception rollbackFailure)
                    {
                        throw new AggregateException(
                            "The High performance plan could not be applied, and the previous plan could not be restored.",
                            applyFailure,
                            rollbackFailure
                        );
                    }
                    throw;
                }
                return;
            }

            if (!Guid.TryParse(state.OriginalPowerPlanGuid, out Guid previous))
                throw new InvalidDataException("The saved original Windows power plan is missing or invalid");
            SetPowerScheme(previous);
            if (GetActivePowerScheme() != previous)
                throw new IOException("Windows did not restore the original power plan");
            state.PowerPlanOverrideActive = false;
            state.OriginalPowerPlanGuid = "";
            SaveState(state);
        }
    }

    public static void SetWindowedGameOptimizations(int targetMode)
    {
        lock (Gate)
        {
            EnsureWindows();
            if (targetMode is < 0 or > 2)
                throw new ArgumentOutOfRangeException(nameof(targetMode));
            if (targetMode != 0 && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
                throw new PlatformNotSupportedException("Optimizations for windowed games require Windows 11 22H2 or later");

            State state = LoadState();
            const string keyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
            const string valueName = "DirectXUserGlobalSettings";
            const string settingName = "SwapEffectUpgradeEnable";

            if (targetMode == 0)
            {
                if (!state.WindowedGameOptimizationOverrideActive)
                    return;

                RegistryValueKind originalKind =
                    state.WindowedGameOptimizationOriginalValueKind == (int)RegistryValueKind.ExpandString
                        ? RegistryValueKind.ExpandString
                        : RegistryValueKind.String;
                RestoreWindowedGameOptimizationOriginal(
                    new RegistryStringSnapshot(
                        state.WindowedGameOptimizationOriginalValueExists,
                        originalKind,
                        state.WindowedGameOptimizationOriginalValue
                    )
                );
                state.WindowedGameOptimizationOverrideActive = false;
                state.WindowedGameOptimizationConfiguredMode = 0;
                state.WindowedGameOptimizationOriginalValueExists = false;
                state.WindowedGameOptimizationOriginalValue = "";
                state.WindowedGameOptimizationOriginalEntries = [];
                SaveState(state);
                return;
            }

            RegistryStringSnapshot current = ReadString(keyPath, valueName);
            bool alreadyOverridden = state.WindowedGameOptimizationOverrideActive;
            int previousMode = state.WindowedGameOptimizationConfiguredMode;
            if (!alreadyOverridden)
            {
                state.WindowedGameOptimizationOriginalValueExists = current.Exists;
                state.WindowedGameOptimizationOriginalValueKind = (int)current.Kind;
                state.WindowedGameOptimizationOriginalValue = current.Value;
                state.WindowedGameOptimizationOriginalEntries = GetSettingEntries(current.Value, settingName);
            }

            state.WindowedGameOptimizationOverrideActive = true;
            state.WindowedGameOptimizationConfiguredMode = targetMode;
            SaveState(state);

            string requestedValue = targetMode == 1 ? "SwapEffectUpgradeEnable=1" : "SwapEffectUpgradeEnable=0";
            try
            {
                UpdateStringSetting(
                    keyPath,
                    valueName,
                    settingName,
                    [requestedValue],
                    current.Exists,
                    current.Kind,
                    current.Value
                );
            }
            catch (Exception applyFailure)
            {
                try
                {
                    RestoreWindowedGameOptimizationOriginal(current);
                    if (alreadyOverridden)
                    {
                        state.WindowedGameOptimizationConfiguredMode = previousMode;
                    }
                    else
                    {
                        state.WindowedGameOptimizationOverrideActive = false;
                        state.WindowedGameOptimizationConfiguredMode = 0;
                        state.WindowedGameOptimizationOriginalValueExists = false;
                        state.WindowedGameOptimizationOriginalValue = "";
                        state.WindowedGameOptimizationOriginalEntries = [];
                    }
                    SaveState(state);
                }
                catch (Exception rollbackFailure)
                {
                    throw new AggregateException(
                        "Windowed-game optimization could not be changed, and the previous DirectX settings could not be restored. The saved override state was kept for retry.",
                        applyFailure,
                        rollbackFailure
                    );
                }
                throw;
            }
        }
    }

    public static async Task SetHagsModeAsync(string mode)
    {
        EnsureWindows();
        int targetMode = mode.Trim().ToLowerInvariant() switch
        {
            "default" => 0,
            "disabled" => 1,
            "enabled" => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), "HAGS mode must be Default, Disabled, or Enabled.")
        };

        if (targetMode == 0)
        {
            lock (Gate)
            {
                if (!LoadState().HagsOverrideActive)
                    return;
            }
        }

        if (!ProcessElevation.IsAdministrator())
        {
            string targetName = targetMode switch
            {
                0 => "default",
                1 => "disable",
                _ => "enable"
            };
            using Process? elevated = ProcessElevation.StartElevated(["cli", "windows", "hags", targetName]);
            if (elevated == null)
                throw new OperationCanceledException("Administrator approval was cancelled.");
            await elevated.WaitForExitAsync().ConfigureAwait(false);
            if (elevated.ExitCode != 0)
                throw new InvalidOperationException("The elevated HAGS change failed. Check the Voidstrap log for details.");
            return;
        }

        SetHagsMode(targetMode);
    }

    public static void SetHagsMode(int targetMode)
    {
        lock (Gate)
        {
            EnsureWindows();
            if (targetMode is < 0 or > 2)
                throw new ArgumentOutOfRangeException(nameof(targetMode));

            const string keyPath = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
            const string valueName = "HwSchMode";
            State state = LoadState();

            if (targetMode == 0)
            {
                if (!state.HagsOverrideActive)
                    return;
                if (!ProcessElevation.IsAdministrator())
                    throw new UnauthorizedAccessException("Restoring the original Hardware-Accelerated GPU Scheduling setting requires administrator permissions.");
                RestoreDword(
                    RegistryHive.LocalMachine,
                    keyPath,
                    valueName,
                    new RegistrySnapshot(state.HagsOriginalValueExists, state.HagsOriginalValue)
                );
                state.HagsOverrideActive = false;
                state.HagsConfiguredMode = 0;
                state.HagsOriginalValueExists = false;
                state.HagsOriginalValue = 0;
                SaveState(state);
                return;
            }

            if (!ProcessElevation.IsAdministrator())
                throw new UnauthorizedAccessException("Changing Hardware-Accelerated GPU Scheduling requires administrator permissions.");
            if (state.HagsOverrideActive && state.HagsConfiguredMode is not (1 or 2))
                throw new InvalidDataException("The saved HAGS override mode is invalid and must be restored before it can be changed.");

            RegistrySnapshot original = state.HagsOverrideActive
                ? new RegistrySnapshot(state.HagsOriginalValueExists, state.HagsOriginalValue)
                : ReadDword(RegistryHive.LocalMachine, keyPath, valueName);
            int previousConfiguredMode = state.HagsConfiguredMode;
            bool hadOverride = state.HagsOverrideActive;
            if (!hadOverride)
            {
                state.HagsOriginalValueExists = original.Exists;
                state.HagsOriginalValue = original.Value;
            }
            state.HagsOverrideActive = true;
            state.HagsConfiguredMode = targetMode;
            SaveState(state);

            try
            {
                WriteDword(RegistryHive.LocalMachine, keyPath, valueName, targetMode);
            }
            catch (Exception applyFailure)
            {
                try
                {
                    if (hadOverride)
                    {
                        WriteDword(RegistryHive.LocalMachine, keyPath, valueName, previousConfiguredMode);
                        state.HagsConfiguredMode = previousConfiguredMode;
                    }
                    else
                    {
                        RestoreDword(RegistryHive.LocalMachine, keyPath, valueName, original);
                        state.HagsOverrideActive = false;
                        state.HagsConfiguredMode = 0;
                        state.HagsOriginalValueExists = false;
                        state.HagsOriginalValue = 0;
                    }
                    SaveState(state);
                }
                catch (Exception rollbackFailure)
                {
                    throw new AggregateException(
                        "HAGS could not be configured, and the previous system setting could not be restored. The saved override state was kept for retry.",
                        applyFailure,
                        rollbackFailure
                    );
                }
                throw;
            }
        }
    }

    private static RegistrySnapshot ReadDword(RegistryHive hive, string keyPath, string valueName)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? key = baseKey.OpenSubKey(keyPath, writable: false);
        if (key == null || !key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase))
            return new RegistrySnapshot(false, 0);
        if (key.GetValueKind(valueName) != RegistryValueKind.DWord)
            throw new InvalidDataException("The existing Windows setting is not a DWORD value: " + valueName);
        object? value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value is int number
            ? new RegistrySnapshot(true, number)
            : throw new InvalidDataException("The existing Windows setting could not be read: " + valueName);
    }

    private static void WriteDword(RegistryHive hive, string keyPath, string valueName, int value)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey key = baseKey.CreateSubKey(keyPath, writable: true)
            ?? throw new IOException("Could not open the Windows registry key: " + keyPath);
        key.SetValue(valueName, value, RegistryValueKind.DWord);
        if (key.GetValueKind(valueName) != RegistryValueKind.DWord || key.GetValue(valueName) is not int actual || actual != value)
            throw new IOException("Windows did not retain the requested registry value: " + valueName);
    }

    private static void RestoreDword(RegistryHive hive, string keyPath, string valueName, RegistrySnapshot original)
    {
        if (original.Exists)
        {
            WriteDword(hive, keyPath, valueName, original.Value);
            return;
        }

        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey? key = baseKey.OpenSubKey(keyPath, writable: true);
        if (key == null)
            return;
        key.DeleteValue(valueName, throwOnMissingValue: false);
    }

    private static RegistryStringSnapshot ReadString(string keyPath, string valueName)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        if (key == null || !key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase))
            return new RegistryStringSnapshot(false, RegistryValueKind.String, "");
        RegistryValueKind kind = key.GetValueKind(valueName);
        if (kind is not (RegistryValueKind.String or RegistryValueKind.ExpandString))
            throw new InvalidDataException("The existing DirectX settings value is not a string: " + valueName);
        object? value = key.GetValue(valueName, "", RegistryValueOptions.DoNotExpandEnvironmentNames);
        return new RegistryStringSnapshot(true, kind, value as string ?? "");
    }

    private static List<string> GetSettingEntries(string value, string settingName) =>
        value.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => IsSettingEntry(entry, settingName))
            .ToList();

    private static bool IsSettingEntry(string entry, string settingName)
    {
        int separator = entry.IndexOf('=');
        return separator > 0 && entry[..separator].Trim().Equals(settingName, StringComparison.OrdinalIgnoreCase);
    }

    private static void RestoreWindowedGameOptimizationOriginal(RegistryStringSnapshot original)
    {
        const string keyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
        const string valueName = "DirectXUserGlobalSettings";
        if (original.Exists)
        {
            WriteString(keyPath, valueName, original.Value, original.Kind);
            return;
        }

        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    private static void UpdateStringSetting(
        string keyPath,
        string valueName,
        string settingName,
        IReadOnlyList<string> replacementEntries,
        bool originalValueExisted,
        RegistryValueKind originalValueKind,
        string originalValue
    )
    {
        RegistryStringSnapshot current = ReadString(keyPath, valueName);
        string baseValue = current.Exists ? current.Value : originalValueExisted ? originalValue : "";
        List<string> entries = baseValue
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => !IsSettingEntry(entry, settingName))
            .ToList();
        entries.AddRange(replacementEntries);
        if (entries.Count == 0 && !originalValueExisted)
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            key?.DeleteValue(valueName, throwOnMissingValue: false);
            return;
        }

        RegistryValueKind kind = current.Exists ? current.Kind : originalValueKind;
        WriteString(keyPath, valueName, string.Join(';', entries) + (entries.Count > 0 ? ";" : ""), kind);
    }

    private static void WriteString(string keyPath, string valueName, string value, RegistryValueKind kind)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true)
            ?? throw new IOException("Could not open the current-user registry key: " + keyPath);
        key.SetValue(valueName, value, kind);
        if (key.GetValueKind(valueName) != kind || !string.Equals(
            key.GetValue(valueName, "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string,
            value,
            StringComparison.Ordinal
        ))
        {
            throw new IOException("Windows did not retain the requested DirectX setting: " + valueName);
        }
    }

    private static void RollbackRegistryOverride(
        State state,
        string keyPath,
        string valueName,
        RegistrySnapshot original,
        Action clearSnapshot,
        Exception applyFailure
    )
    {
        try
        {
            RestoreDword(keyPath, valueName, original);
            clearSnapshot();
            SaveState(state);
        }
        catch (Exception rollbackFailure)
        {
            throw new AggregateException(
                "The Windows gaming setting could not be applied, and its original value could not be restored. The saved override state was kept so it can be retried.",
                applyFailure,
                rollbackFailure
            );
        }
    }

    private static RegistrySnapshot ReadDword(string keyPath, string valueName)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        if (key == null || !key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase))
            return new RegistrySnapshot(false, 0);
        if (key.GetValueKind(valueName) != RegistryValueKind.DWord)
            throw new InvalidDataException("The existing Windows setting is not a DWORD value: " + valueName);
        object? value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value is int number
            ? new RegistrySnapshot(true, number)
            : throw new InvalidDataException("The existing Windows setting could not be read: " + valueName);
    }

    private static void WriteDword(string keyPath, string valueName, int value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true)
            ?? throw new IOException("Could not open the current-user registry key: " + keyPath);
        key.SetValue(valueName, value, RegistryValueKind.DWord);
        if (key.GetValueKind(valueName) != RegistryValueKind.DWord || key.GetValue(valueName) is not int actual || actual != value)
            throw new IOException("Windows did not retain the requested registry value: " + valueName);
    }

    private static void RestoreDword(string keyPath, string valueName, RegistrySnapshot original)
    {
        if (original.Exists)
        {
            WriteDword(keyPath, valueName, original.Value);
            return;
        }

        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
        if (key == null)
            return;
        key.DeleteValue(valueName, throwOnMissingValue: false);
    }

    private static State LoadState()
    {
        EnsureWindows();
        if (!Paths.Initialized)
            throw new InvalidOperationException("Voidstrap storage paths are not initialized");
        string path = StatePath;
        if (!File.Exists(path) && !File.Exists(path + ".bak"))
            return new State();
        if (
            !JsonFile.TryLoad(
                path,
                JsonOptions.Tolerant,
                out State? state,
                out _,
                out Exception? failure,
                maximumBytes: 16 * 1024
            )
            || state == null
        )
        {
            throw new InvalidDataException(
                "The saved Windows gaming optimization state could not be read. No system setting was changed.",
                failure
            );
        }
        return state;
    }

    private static void SaveState(State state)
    {
        if (!Paths.Initialized)
            throw new InvalidOperationException("Voidstrap storage paths are not initialized");
        JsonFile.SerializeAtomic(StatePath, state, JsonOptions.Indented);
    }

    private static Guid GetActivePowerScheme()
    {
        uint result = PowerGetActiveScheme(IntPtr.Zero, out IntPtr memory);
        if (result != ErrorSuccess)
            throw new Win32Exception((int)result, "Could not read the active Windows power plan");
        if (memory == IntPtr.Zero)
            throw new IOException("Windows returned an empty active power plan identifier");
        try
        {
            return Marshal.PtrToStructure<Guid>(memory);
        }
        finally
        {
            LocalFree(memory);
        }
    }

    private static void SetPowerScheme(Guid scheme)
    {
        uint result = PowerSetActiveScheme(IntPtr.Zero, ref scheme);
        if (result != ErrorSuccess)
            throw new Win32Exception((int)result, "Could not change the active Windows power plan");
    }

    private static void EnsureWindows()
    {
        if (!Platform.IsWindows)
            throw new PlatformNotSupportedException("Windows gaming optimizations are available only on Windows");
    }
}

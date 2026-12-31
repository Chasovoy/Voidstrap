using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
    }

    private readonly record struct RegistrySnapshot(bool Exists, int Value);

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

    public static void RestoreAll()
    {
        EnsureWindows();
        List<Exception> failures = [];
        TryRestore(() => SetGameModeOverride(false), failures);
        TryRestore(() => SetBackgroundRecordingDisabled(false), failures);
        TryRestore(() => SetHighPerformancePowerPlan(false), failures);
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

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Voidstrap.Advisor;

/// <summary>
/// Normalizes the existing setting defaults and delegates boolean rule evaluation to Rust.
/// </summary>
internal static partial class NativeControlSettingAnalyzer
{
    private const ushort LaunchBypass = 1 << 0;
    private const ushort FastFlagsEnabled = 1 << 1;
    private const ushort UpdateChecks = 1 << 2;
    private const ushort CrashReportsDisabled = 1 << 3;
    private const ushort SoftwareRender = 1 << 4;
    private const ushort ColorSimulation = 1 << 5;
    private const ushort Analytics = 1 << 6;
    private const ushort LogExport = 1 << 7;
    private const ushort CustomChannel = 1 << 8;
    private const ushort ForceReinstall = 1 << 9;
    private const ushort NotificationWindow = 1 << 10;
    private const ushort UpdateNotices = 1 << 11;
    private const int StatusOk = 0;

    [LibraryImport("voidcontrol", EntryPoint = "voidcontrol_analyze_settings")]
    private static partial int Analyze(ushort enabled, out uint findings);

    internal static bool TryAnalyze(
        IReadOnlyDictionary<string, string?> settings,
        out uint findings
    )
    {
        findings = 0;
        if (!NativeControlPresets.IsAvailable)
            return false;

        ushort enabled = 0;
        Set(ref enabled, LaunchBypass, ReadBool(settings, "LaunchWithoutVoidstrap", false));
        Set(ref enabled, FastFlagsEnabled, ReadBool(settings, "UseFastFlagManager", true));
        Set(ref enabled, UpdateChecks, ReadBool(settings, "CheckForUpdates", true));
        Set(ref enabled, CrashReportsDisabled, ReadBool(settings, "DisableCrash", false));
        Set(ref enabled, SoftwareRender, ReadBool(settings, "WPFSoftwareRender", false));
        Set(ref enabled, ColorSimulation, ReadBool(settings, "ColorBlindnessSimulate", false));
        Set(ref enabled, Analytics, ReadBool(settings, "EnableAnalytics", true));
        Set(ref enabled, LogExport, ReadBool(settings, "ShouldExportLogs", true));
        Set(ref enabled, CustomChannel, ReadBool(settings, "IsChannelEnabled", false));
        Set(ref enabled, ForceReinstall, ReadBool(settings, "ForceRobloxReinstall", false));
        Set(ref enabled, NotificationWindow, ReadBool(settings, "NotificationWindowShow", true));
        Set(ref enabled, UpdateNotices, ReadBool(settings, "NotifyUpdates", true));

        try
        {
            return Analyze(enabled, out findings) == StatusOk;
        }
        catch (Exception exception) when (
            exception is DllNotFoundException
            or EntryPointNotFoundException
            or BadImageFormatException
            or MarshalDirectiveException
        )
        {
            findings = 0;
            return false;
        }
    }

    private static void Set(ref ushort value, ushort bit, bool enabled)
    {
        if (enabled)
            value |= bit;
    }

    private static bool ReadBool(
        IReadOnlyDictionary<string, string?> settings,
        string key,
        bool fallback
    )
    {
        if (!settings.TryGetValue(key, out string? value) || string.IsNullOrWhiteSpace(value))
            return fallback;

        if (bool.TryParse(value, out bool parsed))
            return parsed;

        return value == "1" ? true : value == "0" ? false : fallback;
    }
}

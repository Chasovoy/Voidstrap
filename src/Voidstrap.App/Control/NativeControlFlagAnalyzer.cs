using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Voidstrap.Advisor;

[StructLayout(LayoutKind.Sequential, Pack = 4, Size = 16)]
internal struct NativeFlagSnapshot
{
    internal byte PreferD3D11;
    internal byte PreferVulkan;
    internal byte PreferOpenGl;
    internal byte DebugGraySky;
    internal byte TextureOverrideEnabled;
    internal int TextureQuality;
    internal uint FlagCount;
}

/// <summary>
/// Sends a normalized FastFlag snapshot to the Rust rule evaluator.
/// Missing or older native libraries use the managed compatibility path.
/// </summary>
internal static partial class NativeControlFlagAnalyzer
{
    private const string Library = "voidcontrol";
    private const int StatusOk = 0;

    [LibraryImport(Library, EntryPoint = "voidcontrol_analyze_flags")]
    private static partial int Analyze(ref NativeFlagSnapshot input, out uint findings);

    internal static bool TryAnalyze(
        IReadOnlyDictionary<string, string?> flags,
        out uint findings
    )
    {
        findings = 0;
        if (!NativeControlPresets.IsAvailable)
            return false;

        NativeFlagSnapshot snapshot = new()
        {
            PreferD3D11 = IsOn(flags, "FFlagDebugGraphicsPreferD3D11") ? (byte)1 : (byte)0,
            PreferVulkan = IsOn(flags, "FFlagDebugGraphicsPreferVulkan") ? (byte)1 : (byte)0,
            PreferOpenGl = IsOn(flags, "FFlagDebugGraphicsPreferOpenGL") ? (byte)1 : (byte)0,
            DebugGraySky = IsOn(flags, "FFlagDebugSkyGray") ? (byte)1 : (byte)0,
            TextureOverrideEnabled = IsOn(flags, "DFFlagTextureQualityOverrideEnabled") ? (byte)1 : (byte)0,
            TextureQuality = ParseInt(GetFlag(flags, "DFIntTextureQualityOverride"), -1),
            FlagCount = (uint)flags.Count,
        };

        try
        {
            return Analyze(ref snapshot, out findings) == StatusOk;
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

    private static bool IsOn(IReadOnlyDictionary<string, string?> flags, string key)
    {
        string? value = GetFlag(flags, key);
        return value != null
            && (
                value.Equals("true", StringComparison.OrdinalIgnoreCase)
                || value.Equals("1", StringComparison.Ordinal)
            );
    }

    private static string? GetFlag(IReadOnlyDictionary<string, string?> flags, string key)
    {
        if (flags.TryGetValue(key, out string? direct))
            return direct;

        foreach (KeyValuePair<string, string?> pair in flags)
        {
            if (pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                return pair.Value;
        }

        return null;
    }

    private static int ParseInt(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : fallback;
}

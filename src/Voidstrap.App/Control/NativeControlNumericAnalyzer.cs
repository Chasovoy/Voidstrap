using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace Voidstrap.Advisor;

[StructLayout(LayoutKind.Sequential)]
internal struct NativeControlNumericSnapshot
{
    internal int ProcessorCount;
    internal int CpuLimit;
    internal int CpuLimitIsNumeric;
    internal int MaxConcurrentDownloads;
    internal int MaxDownloadSegments;
    internal int DownloadBufferKb;
    internal double CustomFontScale;
    internal int FrameGenerationModeIndex;
    internal int MotionBlurStrengthIndex;
}

/// <summary>
/// Preserves the existing C# parsing/default contract and delegates numeric
/// Control Center rule evaluation to the Windows-native Rust library.
/// </summary>
internal static partial class NativeControlNumericAnalyzer
{
    internal const uint FindingCpuPinned = 1 << 0;
    internal const uint FindingCpuOver = 1 << 1;
    internal const uint FindingDownloadsSlow = 1 << 2;
    internal const uint FindingDownloadsHot = 1 << 3;
    internal const uint FindingSegmentsHot = 1 << 4;
    internal const uint FindingBufferTiny = 1 << 5;
    internal const uint FindingFontScale = 1 << 6;
    internal const uint FindingLatencyStack = 1 << 7;

    private const int StatusOk = 0;

    [LibraryImport("voidcontrol", EntryPoint = "voidcontrol_analyze_numeric_settings")]
    private static partial int AnalyzeNative(
        in NativeControlNumericSnapshot input,
        out uint findings
    );

    internal static uint Analyze(
        IReadOnlyDictionary<string, string?> settings,
        int processorCount,
        out NativeControlNumericSnapshot snapshot
    )
    {
        ArgumentNullException.ThrowIfNull(settings);

        string cpu = settings.TryGetValue("SelectedCpuPriority", out string? configuredCpu)
            ? configuredCpu ?? "Automatic"
            : "Automatic";

        int cpuLimit = 0;
        bool cpuLimitIsNumeric =
            !cpu.Equals("Automatic", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(
                cpu.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(),
                out cpuLimit
            );

        snapshot = new NativeControlNumericSnapshot
        {
            ProcessorCount = Math.Max(1, processorCount),
            CpuLimit = cpuLimit,
            CpuLimitIsNumeric = cpuLimitIsNumeric ? 1 : 0,
            MaxConcurrentDownloads = ReadInt(settings, "MaxConcurrentDownloads", 20),
            MaxDownloadSegments = ReadInt(settings, "MaxDownloadSegments", 12),
            DownloadBufferKb = ReadInt(settings, "DownloadBufferKb", 2048),
            CustomFontScale = ReadDouble(settings, "CustomFontScale", 1),
            FrameGenerationModeIndex = ReadInt(settings, "FrameGenModeIndex", 0),
            MotionBlurStrengthIndex = ReadInt(settings, "MotionBlurStrengthIndex", 0),
        };

        if (NativeControlPresets.IsAvailable && HasCompatibleLayout())
        {
            try
            {
                if (AnalyzeNative(in snapshot, out uint nativeFindings) == StatusOk)
                    return nativeFindings;
            }
            catch (Exception exception) when (
                exception is DllNotFoundException
                or EntryPointNotFoundException
                or BadImageFormatException
                or MarshalDirectiveException
            )
            {
                // Older native libraries use the managed evaluator until rebuilt.
            }
        }

        return AnalyzeManaged(snapshot);
    }

    private static bool HasCompatibleLayout() =>
        Marshal.SizeOf<NativeControlNumericSnapshot>() == 40
        && Marshal.OffsetOf<NativeControlNumericSnapshot>(nameof(NativeControlNumericSnapshot.ProcessorCount)).ToInt32() == 0
        && Marshal.OffsetOf<NativeControlNumericSnapshot>(nameof(NativeControlNumericSnapshot.CpuLimit)).ToInt32() == 4
        && Marshal.OffsetOf<NativeControlNumericSnapshot>(nameof(NativeControlNumericSnapshot.CpuLimitIsNumeric)).ToInt32() == 8
        && Marshal.OffsetOf<NativeControlNumericSnapshot>(nameof(NativeControlNumericSnapshot.MaxConcurrentDownloads)).ToInt32() == 12
        && Marshal.OffsetOf<NativeControlNumericSnapshot>(nameof(NativeControlNumericSnapshot.MaxDownloadSegments)).ToInt32() == 16
        && Marshal.OffsetOf<NativeControlNumericSnapshot>(nameof(NativeControlNumericSnapshot.DownloadBufferKb)).ToInt32() == 20
        && Marshal.OffsetOf<NativeControlNumericSnapshot>(nameof(NativeControlNumericSnapshot.CustomFontScale)).ToInt32() == 24
        && Marshal.OffsetOf<NativeControlNumericSnapshot>(nameof(NativeControlNumericSnapshot.FrameGenerationModeIndex)).ToInt32() == 32
        && Marshal.OffsetOf<NativeControlNumericSnapshot>(nameof(NativeControlNumericSnapshot.MotionBlurStrengthIndex)).ToInt32() == 36;

    private static int ReadInt(
        IReadOnlyDictionary<string, string?> settings,
        string key,
        int fallback
    ) =>
        settings.TryGetValue(key, out string? value)
        && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : fallback;

    private static double ReadDouble(
        IReadOnlyDictionary<string, string?> settings,
        string key,
        double fallback
    ) =>
        settings.TryGetValue(key, out string? value)
        && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            ? parsed
            : fallback;

    private static uint AnalyzeManaged(NativeControlNumericSnapshot input)
    {
        uint findings = 0;

        if (input.CpuLimitIsNumeric != 0)
        {
            if (input.CpuLimit <= 1 && input.ProcessorCount >= 4)
                findings |= FindingCpuPinned;
            else if (input.CpuLimit > input.ProcessorCount)
                findings |= FindingCpuOver;
        }

        if (input.MaxConcurrentDownloads is > 0 and < 4)
            findings |= FindingDownloadsSlow;
        else if (input.MaxConcurrentDownloads > 48)
            findings |= FindingDownloadsHot;

        if (input.MaxDownloadSegments > 32)
            findings |= FindingSegmentsHot;

        if (input.DownloadBufferKb is > 0 and < 256)
            findings |= FindingBufferTiny;

        if (input.CustomFontScale < 0.75 || input.CustomFontScale > 1.8)
            findings |= FindingFontScale;

        if (input.FrameGenerationModeIndex > 0 && input.MotionBlurStrengthIndex > 0)
            findings |= FindingLatencyStack;

        return findings;
    }
}

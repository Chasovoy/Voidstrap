using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Voidstrap.Advisor;

/// <summary>
/// Converts ordered Control Center findings into the native allowlisted Safe Fix map.
/// The adapter preserves report order and falls back to the managed evaluator when
/// the current native library does not expose this entry point.
/// </summary>
internal static unsafe partial class NativeControlSafeFixAnalyzer
{
    // These byte values are ABI identifiers; keep them synchronized with
    // safe_fix_for_finding() in native/voidcontrol/src/lib.rs.
    private const byte FindingBypassLauncher = 1;
    private const byte FindingPriorityRealtimeLegacy = 2;
    private const byte FindingPriorityHigh = 3;
    private const byte FindingCpuPinned = 4;
    private const byte FindingCpuOver = 5;
    private const byte FindingDownloadsHot = 6;
    private const byte FindingSegmentsHot = 7;
    private const byte FindingBufferTiny = 8;

    private const int StatusOk = 0;
    private const int MaximumFindingCount = 256;
    private const int MaximumFixCount = 6;
    private const int OutputCapacity = MaximumFixCount * 2;

    [LibraryImport("voidcontrol", EntryPoint = "voidcontrol_analyze_safe_fixes")]
    private static partial int Analyze(
        byte* findingIds,
        nuint findingCount,
        byte* output,
        nuint outputCapacity,
        out nuint outputCount
    );

    internal static bool TryAnalyze(
        ControlReport report,
        out IReadOnlyDictionary<string, string> fixes
    )
    {
        ArgumentNullException.ThrowIfNull(report);
        fixes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!NativeControlPresets.IsAvailable || report.Findings.Count > MaximumFindingCount)
            return false;

        List<byte> findingIds = [];
        foreach (ControlFinding finding in report.Findings)
        {
            byte id = finding.Id switch
            {
                "bypass-launcher" => FindingBypassLauncher,
                "priority-realtime-legacy" => FindingPriorityRealtimeLegacy,
                "priority-high" => FindingPriorityHigh,
                "cpu-pinned" => FindingCpuPinned,
                "cpu-over" => FindingCpuOver,
                "downloads-hot" => FindingDownloadsHot,
                "segments-hot" => FindingSegmentsHot,
                "buffer-tiny" => FindingBufferTiny,
                _ => 0,
            };

            if (id != 0)
                findingIds.Add(id);
        }

        byte[] input = findingIds.ToArray();
        byte* output = stackalloc byte[OutputCapacity];
        for (int i = 0; i < OutputCapacity; i++)
            output[i] = 0;

        try
        {
            int status;
            nuint outputCount;
            if (input.Length == 0)
            {
                status = Analyze(
                    null,
                    0,
                    output,
                    (nuint)OutputCapacity,
                    out outputCount
                );
            }
            else
            {
                fixed (byte* inputPointer = input)
                {
                    status = Analyze(
                        inputPointer,
                        (nuint)input.Length,
                        output,
                        (nuint)OutputCapacity,
                        out outputCount
                    );
                }
            }

            if (status != StatusOk || outputCount > MaximumFixCount)
                return false;

            Dictionary<string, string> decoded = new(StringComparer.Ordinal);
            for (int index = 0; index < (int)outputCount; index++)
            {
                byte settingId = output[index * 2];
                byte valueId = output[index * 2 + 1];

                (string key, string value) = (settingId, valueId) switch
                {
                    (1, 1) => ("LaunchWithoutVoidstrap", "false"),
                    (2, 2) => ("PriorityLimit", "Above Normal"),
                    (3, 3) => ("SelectedCpuPriority", "Automatic"),
                    (4, 4) => ("MaxConcurrentDownloads", "20"),
                    (5, 5) => ("MaxDownloadSegments", "12"),
                    (6, 6) => ("DownloadBufferKb", "2048"),
                    _ => (string.Empty, string.Empty),
                };

                if (key.Length == 0 || !decoded.TryAdd(key, value))
                    return false;
            }

            fixes = decoded;
            return true;
        }
        catch (Exception exception) when (
            exception is DllNotFoundException
            or EntryPointNotFoundException
            or BadImageFormatException
            or MarshalDirectiveException
        )
        {
            return false;
        }
    }
}

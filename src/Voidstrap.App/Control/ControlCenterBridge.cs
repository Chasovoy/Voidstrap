using System.Reflection;

namespace Voidstrap.Advisor;

internal static class ControlCenterBridge
{
    public static Dictionary<string, string?> ReadSettings(AppSettings settings)
    {
        string[] keys =
        [
            "CheckForUpdates",
            "NotifyUpdates",
            "UseFastFlagManager",
            "LaunchWithoutVoidstrap",
            "OptimizeRoblox",
            "PriorityLimit",
            "SelectedCpuPriority",
            "MaxCpuCores",
            "FpsUnlockerEnabled",
            "FrameGenModeIndex",
            "FrameGenOverlayShow",
            "MotionBlurStrengthIndex",
            "MotionBlurCustomAmount",
            "MaxConcurrentDownloads",
            "MaxDownloadSegments",
            "DownloadBufferKb",
            "EnableAnalytics",
            "ShouldExportLogs",
            "ShouldExportConfig",
            "DisableCrash",
            "WPFSoftwareRender",
            "IsChannelEnabled",
            "ForceRobloxReinstall",
            "ColorBlindnessSimulate",
            "CustomFontScale",
            "MultiAccount",
            "NotificationWindowShow",
            "EnableHeadsetLoudness",
            "DuckRobloxAudioOnUnfocus",
            "DisableSplashScreen",
        ];

        Dictionary<string, string?> snapshot = new(StringComparer.Ordinal);
        foreach (string key in keys)
        {
            PropertyInfo? property = typeof(AppSettings).GetProperty(key, BindingFlags.Instance | BindingFlags.Public);
            if (property == null || !property.CanRead)
            {
                continue;
            }

            object? value = property.GetValue(settings);
            snapshot[key] = value switch
            {
                null => null,
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString(),
            };
        }

        return snapshot;
    }

    public static Dictionary<string, string?> ReadFlags(IDictionary<string, object>? flags)
    {
        Dictionary<string, string?> snapshot = new(StringComparer.Ordinal);
        if (flags == null)
        {
            return snapshot;
        }

        foreach (KeyValuePair<string, object> pair in flags)
        {
            snapshot[pair.Key] = pair.Value?.ToString();
        }

        return snapshot;
    }

    public static IReadOnlyList<ControlSettingChange> Preview(AppSettings settings, string presetId, int processorCount)
    {
        Dictionary<string, string?> current = ReadSettings(settings);
        IReadOnlyDictionary<string, string> preset = ControlAdvisor.GetPreset(presetId, processorCount);
        List<ControlSettingChange> changes = [];
        foreach (KeyValuePair<string, string> pair in preset)
        {
            string? existing = current.TryGetValue(pair.Key, out string? value) ? value : null;
            string currentText = string.IsNullOrWhiteSpace(existing) ? "—" : existing;
            if (!string.Equals(existing, pair.Value, StringComparison.OrdinalIgnoreCase))
            {
                changes.Add(new ControlSettingChange(pair.Key, currentText, pair.Value));
            }
        }

        return changes;
    }

    public static IReadOnlyList<string> Apply(AppSettings settings, string presetId, int processorCount)
    {
        IReadOnlyDictionary<string, string> preset = ControlAdvisor.GetPreset(presetId, processorCount);
        List<(PropertyInfo Property, object Value, string Description)> pending = [];

        foreach (KeyValuePair<string, string> pair in preset)
        {
            PropertyInfo? property = typeof(AppSettings).GetProperty(pair.Key, BindingFlags.Instance | BindingFlags.Public);
            if (property == null || !property.CanWrite || property.GetIndexParameters().Length != 0)
            {
                throw new InvalidOperationException("Setting " + pair.Key + " cannot be written.");
            }

            object? current = property.GetValue(settings);
            object parsed = Parse(property.PropertyType, pair.Value);
            if (!Equals(current, parsed))
            {
                pending.Add((property, parsed, pair.Key + " = " + pair.Value));
            }
        }

        foreach ((PropertyInfo property, object value, _) in pending)
        {
            property.SetValue(settings, value);
        }

        return pending.Select(item => item.Description).ToArray();
    }

    private static object Parse(Type propertyType, string value)
    {
        Type type = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        if (type == typeof(string))
        {
            return value;
        }

        if (type == typeof(bool))
        {
            return bool.Parse(value);
        }

        if (type.IsEnum)
        {
            return Enum.Parse(type, value, true);
        }

        return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
    }
}

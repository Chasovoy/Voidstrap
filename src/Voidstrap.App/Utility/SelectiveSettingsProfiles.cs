using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Voidstrap.Models.Persistable;

namespace Voidstrap.Utility;

internal static class SelectiveSettingsProfiles
{
    private const int CurrentFormatVersion = 1;
    private const long MaximumProfileBytes = 1_048_576;

    public static string DirectoryPath => Path.Combine(SettingsProfiles.DirectoryPath, "Selective");

    internal sealed class Profile
    {
        public int FormatVersion { get; set; }
        public string[] Categories { get; set; } = [];
        public Dictionary<string, JsonElement> Values { get; set; } = new(StringComparer.Ordinal);
    }

    internal sealed record SettingChange(string Name, string Current, string Next);

    internal sealed record PreviewResult(IReadOnlyList<SettingChange> Changes, string SettingsSnapshot);

    private static readonly IReadOnlyDictionary<string, string[]> CategoryProperties =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Performance"] =
            [
                "OptimizeRoblox",
                "ReduceMemoryOutOfFocus",
                "RobloxEfficiencyMode",
                "TasxOptimization",
                "RobloxMemoryLimitEnabled",
                "RobloxMemoryLimitMb",
                "PriorityLimit",
                "SelectedCpuPriority",
                "FpsUnlockerEnabled",
                "DuckRobloxAudioOnUnfocus",
            ],
            ["Downloads"] =
            [
                "MaxConcurrentDownloads",
                "MaxDownloadSegments",
                "DownloadBufferKb",
                "CompressRobloxInstalls",
            ],
            ["Privacy"] =
            [
                "EnableAnalytics",
                "ShouldExportConfig",
                "ShouldExportLogs",
            ],
            ["Appearance"] =
            [
                "Theme2",
                "UiZoomPercent",
                "CustomAccentColor",
                "CustomAccentGradient",
                "WindowBackdrop",
                "ClearFont",
                "WindowCornerStyle",
                "UiCornerScale",
            ],
        };

    private static readonly IReadOnlyDictionary<string, PropertyInfo> Properties =
        typeof(AppSettings)
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property =>
                property.CanRead
                && property.SetMethod is not null
                && property.GetIndexParameters().Length == 0
            )
            .ToDictionary(property => property.Name, StringComparer.Ordinal);

    public static string[] List() => SettingsProfiles.List(DirectoryPath);

    public static void Save(string name, IEnumerable<string> selectedCategories)
    {
        string[] categories = NormalizeCategories(selectedCategories);
        if (categories.Length == 0)
            throw new InvalidDataException("Select at least one settings category.");

        App.Settings.FlushDeferred();
        App.Settings.RefreshFromDisk();

        Dictionary<string, JsonElement> values = new(StringComparer.Ordinal);
        foreach (string propertyName in GetPropertyNames(categories))
        {
            PropertyInfo property = Properties[propertyName];
            object? value = property.GetValue(App.Settings.Prop);
            values.Add(propertyName, JsonSerializer.SerializeToElement(value, property.PropertyType, JsonOptions.Compact));
        }

        // Match full Settings Profiles: a pending ClearFont value is authoritative for snapshots.
        if (values.ContainsKey(nameof(AppSettings.ClearFont))
            && Voidstrap.UI.RestartNotificationService.TryGetPendingValue("appearance.clearFont", out bool pendingClearFont))
        {
            values[nameof(AppSettings.ClearFont)] = JsonSerializer.SerializeToElement(pendingClearFont, JsonOptions.Compact);
        }

        Profile profile = Validate(new Profile
        {
            FormatVersion = CurrentFormatVersion,
            Categories = categories,
            Values = values,
        });

        string profileName = ResolveExistingProfileName(name);
        Directory.CreateDirectory(DirectoryPath);
        JsonFile.SerializeAtomic(SettingsProfiles.GetPath(DirectoryPath, profileName), profile, JsonOptions.Indented);
    }

    public static Profile Read(string name) =>
        ReadFile(SettingsProfiles.GetPath(DirectoryPath, name));

    public static Profile ReadFile(string path)
    {
        string raw = JsonFile.ReadText(path, MaximumProfileBytes);
        using JsonDocument document = JsonDocument.Parse(raw, new JsonDocumentOptions { MaxDepth = 32 });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The selective profile must be a JSON object.");

        HashSet<string> rootProperties = new(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (!rootProperties.Add(property.Name)
                || property.Name is not ("FormatVersion" or "Categories" or "Values"))
                throw new InvalidDataException("The selective profile contains duplicate or unknown fields.");
        }

        if (document.RootElement.TryGetProperty("Values", out JsonElement values)
            && values.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> valueNames = new(StringComparer.Ordinal);
            foreach (JsonProperty property in values.EnumerateObject())
            {
                if (!valueNames.Add(property.Name))
                    throw new InvalidDataException("The selective profile contains duplicate setting names.");
            }
        }

        return Validate(JsonSerializer.Deserialize<Profile>(raw, JsonOptions.Tolerant)
            ?? throw new InvalidDataException("The selective profile is empty."));
    }

    public static string Import(string sourcePath)
    {
        Profile profile = ReadFile(sourcePath);
        string name = ResolveExistingProfileName(Path.GetFileNameWithoutExtension(sourcePath));
        string destination = SettingsProfiles.GetPath(DirectoryPath, name);
        Directory.CreateDirectory(DirectoryPath);
        JsonFile.SerializeAtomic(destination, profile, JsonOptions.Indented);
        return name;
    }

    public static void Export(string name, string destinationPath)
    {
        Profile profile = Read(name);
        JsonFile.SerializeAtomic(destinationPath, profile, JsonOptions.Indented, createBackup: false);
    }

    public static void Delete(string name) => SettingsProfiles.Delete(DirectoryPath, name);

    public static PreviewResult Preview(Profile profile)
    {
        App.Settings.FlushDeferred();
        App.Settings.RefreshFromDisk();

        AppSettings current = App.Settings.Prop;
        string settingsSnapshot = JsonSerializer.Serialize(current, JsonOptions.Compact);
        Profile validated = Validate(profile);
        List<SettingChange> changes = [];
        foreach (string propertyName in GetPropertyNames(validated.Categories))
        {
            if (!validated.Values.TryGetValue(propertyName, out JsonElement value))
                continue;

            PropertyInfo property = Properties[propertyName];
            object? next = DeserializeValue(value, property);
            object? previous = property.GetValue(current);
            if (!Equals(previous, next))
            {
                changes.Add(new SettingChange(
                    propertyName,
                    FormatValue(previous),
                    FormatValue(next)
                ));
            }
        }

        return new PreviewResult(changes, settingsSnapshot);
    }

    public static void Apply(Profile profile, string expectedSettingsSnapshot)
    {
        Profile validated = Validate(profile);
        App.Settings.FlushDeferred();
        App.Settings.RefreshFromDisk();

        AppSettings previous = App.Settings.Prop;
        string currentSnapshot = JsonSerializer.Serialize(previous, JsonOptions.Compact);
        if (!string.Equals(currentSnapshot, expectedSettingsSnapshot, StringComparison.Ordinal))
            throw new InvalidOperationException("Settings changed after the preview was created. Review the profile again before applying it.");
        AppSettings next = JsonSerializer.Deserialize<AppSettings>(
            JsonSerializer.Serialize(previous, JsonOptions.Compact),
            JsonOptions.Tolerant
        ) ?? throw new InvalidDataException("Could not copy current settings.");

        foreach (string propertyName in GetPropertyNames(validated.Categories))
        {
            if (!validated.Values.TryGetValue(propertyName, out JsonElement value))
                continue;

            Properties[propertyName].SetValue(next, DeserializeValue(value, Properties[propertyName]));
        }

        try
        {
            App.Settings.Prop = next;
            App.Settings.SaveChecked();
        }
        catch (Exception failure)
        {
            App.Settings.Prop = previous;
            try
            {
                App.Settings.SaveChecked(createBackup: false);
            }
            catch (Exception rollbackFailure)
            {
                throw new AggregateException("Applying the selective profile failed and settings rollback also failed.", failure, rollbackFailure);
            }

            throw;
        }

        Voidstrap.UI.ViewModels.Settings.AppearanceViewModel.ApplyProfileChanges(previous, next);
    }

    private static Profile Validate(Profile profile)
    {
        if (profile.FormatVersion != CurrentFormatVersion || profile.Categories is null || profile.Values is null)
            throw new InvalidDataException("Unsupported or invalid selective profile.");

        string[] categories = NormalizeCategories(profile.Categories);
        if (categories.Length == 0 || categories.Length != profile.Categories.Length)
            throw new InvalidDataException("The profile contains invalid or duplicate categories.");

        HashSet<string> allowed = new(GetPropertyNames(categories), StringComparer.Ordinal);
        if (profile.Values.Count != allowed.Count || profile.Values.Keys.Any(key => !allowed.Contains(key)))
            throw new InvalidDataException("The profile contains settings outside its selected categories.");

        foreach (KeyValuePair<string, JsonElement> pair in profile.Values)
        {
            if (pair.Value.ValueKind is JsonValueKind.Undefined)
                throw new InvalidDataException("The profile contains an invalid setting value.");

            object? value = DeserializeValue(pair.Value, Properties[pair.Key]);
            ValidateSettingValue(pair.Key, value);
        }

        return new Profile
        {
            FormatVersion = CurrentFormatVersion,
            Categories = categories,
            Values = new Dictionary<string, JsonElement>(profile.Values, StringComparer.Ordinal),
        };
    }

    private static object? DeserializeValue(JsonElement value, PropertyInfo property)
    {
        try
        {
            object? result = JsonSerializer.Deserialize(value.GetRawText(), property.PropertyType, JsonOptions.Tolerant);
            if (result is null && property.PropertyType.IsValueType && Nullable.GetUnderlyingType(property.PropertyType) is null)
                throw new InvalidDataException("A required setting cannot be null: " + property.Name);
            if (property.Name == "RobloxMemoryLimitMb" && result is int memoryLimit)
            {
                if (memoryLimit < RobloxMemoryLimit.MinimumMb
                    || memoryLimit > 1_048_576
                    || memoryLimit % RobloxMemoryLimit.StepMb != 0)
                    throw new InvalidDataException("Unsupported Roblox memory limit.");

                result = RobloxMemoryLimit.Clamp(memoryLimit);
            }

            // Empty legacy accent strings mean "use the default", not an enabled but invalid accent.
            if (property.Name is "CustomAccentColor" or "CustomAccentGradient"
                && result is string text
                && string.IsNullOrWhiteSpace(text))
            {
                result = null;
            }

            return result;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
        {
            throw new InvalidDataException("Invalid value for setting: " + property.Name, ex);
        }
    }

    private static void ValidateSettingValue(string propertyName, object? value)
    {
        if (value is null)
        {
            if (propertyName is "PriorityLimit" or "SelectedCpuPriority")
                throw new InvalidDataException("A required setting cannot be null: " + propertyName);
            return;
        }

        if (propertyName is "Theme2" or "WindowBackdrop" or "WindowCornerStyle")
        {
            Type enumType = Nullable.GetUnderlyingType(Properties[propertyName].PropertyType) ?? Properties[propertyName].PropertyType;
            if (!Enum.IsDefined(enumType, value))
                throw new InvalidDataException("Unsupported enum value for setting: " + propertyName);
        }

        if (value is string text)
        {
            int maximumLength = propertyName == "CustomAccentGradient" ? 4096 : 64;
            if (text.Length > maximumLength || text.Any(char.IsControl))
                throw new InvalidDataException("Invalid text value for setting: " + propertyName);

            if (propertyName == "CustomAccentColor"
                && !string.IsNullOrWhiteSpace(text)
                && !SystemAccent.IsValidCustomColor(text))
                throw new InvalidDataException("Invalid custom accent color.");

            if (propertyName == "CustomAccentGradient" && !SystemAccent.IsValidCustomGradient(text))
                throw new InvalidDataException("Invalid custom accent gradient.");

            if (propertyName == "PriorityLimit"
                && !new[] { "Normal", "Above Normal", "AboveNormal", "Below Normal", "BelowNormal", "High", "Realtime", "Low", "Idle" }
                    .Contains(text, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsupported Roblox process priority.");

            if (propertyName == "SelectedCpuPriority" && !IsValidCpuSelection(text))
                throw new InvalidDataException("Unsupported Roblox CPU affinity selection.");
        }

        if (propertyName == "MaxConcurrentDownloads"
            && value is int downloads
            && downloads != DownloadConfiguration.NormalizeConcurrent(downloads))
            throw new InvalidDataException("Unsupported concurrent download count.");

        if (propertyName == "MaxDownloadSegments"
            && value is int segments
            && segments != DownloadConfiguration.NormalizeSegments(segments))
            throw new InvalidDataException("Unsupported download segment count.");

        if (propertyName == "DownloadBufferKb"
            && value is int buffer
            && buffer != DownloadConfiguration.NormalizeBuffer(buffer))
            throw new InvalidDataException("Unsupported download buffer size.");

        if (propertyName == "RobloxMemoryLimitMb"
            && value is int memoryLimit
            && (memoryLimit < RobloxMemoryLimit.MinimumMb
                || memoryLimit > 1_048_576
                || memoryLimit % RobloxMemoryLimit.StepMb != 0))
            throw new InvalidDataException("Unsupported Roblox memory limit.");

        if (propertyName == "UiZoomPercent"
            && value is int zoom
            && !new[] { 50, 67, 75, 80, 90, 100, 110, 125, 150, 175, 200 }.Contains(zoom))
            throw new InvalidDataException("Unsupported UI zoom level.");

        if (propertyName == "UiCornerScale"
            && value is double cornerScale
            && (!double.IsFinite(cornerScale) || cornerScale < Voidstrap.UI.CornerStyle.MinScale || cornerScale > Voidstrap.UI.CornerStyle.MaxScale))
            throw new InvalidDataException("Unsupported UI corner scale.");

    }

    private static bool IsValidCpuSelection(string selection)
    {
        if (selection.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
            return true;

        string[] parts = selection.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2
            || !int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int count)
            || count < 1
            || count > 8192)
            return false;

        string expectedUnit = count == 1 ? "Core" : "Cores";
        return parts[1].Equals(expectedUnit, StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveExistingProfileName(string name)
    {
        string candidate = name.Trim();
        _ = SettingsProfiles.GetPath(DirectoryPath, candidate);
        return List().FirstOrDefault(existing => string.Equals(existing, candidate, StringComparison.OrdinalIgnoreCase))
            ?? candidate;
    }

    private static string[] NormalizeCategories(IEnumerable<string> categories)
    {
        string[] result = categories
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (result.Any(category => !CategoryProperties.ContainsKey(category)))
            throw new InvalidDataException("The profile contains an unknown settings category.");

        return result;
    }

    private static IEnumerable<string> GetPropertyNames(IEnumerable<string> categories) =>
        categories.SelectMany(category => CategoryProperties[category]).Distinct(StringComparer.Ordinal);

    private static string FormatValue(object? value) =>
        value?.ToString() ?? "(default)";
}

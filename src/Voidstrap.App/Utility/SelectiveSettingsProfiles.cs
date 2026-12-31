using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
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

    private static readonly IReadOnlyDictionary<string, string[]> CategoryProperties =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Performance"] =
            [
                "OptimizeRoblox",
                "ReduceMemoryOutOfFocus",
                "RobloxEfficiencyMode",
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
                "CustomAccentColor",
                "CustomAccentGradient",
                "WindowBackdrop",
                "CustomFontScale",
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

        Profile profile = new()
        {
            FormatVersion = CurrentFormatVersion,
            Categories = categories,
            Values = values,
        };

        Directory.CreateDirectory(DirectoryPath);
        JsonFile.SerializeAtomic(SettingsProfiles.GetPath(DirectoryPath, name), profile, JsonOptions.Indented);
    }

    public static Profile Read(string name) =>
        Validate(JsonFile.Deserialize<Profile>(
            SettingsProfiles.GetPath(DirectoryPath, name),
            JsonOptions.Tolerant,
            MaximumProfileBytes
        ));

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
        string name = Path.GetFileNameWithoutExtension(sourcePath);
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

    public static IReadOnlyList<SettingChange> Preview(Profile profile, AppSettings current)
    {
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

        return changes;
    }

    public static void Apply(Profile profile)
    {
        Profile validated = Validate(profile);
        App.Settings.FlushDeferred();
        App.Settings.RefreshFromDisk();

        AppSettings previous = App.Settings.Prop;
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
            return;

        if (propertyName is "Theme2" or "WindowBackdrop" or "WindowCornerStyle")
        {
            Type enumType = Nullable.GetUnderlyingType(Properties[propertyName].PropertyType) ?? Properties[propertyName].PropertyType;
            if (!Enum.IsDefined(enumType, value))
                throw new InvalidDataException("Unsupported enum value for setting: " + propertyName);
        }

        if (propertyName == "PriorityLimit"
            && value is string priority
            && !new[] { "Normal", "Above Normal", "AboveNormal", "Below Normal", "BelowNormal", "High", "Realtime", "Low", "Idle" }
                .Contains(priority, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Unsupported Roblox priority value.");
        }

        if (propertyName == "SelectedCpuPriority"
            && value is string cpuLimit
            && !cpuLimit.Equals("Automatic", StringComparison.OrdinalIgnoreCase)
            && (!Regex.IsMatch(cpuLimit, @"^[1-9][0-9]{0,2} Cores?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                || !int.TryParse(cpuLimit.Split(' ')[0], out int count)
                || count > 256))
        {
            throw new InvalidDataException("Unsupported Roblox CPU affinity value.");
        }

        if (propertyName == "MaxConcurrentDownloads"
            && value is int downloads
            && !new[] { 1, 2, 3, 4, 6, 8, 12, 16, 20, 24, 32 }.Contains(downloads))
            throw new InvalidDataException("Unsupported concurrent download count.");

        if (propertyName == "MaxDownloadSegments"
            && value is int segments
            && !new[] { 1, 2, 4, 6, 8, 12, 16 }.Contains(segments))
            throw new InvalidDataException("Unsupported download segment count.");

        if (propertyName == "DownloadBufferKb"
            && value is int buffer
            && !new[] { 64, 128, 256, 512, 1024, 2048, 4096, 8192 }.Contains(buffer))
            throw new InvalidDataException("Unsupported download buffer size.");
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

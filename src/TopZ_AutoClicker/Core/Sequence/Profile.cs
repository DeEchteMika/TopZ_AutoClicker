using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TopZ_AutoClicker.Core.Sequence;

/// <summary>A saved sequence: its steps and how often to repeat them.</summary>
public sealed class Profile
{
    public const int CurrentFormatVersion = 1;

    /// <summary>Marks the file as a TopZ AutoClicker profile.</summary>
    public string Format { get; set; } = "TopZ AutoClicker profile";

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    public RepeatMode Repeat { get; set; } = RepeatMode.Count;
    public int RepeatCount { get; set; } = 1;

    public List<Step> Steps { get; set; } = new();
}

/// <summary>
/// Profiles are JSON files. By default they live in %AppData%\TopZ AutoClicker\Profiles,
/// but any .json file can be opened or saved anywhere.
/// </summary>
public static class ProfileStore
{
    public const string Extension = ".json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string FolderPath { get; } = Path.Combine(SettingsStore.FolderPath, "Profiles");

    /// <summary>Profile names (file names without .json) in the profiles folder, sorted.</summary>
    public static List<string> ListNames()
    {
        if (!Directory.Exists(FolderPath)) return new List<string>();
        return Directory.EnumerateFiles(FolderPath, "*" + Extension)
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static string PathFor(string name) => Path.Combine(FolderPath, name + Extension);

    /// <summary>Loads a profile. Throws <see cref="ProfileException"/> with a readable message when it can't.</summary>
    public static Profile Load(string path)
    {
        var name = Path.GetFileName(path);
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new ProfileException($"Couldn't open \"{name}\": {ex.Message}", ex);
        }

        // Check the format version first, so a file from a newer app version gets a clear message
        // even when it contains step types this version doesn't know.
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("formatVersion", out var v) &&
                v.TryGetInt32(out var version) && version > Profile.CurrentFormatVersion)
            {
                throw new ProfileException($"\"{name}\" was made by a newer version of TopZ AutoClicker. Update the app to open it.");
            }
        }
        catch (JsonException ex)
        {
            throw new ProfileException($"\"{name}\" is not a valid TopZ AutoClicker profile ({ex.Message}).", ex);
        }

        Profile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<Profile>(json, Options);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            // NotSupportedException: a step without a known "type" (it must be the first field of a step).
            throw new ProfileException($"\"{name}\" is not a valid TopZ AutoClicker profile ({ex.Message}).", ex);
        }

        if (profile is null) throw new ProfileException($"\"{name}\" is empty.");

        profile.Steps = (profile.Steps ?? new List<Step>()).Where(s => s is not null).ToList();
        if (!Enum.IsDefined(profile.Repeat)) profile.Repeat = RepeatMode.Count;
        profile.RepeatCount = Math.Clamp(profile.RepeatCount, 1, 999_999_999);
        return profile;
    }

    public static void Save(Profile profile, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(profile, Options));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProfileException($"Couldn't save \"{Path.GetFileName(path)}\": {ex.Message}", ex);
        }
    }

    /// <summary>A deep copy, so a run uses a snapshot that edits in the window can't change.</summary>
    public static List<Step> CloneSteps(IEnumerable<Step> steps) =>
        JsonSerializer.Deserialize<List<Step>>(JsonSerializer.Serialize(steps.ToList(), Options), Options)!;

    /// <summary>True when the name can be used as a file name.</summary>
    public static bool IsValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.Trim() == name;
}

public sealed class ProfileException(string message, Exception? inner = null) : Exception(message, inner);

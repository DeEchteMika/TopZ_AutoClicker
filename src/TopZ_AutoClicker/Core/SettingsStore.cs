using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TopZ_AutoClicker.Core;

/// <summary>
/// Keeps the last used settings in %AppData%\TopZ AutoClicker\settings.json.
/// </summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FolderPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TopZ AutoClicker");

    public static string FilePath { get; } = Path.Combine(FolderPath, "settings.json");

    /// <summary>Loads saved settings, or defaults when there are none or the file is damaged.</summary>
    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
                if (loaded is not null) return Sanitize(loaded);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            // A damaged or unreadable file should never stop the app from starting.
        }

        return new AppSettings();
    }

    /// <summary>Repairs values a hand-edited or damaged file could contain, so they can't crash the app.</summary>
    private static AppSettings Sanitize(AppSettings s)
    {
        var d = new AppSettings();

        s.Key ??= d.Key;
        s.StartStopHotkey ??= d.StartStopHotkey;
        s.EmergencyHotkey ??= d.EmergencyHotkey;

        if (!Enum.IsDefined(s.Action)) s.Action = d.Action;
        if (!Enum.IsDefined(s.Button)) s.Button = d.Button;
        if (!Enum.IsDefined(s.ClickType)) s.ClickType = d.ClickType;
        if (!Enum.IsDefined(s.KeyMode)) s.KeyMode = d.KeyMode;
        if (!Enum.IsDefined(s.Repeat)) s.Repeat = d.Repeat;
        if (!Enum.IsDefined(s.Position)) s.Position = d.Position;
        if (!Enum.IsDefined(s.Mode)) s.Mode = d.Mode;
        if (s.WindowWidth is not { } w || !double.IsFinite(w) || w <= 0 ||
            s.WindowHeight is not { } h || !double.IsFinite(h) || h <= 0)
        {
            s.WindowWidth = null;
            s.WindowHeight = null;
        }

        // Same limits as the input fields in the window.
        s.IntervalHours = Math.Clamp(s.IntervalHours, 0, 9999);
        s.IntervalMinutes = Math.Clamp(s.IntervalMinutes, 0, 9999);
        s.IntervalSeconds = Math.Clamp(s.IntervalSeconds, 0, 99999);
        s.IntervalMilliseconds = Math.Clamp(s.IntervalMilliseconds, 0, 999999);
        s.RepeatCount = Math.Clamp(s.RepeatCount, 0, 999_999_999);
        s.MaxRunHours = Math.Clamp(s.MaxRunHours, 0, 999);
        s.MaxRunMinutes = Math.Clamp(s.MaxRunMinutes, 0, 9999);
        s.MaxRunSeconds = Math.Clamp(s.MaxRunSeconds, 0, 99999);
        s.ProgramStopCount = Math.Clamp(s.ProgramStopCount, 0, 99);
        s.ProgramStopSeconds = Math.Clamp(s.ProgramStopSeconds, 0, 3600);
        return s;
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            var tempPath = FilePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, Options));
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Saving is a convenience; failing to save must not interrupt the user.
        }
    }
}

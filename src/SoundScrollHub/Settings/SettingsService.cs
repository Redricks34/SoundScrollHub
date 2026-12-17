using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundScrollHub.Settings;

public enum MenuPositionMode
{
    FollowCursor,
    Pinned
}

public enum OpenTriggerMode
{
    SinglePress,
    DoublePress,
    Hold
}

public sealed class AppSettings
{
    public static string[] CreateDefaultMainMenuSlots() =>
        new[] { "mixer", "", "", "", "exit", "", "", "settings" };

    public static List<string> CreateDefaultSettingsSlots() =>
        new() { "position", "autostart", "step", "themes", "animations", "trigger", "update", "layout", "", "", "", "" };

    public MenuPositionMode PositionMode { get; set; } = MenuPositionMode.FollowCursor;
    public double PinnedCenterX { get; set; }
    public double PinnedCenterY { get; set; }
    public bool AutostartEnabled { get; set; }
    public bool AutostartAsAdmin { get; set; }
    public int VolumeStepPercent { get; set; } = 1;
    public string ActiveTheme { get; set; } = "Default";
    public bool OpenCloseAnimationEnabled { get; set; } = true;
    public bool PetalHoverPopAnimationEnabled { get; set; } = true;
    public OpenTriggerMode OpenTriggerMode { get; set; } = OpenTriggerMode.SinglePress;
    public bool AutoUpdateEnabled { get; set; } = true;
    public string[] MainMenuSlots { get; set; } = CreateDefaultMainMenuSlots();
    public List<string> SettingsSlots { get; set; } = CreateDefaultSettingsSlots();
}

/// <summary>
/// Persists SoundScrollHub user settings to %AppData%\SoundScrollHub\settings.json.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsFilePath;

    public AppSettings Current { get; private set; }

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var folder = Path.Combine(appData, "SoundScrollHub");
        _settingsFilePath = Path.Combine(folder, "settings.json");
        Current = Load();
    }

    public void Save()
    {
        Normalize(Current);
        try
        {
            var dir = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(Current, JsonOptions);
            File.WriteAllText(_settingsFilePath, json);
        }
        catch
        {
            // Ignore disk write errors gracefully so UI never crashes.
        }
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                var json = File.ReadAllText(_settingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    Normalize(loaded);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to default settings if file is corrupted.
        }

        var defaults = new AppSettings();
        Normalize(defaults);
        return defaults;
    }

    private static void Normalize(AppSettings settings)
    {
        settings.VolumeStepPercent = Math.Clamp(settings.VolumeStepPercent, 1, 100);

        // Normalize 8-slot MainMenuSlots
        if (settings.MainMenuSlots == null || settings.MainMenuSlots.Length != 8)
        {
            var normalized = AppSettings.CreateDefaultMainMenuSlots();
            if (settings.MainMenuSlots != null)
            {
                for (var i = 0; i < Math.Min(8, settings.MainMenuSlots.Length); i++)
                {
                    normalized[i] = settings.MainMenuSlots[i] ?? string.Empty;
                }
            }
            settings.MainMenuSlots = normalized;
        }
        else
        {
            for (var i = 0; i < 8; i++)
            {
                settings.MainMenuSlots[i] ??= string.Empty;
            }
        }

        // Normalize SettingsSlots (ensure all built-in settings exist and length is a multiple of 6)
        var requiredSettings = new[] { "position", "autostart", "step", "themes", "animations", "trigger", "update", "layout" };
        settings.SettingsSlots ??= AppSettings.CreateDefaultSettingsSlots();
        for (var i = 0; i < settings.SettingsSlots.Count; i++)
        {
            settings.SettingsSlots[i] ??= string.Empty;
        }

        foreach (var req in requiredSettings)
        {
            if (!settings.SettingsSlots.Any(s => string.Equals(s, req, StringComparison.OrdinalIgnoreCase)))
            {
                var emptyIdx = settings.SettingsSlots.FindIndex(string.IsNullOrEmpty);
                if (emptyIdx >= 0)
                {
                    settings.SettingsSlots[emptyIdx] = req;
                }
                else
                {
                    settings.SettingsSlots.Add(req);
                }
            }
        }

        // Pad to full pages of 6 slots (minimum 12 slots for 8 settings across 2 pages)
        var minSlots = Math.Max(12, ((settings.SettingsSlots.Count + 5) / 6) * 6);
        while (settings.SettingsSlots.Count < minSlots)
        {
            settings.SettingsSlots.Add(string.Empty);
        }
    }
}

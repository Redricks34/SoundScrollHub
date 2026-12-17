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
                    loaded.VolumeStepPercent = Math.Clamp(loaded.VolumeStepPercent, 1, 100);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to default settings if file is corrupted.
        }

        return new AppSettings();
    }
}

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

public enum InputControlMode
{
    Encoder,
    Keyboard
}

[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4
}

public sealed class KeyboardControlBindings
{
    public KeyModifiers OpenModifiers { get; set; } = KeyModifiers.Alt;
    public int OpenKeyVk { get; set; } = 0xC0;      // ~ / Ё (VK_OEM_3)
    public int RotateLeftVk { get; set; } = 0x25;   // ← (VK_LEFT)
    public int RotateRightVk { get; set; } = 0x27;  // → (VK_RIGHT)
    public int ConfirmVk { get; set; } = 0x0D;      // Enter (VK_RETURN)

    public KeyboardControlBindings Clone() => new()
    {
        OpenModifiers = OpenModifiers,
        OpenKeyVk = OpenKeyVk,
        RotateLeftVk = RotateLeftVk,
        RotateRightVk = RotateRightVk,
        ConfirmVk = ConfirmVk
    };
}

public sealed class LauncherAppEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string? IconPath { get; set; }
    public bool RunAsAdmin { get; set; }
}

public sealed class QuickFolderEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
}

public sealed class QuickLinkEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string? IconPath { get; set; }
}

public sealed class AppSettings
{
    public static string[] CreateDefaultMainMenuSlots() =>
        new[] { "mixer", "apps", "folder", "links", "exit", "", "media", "settings" };

    public static List<string> CreateDefaultSettingsSlots() =>
        new() { "position", "autostart", "step", "themes", "animations", "trigger", "update", "layout", "apps_config", "folder_config", "input", "links_config" };

    public bool HasCompletedInputSetup { get; set; }
    public InputControlMode InputControlMode { get; set; } = InputControlMode.Encoder;
    public bool MouseControlEnabled { get; set; } = true;
    public KeyboardControlBindings KeyboardBindings { get; set; } = new();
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
    public List<LauncherAppEntry> LauncherApps { get; set; } = new();
    public List<string> LauncherAppSlots { get; set; } = new();
    public List<QuickFolderEntry> QuickFolders { get; set; } = new();
    public List<string> QuickFolderSlots { get; set; } = new();
    public string? QuickFolderPath { get; set; }
    public List<QuickLinkEntry> QuickLinks { get; set; } = new();
    public List<string> QuickLinkSlots { get; set; } = new();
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

        // Ensure "apps", "folder", "links", and "media" exist on MainMenuSlots if upgrading from an older config with empty slots
        var preferredMainSlots = new (string Id, int PreferredIndex)[]
        {
            ("apps", 1),
            ("folder", 2),
            ("links", 3),
            ("media", 6)
        };
        foreach (var (mainReq, preferredIdx) in preferredMainSlots)
        {
            if (!settings.MainMenuSlots.Any(s => string.Equals(s, mainReq, StringComparison.OrdinalIgnoreCase)))
            {
                if (preferredIdx >= 0 && preferredIdx < 8 && string.IsNullOrEmpty(settings.MainMenuSlots[preferredIdx]))
                {
                    settings.MainMenuSlots[preferredIdx] = mainReq;
                }
                else
                {
                    var emptySlot = Array.FindIndex(settings.MainMenuSlots, string.IsNullOrEmpty);
                    if (emptySlot >= 0)
                    {
                        settings.MainMenuSlots[emptySlot] = mainReq;
                    }
                }
            }
        }

        // Migrate legacy single QuickFolderPath into QuickFolders list if present
        settings.QuickFolders ??= new List<QuickFolderEntry>();
        if (!string.IsNullOrWhiteSpace(settings.QuickFolderPath))
        {
            var legacyPath = settings.QuickFolderPath.Trim();
            if (!settings.QuickFolders.Any(f => string.Equals(f.FolderPath, legacyPath, StringComparison.OrdinalIgnoreCase)))
            {
                settings.QuickFolders.Add(new QuickFolderEntry
                {
                    Name = ExtractFolderName(legacyPath),
                    FolderPath = legacyPath
                });
            }
            settings.QuickFolderPath = null;
        }

        settings.KeyboardBindings ??= new KeyboardControlBindings();
        if (settings.KeyboardBindings.OpenKeyVk <= 0) settings.KeyboardBindings.OpenKeyVk = 0xC0;
        if (settings.KeyboardBindings.RotateLeftVk <= 0) settings.KeyboardBindings.RotateLeftVk = 0x25;
        if (settings.KeyboardBindings.RotateRightVk <= 0) settings.KeyboardBindings.RotateRightVk = 0x27;
        if (settings.KeyboardBindings.ConfirmVk <= 0) settings.KeyboardBindings.ConfirmVk = 0x0D;

        // Normalize SettingsSlots (ensure all built-in settings exist and length is a multiple of 6)
        var requiredSettings = new[]
        {
            "position", "autostart", "step", "themes", "animations", "trigger", "update", "layout", "apps_config", "folder_config", "input", "links_config"
        };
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

        // Pad to full pages of 6 slots (minimum 12 slots for 9 settings across 2 pages)
        var minSlots = Math.Max(12, ((settings.SettingsSlots.Count + 5) / 6) * 6);
        while (settings.SettingsSlots.Count < minSlots)
        {
            settings.SettingsSlots.Add(string.Empty);
        }

        // Normalize LauncherApps and LauncherAppSlots
        settings.LauncherApps ??= new List<LauncherAppEntry>();
        settings.LauncherApps.RemoveAll(a => a == null || string.IsNullOrWhiteSpace(a.TargetPath));
        foreach (var app in settings.LauncherApps)
        {
            if (string.IsNullOrWhiteSpace(app.Id))
            {
                app.Id = Guid.NewGuid().ToString("N");
            }
            if (string.IsNullOrWhiteSpace(app.Name))
            {
                app.Name = Path.GetFileNameWithoutExtension(app.TargetPath);
            }
        }

        settings.LauncherAppSlots ??= new List<string>();
        var validIds = new HashSet<string>(settings.LauncherApps.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < settings.LauncherAppSlots.Count; i++)
        {
            var id = settings.LauncherAppSlots[i];
            if (string.IsNullOrWhiteSpace(id) || !validIds.Contains(id))
            {
                settings.LauncherAppSlots[i] = string.Empty;
            }
        }

        // Ensure every configured app has a slot
        foreach (var app in settings.LauncherApps)
        {
            if (!settings.LauncherAppSlots.Any(s => string.Equals(s, app.Id, StringComparison.OrdinalIgnoreCase)))
            {
                var emptyIdx = settings.LauncherAppSlots.FindIndex(string.IsNullOrEmpty);
                if (emptyIdx >= 0)
                {
                    settings.LauncherAppSlots[emptyIdx] = app.Id;
                }
                else
                {
                    settings.LauncherAppSlots.Add(app.Id);
                }
            }
        }

        // Keep slot count aligned cleanly: 7 slots if <=7 apps, or multiples of 6 if >7 apps
        if (settings.LauncherApps.Count == 0)
        {
            settings.LauncherAppSlots.Clear();
        }
        else if (settings.LauncherApps.Count <= 7 && settings.LauncherAppSlots.Count <= 7)
        {
            while (settings.LauncherAppSlots.Count < 7)
            {
                settings.LauncherAppSlots.Add(string.Empty);
            }
        }
        else
        {
            var minAppSlots = Math.Max(12, ((Math.Max(settings.LauncherAppSlots.Count, settings.LauncherApps.Count) + 5) / 6) * 6);
            while (settings.LauncherAppSlots.Count < minAppSlots)
            {
                settings.LauncherAppSlots.Add(string.Empty);
            }
        }

        // Normalize QuickFolders and QuickFolderSlots
        settings.QuickFolders.RemoveAll(f => f == null || string.IsNullOrWhiteSpace(f.FolderPath));
        foreach (var folder in settings.QuickFolders)
        {
            folder.FolderPath = folder.FolderPath.Trim();
            if (string.IsNullOrWhiteSpace(folder.Id))
            {
                folder.Id = Guid.NewGuid().ToString("N");
            }
            if (string.IsNullOrWhiteSpace(folder.Name))
            {
                folder.Name = ExtractFolderName(folder.FolderPath);
            }
        }

        settings.QuickFolderSlots ??= new List<string>();
        var validFolderIds = new HashSet<string>(settings.QuickFolders.Select(f => f.Id), StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < settings.QuickFolderSlots.Count; i++)
        {
            var id = settings.QuickFolderSlots[i];
            if (string.IsNullOrWhiteSpace(id) || !validFolderIds.Contains(id))
            {
                settings.QuickFolderSlots[i] = string.Empty;
            }
        }

        foreach (var folder in settings.QuickFolders)
        {
            if (!settings.QuickFolderSlots.Any(s => string.Equals(s, folder.Id, StringComparison.OrdinalIgnoreCase)))
            {
                var emptyIdx = settings.QuickFolderSlots.FindIndex(string.IsNullOrEmpty);
                if (emptyIdx >= 0)
                {
                    settings.QuickFolderSlots[emptyIdx] = folder.Id;
                }
                else
                {
                    settings.QuickFolderSlots.Add(folder.Id);
                }
            }
        }

        if (settings.QuickFolders.Count == 0)
        {
            settings.QuickFolderSlots.Clear();
        }
        else if (settings.QuickFolders.Count <= 7 && settings.QuickFolderSlots.Count <= 7)
        {
            while (settings.QuickFolderSlots.Count < 7)
            {
                settings.QuickFolderSlots.Add(string.Empty);
            }
        }
        else
        {
            var minFolderSlots = Math.Max(12, ((Math.Max(settings.QuickFolderSlots.Count, settings.QuickFolders.Count) + 5) / 6) * 6);
            while (settings.QuickFolderSlots.Count < minFolderSlots)
            {
                settings.QuickFolderSlots.Add(string.Empty);
            }
        }

        // Normalize QuickLinks and QuickLinkSlots
        settings.QuickLinks ??= new List<QuickLinkEntry>();
        settings.QuickLinks.RemoveAll(l => l == null || string.IsNullOrWhiteSpace(l.Url));
        foreach (var link in settings.QuickLinks)
        {
            link.Url = link.Url.Trim();
            if (string.IsNullOrWhiteSpace(link.Id))
            {
                link.Id = Guid.NewGuid().ToString("N");
            }
            if (string.IsNullOrWhiteSpace(link.Name))
            {
                link.Name = Launch.WebLinkService.GetSuggestedNameFromUrl(link.Url);
            }
        }

        settings.QuickLinkSlots ??= new List<string>();
        var validLinkIds = new HashSet<string>(settings.QuickLinks.Select(l => l.Id), StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < settings.QuickLinkSlots.Count; i++)
        {
            var id = settings.QuickLinkSlots[i];
            if (string.IsNullOrWhiteSpace(id) || !validLinkIds.Contains(id))
            {
                settings.QuickLinkSlots[i] = string.Empty;
            }
        }

        foreach (var link in settings.QuickLinks)
        {
            if (!settings.QuickLinkSlots.Any(s => string.Equals(s, link.Id, StringComparison.OrdinalIgnoreCase)))
            {
                var emptyIdx = settings.QuickLinkSlots.FindIndex(string.IsNullOrEmpty);
                if (emptyIdx >= 0)
                {
                    settings.QuickLinkSlots[emptyIdx] = link.Id;
                }
                else
                {
                    settings.QuickLinkSlots.Add(link.Id);
                }
            }
        }

        if (settings.QuickLinks.Count == 0)
        {
            settings.QuickLinkSlots.Clear();
        }
        else if (settings.QuickLinks.Count <= 7 && settings.QuickLinkSlots.Count <= 7)
        {
            while (settings.QuickLinkSlots.Count < 7)
            {
                settings.QuickLinkSlots.Add(string.Empty);
            }
        }
        else
        {
            var minLinkSlots = Math.Max(12, ((Math.Max(settings.QuickLinkSlots.Count, settings.QuickLinks.Count) + 5) / 6) * 6);
            while (settings.QuickLinkSlots.Count < minLinkSlots)
            {
                settings.QuickLinkSlots.Add(string.Empty);
            }
        }
    }

    public static string ExtractFolderName(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }
}

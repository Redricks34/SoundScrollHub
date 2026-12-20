using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SoundScrollHub.UI;

/// <summary>
/// Serializable theme definition inside a resource pack: themes/<PackName>/theme.json.
/// Any omitted property falls back to the built-in Default theme.
/// </summary>
public sealed class ThemeConfig
{
    // Colors (ARGB or RGB hex, e.g. "#F219191B" or "#E59500")
    public string SurfaceColor { get; set; } = "#F219191B";
    public string CenterSurfaceColor { get; set; } = "#FA101012";
    public string DimSurfaceColor { get; set; } = "#AD141416";
    public string BorderColor { get; set; } = "#24EDEDED";
    public string DimBorderColor { get; set; } = "#10EDEDED";
    public string TextColor { get; set; } = "#FFEDEDED";
    public string MutedTextColor { get; set; } = "#FF8E8E95";

    public string ActiveSurfaceColor { get; set; } = "#FFE59500";
    public string ActiveBorderColor { get; set; } = "#38FFFFFF";
    public string ActiveTextColor { get; set; } = "#FF101012";

    public string ConfirmColor { get; set; } = "#FF4CC38A";
    public string DangerColor { get; set; } = "#FFE5484D";
    public string DialTrackColor { get; set; } = "#FF26262A";

    // Typography
    public string FontFamily { get; set; } = "Segoe UI Variable Text, Segoe UI";
    public double CenterTitleFontSize { get; set; } = 11.0;
    public double CenterSubtitleFontSize { get; set; } = 10.0;
    public double DialValueFontSize { get; set; } = 26.0;

    // Geometry (8-petal standard)
    public double CenterCircleRadius { get; set; } = 40.0;
    public double PetalInnerRadius { get; set; } = 45.0;
    public double PetalOuterRadius { get; set; } = 122.0;
    public double PetalGapDegrees { get; set; } = 3.2;
    public double PetalCornerRadius { get; set; } = 4.5;
    public double SelectedPopOutDistance { get; set; } = 6.0;
    public double PetalTuckDistance { get; set; } = 38.0;
    public double BorderThickness { get; set; } = 1.0;
    public double ActiveBorderThickness { get; set; } = 1.0;

    // Motion timings (ms)
    public double SlideDurationMs { get; set; } = 135.0;
    public double OpenStaggerMs { get; set; } = 16.0;
    public double CloseStaggerMs { get; set; } = 14.0;
}

public sealed record ThemePackInfo(string Name, bool IsBuiltIn, ImageSource? PackIcon);

/// <summary>
/// Minecraft resource-pack style theme manager.
/// Discovers theme packs as subfolders inside the local "themes/" directory.
/// Each pack can override theme.json, icons/*.png, petals/*.png, and pack.png.
/// </summary>
public sealed class ThemeManager
{
    public const string DefaultThemeName = "Default";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp" };

    public string ThemesRootDirectory { get; }
    public string ActiveThemeName { get; private set; } = DefaultThemeName;
    public string? ActivePackDirectory { get; private set; }
    public string? IconsDirectory => ActivePackDirectory != null ? Path.Combine(ActivePackDirectory, "icons") : null;
    public string? PetalsDirectory => ActivePackDirectory != null ? Path.Combine(ActivePackDirectory, "petals") : null;

    public ThemeConfig Config { get; private set; } = new();

    public SolidColorBrush SurfaceBrush { get; private set; } = null!;
    public SolidColorBrush CenterSurfaceBrush { get; private set; } = null!;
    public SolidColorBrush DimSurfaceBrush { get; private set; } = null!;
    public SolidColorBrush BorderBrush { get; private set; } = null!;
    public SolidColorBrush DimBorderBrush { get; private set; } = null!;
    public SolidColorBrush TextBrush { get; private set; } = null!;
    public SolidColorBrush MutedTextBrush { get; private set; } = null!;
    public SolidColorBrush ActiveSurfaceBrush { get; private set; } = null!;
    public SolidColorBrush ActiveBorderBrush { get; private set; } = null!;
    public SolidColorBrush ActiveTextBrush { get; private set; } = null!;
    public SolidColorBrush ConfirmBrush { get; private set; } = null!;
    public SolidColorBrush DangerBrush { get; private set; } = null!;
    public SolidColorBrush DialTrackBrush { get; private set; } = null!;

    public System.Windows.Media.FontFamily UiFont { get; private set; } = null!;
    public System.Windows.Media.FontFamily SymbolFont { get; } = new("Segoe UI Symbol");

    // Optional user-drawn custom petal and center images (loaded from themes/<Pack>/petals/)
    public ImageSource? CustomPetalImage { get; private set; }
    public ImageSource? CustomPetalActiveImage { get; private set; }
    public ImageSource? CustomCenterImage { get; private set; }
    private readonly ImageSource?[] _perSlotPetalImages = new ImageSource?[8];
    private readonly ImageSource?[] _perSlotPetalActiveImages = new ImageSource?[8];

    public event Action? ThemeReloaded;

    public ThemeManager(string? initialThemeName = null)
    {
        ThemesRootDirectory = ResolveThemesRootDirectory();
        EnsureThemesRootExists();
        ApplyTheme(string.IsNullOrWhiteSpace(initialThemeName) ? DefaultThemeName : initialThemeName);
    }

    public List<ThemePackInfo> GetAvailableThemePacks()
    {
        EnsureThemesRootExists();
        var packs = new List<ThemePackInfo>
        {
            new(DefaultThemeName, IsBuiltIn: true, PackIcon: null)
        };

        try
        {
            foreach (var dir in Directory.GetDirectories(ThemesRootDirectory))
            {
                var name = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(name) ||
                    name.StartsWith(".", StringComparison.Ordinal) ||
                    string.Equals(name, DefaultThemeName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var packIconPath = FindAssetFile(dir, "pack") ?? FindAssetFile(dir, "icon");
                var packIcon = packIconPath != null ? LoadImageUnblocked(packIconPath) : null;
                packs.Add(new ThemePackInfo(name, IsBuiltIn: false, PackIcon: packIcon));
            }
        }
        catch
        {
            // Ignore directory enumeration errors gracefully.
        }

        return packs
            .OrderBy(p => p.IsBuiltIn ? 0 : 1)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void ApplyTheme(string themeName)
    {
        EnsureThemesRootExists();

        if (string.IsNullOrWhiteSpace(themeName) ||
            string.Equals(themeName, DefaultThemeName, StringComparison.OrdinalIgnoreCase))
        {
            ActiveThemeName = DefaultThemeName;
            ActivePackDirectory = null;
        }
        else
        {
            var candidateDir = Path.Combine(ThemesRootDirectory, themeName);
            if (Directory.Exists(candidateDir))
            {
                ActiveThemeName = Path.GetFileName(candidateDir);
                ActivePackDirectory = candidateDir;
            }
            else
            {
                ActiveThemeName = DefaultThemeName;
                ActivePackDirectory = null;
            }
        }

        Reload();
    }

    public void Reload()
    {
        EnsureThemesRootExists();

        if (ActivePackDirectory != null && !Directory.Exists(ActivePackDirectory))
        {
            ActiveThemeName = DefaultThemeName;
            ActivePackDirectory = null;
        }

        Config = LoadConfigFromActivePack();
        ClampConfig(Config);

        SurfaceBrush = ParseBrush(Config.SurfaceColor, "#F219191B");
        CenterSurfaceBrush = ParseBrush(Config.CenterSurfaceColor, "#FA101012");
        DimSurfaceBrush = ParseBrush(Config.DimSurfaceColor, "#AD141416");
        BorderBrush = ParseBrush(Config.BorderColor, "#24EDEDED");
        DimBorderBrush = ParseBrush(Config.DimBorderColor, "#10EDEDED");
        TextBrush = ParseBrush(Config.TextColor, "#FFEDEDED");
        MutedTextBrush = ParseBrush(Config.MutedTextColor, "#FF8E8E95");
        ActiveSurfaceBrush = ParseBrush(Config.ActiveSurfaceColor, "#FFE59500");
        ActiveBorderBrush = ParseBrush(Config.ActiveBorderColor, "#38FFFFFF");
        ActiveTextBrush = ParseBrush(Config.ActiveTextColor, "#FF101012");
        ConfirmBrush = ParseBrush(Config.ConfirmColor, "#FF4CC38A");
        DangerBrush = ParseBrush(Config.DangerColor, "#FFE5484D");
        DialTrackBrush = ParseBrush(Config.DialTrackColor, "#FF26262A");

        UiFont = new System.Windows.Media.FontFamily(
            string.IsNullOrWhiteSpace(Config.FontFamily)
                ? "Segoe UI Variable Text, Segoe UI"
                : Config.FontFamily);

        LoadCustomPetalAssets();
        ThemeReloaded?.Invoke();
    }

    /// <summary>
    /// Creates a starter template resource pack inside themes/ with default theme.json, icons/, and petals/.
    /// </summary>
    public string CreateTemplatePack(string packName = "MyTheme")
    {
        EnsureThemesRootExists();
        var targetDir = Path.Combine(ThemesRootDirectory, packName);
        var suffix = 2;
        while (Directory.Exists(targetDir))
        {
            targetDir = Path.Combine(ThemesRootDirectory, $"{packName}{suffix}");
            suffix++;
        }

        Directory.CreateDirectory(targetDir);
        Directory.CreateDirectory(Path.Combine(targetDir, "icons"));
        Directory.CreateDirectory(Path.Combine(targetDir, "petals"));

        var defaultConfig = new ThemeConfig();
        var themeJsonPath = Path.Combine(targetDir, "theme.json");
        var defaultJson = JsonSerializer.Serialize(defaultConfig, JsonOptions);
        File.WriteAllText(themeJsonPath, defaultJson);

        try
        {
            ThemeTemplateExporter.ExportTemplateAssets(targetDir, defaultConfig);
        }
        catch
        {
            // Keep theme.json and folders intact even if rendering fails in a headless environment.
        }

        return targetDir;
    }

    /// <summary>
    /// Returns a custom drawn image for petal index (0..7) if present in the active pack's petals/ folder.
    /// </summary>
    public ImageSource? GetCustomPetalImage(int index, bool isSelected, out bool shouldRotateToSlot)
    {
        if (index >= 0 && index < 8)
        {
            if (isSelected && _perSlotPetalActiveImages[index] != null)
            {
                shouldRotateToSlot = false;
                return _perSlotPetalActiveImages[index];
            }

            if (_perSlotPetalImages[index] != null)
            {
                shouldRotateToSlot = false;
                return _perSlotPetalImages[index];
            }
        }

        if (isSelected && CustomPetalActiveImage != null)
        {
            shouldRotateToSlot = true;
            return CustomPetalActiveImage;
        }

        if (CustomPetalImage != null)
        {
            shouldRotateToSlot = true;
            return CustomPetalImage;
        }

        shouldRotateToSlot = false;
        return null;
    }

    public static ImageSource? LoadImageUnblocked(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(filePath);
            using var ms = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public string? FindAssetFile(string? directory, string baseName)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return null;
        }

        foreach (var ext in ImageExtensions)
        {
            var path = Path.Combine(directory, baseName + ext);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static string ResolveThemesRootDirectory()
    {
        // Walk up from executable directory to locate repo-root "themes/" during development.
        try
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            for (var depth = 0; depth < 6 && current != null; depth++)
            {
                var candidate = Path.Combine(current.FullName, "themes");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }

                if (File.Exists(Path.Combine(current.FullName, "SoundScrollHub.sln")))
                {
                    return candidate;
                }

                current = current.Parent;
            }
        }
        catch
        {
            // Fall back to portable directory next to executable.
        }

        return Path.Combine(AppContext.BaseDirectory, "themes");
    }

    private void EnsureThemesRootExists()
    {
        try
        {
            Directory.CreateDirectory(ThemesRootDirectory);
        }
        catch
        {
            // Ignore filesystem errors gracefully.
        }
    }

    private void LoadCustomPetalAssets()
    {
        CustomPetalImage = LoadOptionalAsset(PetalsDirectory, "petal");
        CustomPetalActiveImage = LoadOptionalAsset(PetalsDirectory, "petal_active");
        CustomCenterImage = LoadOptionalAsset(PetalsDirectory, "center");

        for (var i = 0; i < 8; i++)
        {
            var slotNumber = i + 1;
            _perSlotPetalImages[i] = LoadOptionalAsset(PetalsDirectory, $"petal_{slotNumber}");
            _perSlotPetalActiveImages[i] = LoadOptionalAsset(PetalsDirectory, $"petal_{slotNumber}_active");
        }
    }

    private ImageSource? LoadOptionalAsset(string? directory, string baseName)
    {
        var path = FindAssetFile(directory, baseName);
        return path != null ? LoadImageUnblocked(path) : null;
    }

    private ThemeConfig LoadConfigFromActivePack()
    {
        if (ActivePackDirectory == null)
        {
            return new ThemeConfig();
        }

        var themeFilePath = Path.Combine(ActivePackDirectory, "theme.json");
        try
        {
            if (File.Exists(themeFilePath))
            {
                var json = File.ReadAllText(themeFilePath);
                var loaded = JsonSerializer.Deserialize<ThemeConfig>(json, JsonOptions);
                if (loaded != null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if pack JSON has syntax errors.
        }

        return new ThemeConfig();
    }

    private static void ClampConfig(ThemeConfig cfg)
    {
        cfg.CenterCircleRadius = Math.Clamp(cfg.CenterCircleRadius, 24.0, 56.0);
        cfg.PetalInnerRadius = Math.Clamp(cfg.PetalInnerRadius, cfg.CenterCircleRadius + 2.0, 72.0);
        cfg.PetalOuterRadius = Math.Clamp(cfg.PetalOuterRadius, cfg.PetalInnerRadius + 30.0, 128.0);
        cfg.PetalGapDegrees = Math.Clamp(cfg.PetalGapDegrees, 0.0, 14.0);
        cfg.PetalCornerRadius = Math.Clamp(cfg.PetalCornerRadius, 0.0, 12.0);
        cfg.SelectedPopOutDistance = Math.Clamp(cfg.SelectedPopOutDistance, 0.0, 16.0);
        cfg.PetalTuckDistance = Math.Clamp(cfg.PetalTuckDistance, 10.0, 60.0);
        cfg.BorderThickness = Math.Clamp(cfg.BorderThickness, 0.5, 4.0);
        cfg.ActiveBorderThickness = Math.Clamp(cfg.ActiveBorderThickness, 0.5, 5.0);
        cfg.SlideDurationMs = Math.Clamp(cfg.SlideDurationMs, 30.0, 400.0);
        cfg.OpenStaggerMs = Math.Clamp(cfg.OpenStaggerMs, 0.0, 60.0);
        cfg.CloseStaggerMs = Math.Clamp(cfg.CloseStaggerMs, 0.0, 60.0);
    }

    private static SolidColorBrush ParseBrush(string? hex, string fallbackHex)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) &&
                System.Windows.Media.ColorConverter.ConvertFromString(hex) is System.Windows.Media.Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch
        {
            // Fall through to fallback hex.
        }

        var fallbackColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(fallbackHex);
        var fallbackBrush = new SolidColorBrush(fallbackColor);
        fallbackBrush.Freeze();
        return fallbackBrush;
    }
}

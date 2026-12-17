using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SoundScrollHub.UI;

/// <summary>
/// Serializable theme definition saved to %AppData%\SoundScrollHub\theme\theme.json.
/// Users can edit colors, fonts, geometry, animation timings, and custom petal/center PNGs without recompiling.
/// </summary>
public sealed class ThemeConfig
{
    // Colors (ARGB or RGB hex, e.g. "#EB18181B" or "#F59E0B")
    public string SurfaceColor { get; set; } = "#EB18181B";
    public string DimSurfaceColor { get; set; } = "#B818181B";
    public string BorderColor { get; set; } = "#FFF4F4F5";
    public string DimBorderColor { get; set; } = "#FF71717A";
    public string TextColor { get; set; } = "#FFF4F4F5";
    public string MutedTextColor { get; set; } = "#FFA1A1AA";

    public string ActiveSurfaceColor { get; set; } = "#FFF59E0B";
    public string ActiveBorderColor { get; set; } = "#FF18181B";
    public string ActiveTextColor { get; set; } = "#FF18181B";

    public string ConfirmColor { get; set; } = "#FF22C55E";
    public string DangerColor { get; set; } = "#FFEF4444";
    public string DialTrackColor { get; set; } = "#FF2E2E33";

    // Typography
    public string FontFamily { get; set; } = "Segoe UI Variable Display, Bahnschrift, Segoe UI";
    public double CenterTitleFontSize { get; set; } = 10.5;
    public double CenterSubtitleFontSize { get; set; } = 10.0;
    public double DialValueFontSize { get; set; } = 25.0;

    // Geometry (8-petal standard)
    public double CenterCircleRadius { get; set; } = 40.0;
    public double PetalInnerRadius { get; set; } = 45.0;
    public double PetalOuterRadius { get; set; } = 122.0;
    public double PetalGapDegrees { get; set; } = 3.6;
    public double SelectedPopOutDistance { get; set; } = 8.0;
    public double PetalTuckDistance { get; set; } = 38.0;
    public double BorderThickness { get; set; } = 1.5;
    public double ActiveBorderThickness { get; set; } = 2.0;

    // Motion timings (ms)
    public double SlideDurationMs { get; set; } = 135.0;
    public double OpenStaggerMs { get; set; } = 16.0;
    public double CloseStaggerMs { get; set; } = 14.0;
}

/// <summary>
/// Loads and caches resolved WPF brushes, fonts, and optional custom drawn petal/center images
/// from %AppData%\SoundScrollHub\theme\.
/// </summary>
public sealed class ThemeManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp" };

    public string ThemeDirectory { get; }
    public string IconsDirectory { get; }
    public string PetalsDirectory { get; }
    public string ThemeFilePath { get; }

    public ThemeConfig Config { get; private set; } = new();

    public SolidColorBrush SurfaceBrush { get; private set; } = null!;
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

    // Optional user-drawn custom petal and center images (loaded from theme/petals/)
    public ImageSource? CustomPetalImage { get; private set; }
    public ImageSource? CustomPetalActiveImage { get; private set; }
    public ImageSource? CustomCenterImage { get; private set; }
    private readonly ImageSource?[] _perSlotPetalImages = new ImageSource?[8];
    private readonly ImageSource?[] _perSlotPetalActiveImages = new ImageSource?[8];

    public event Action? ThemeReloaded;

    public ThemeManager()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        ThemeDirectory = Path.Combine(appData, "SoundScrollHub", "theme");
        IconsDirectory = Path.Combine(ThemeDirectory, "icons");
        PetalsDirectory = Path.Combine(ThemeDirectory, "petals");
        ThemeFilePath = Path.Combine(ThemeDirectory, "theme.json");

        EnsureThemeDirectoriesAndDefaultFile();
        Reload();
    }

    public void Reload()
    {
        EnsureThemeDirectoriesAndDefaultFile();
        Config = LoadConfig();
        ClampConfig(Config);

        SurfaceBrush = ParseBrush(Config.SurfaceColor, "#EB18181B");
        DimSurfaceBrush = ParseBrush(Config.DimSurfaceColor, "#B818181B");
        BorderBrush = ParseBrush(Config.BorderColor, "#FFF4F4F5");
        DimBorderBrush = ParseBrush(Config.DimBorderColor, "#FF71717A");
        TextBrush = ParseBrush(Config.TextColor, "#FFF4F4F5");
        MutedTextBrush = ParseBrush(Config.MutedTextColor, "#FFA1A1AA");
        ActiveSurfaceBrush = ParseBrush(Config.ActiveSurfaceColor, "#FFF59E0B");
        ActiveBorderBrush = ParseBrush(Config.ActiveBorderColor, "#FF18181B");
        ActiveTextBrush = ParseBrush(Config.ActiveTextColor, "#FF18181B");
        ConfirmBrush = ParseBrush(Config.ConfirmColor, "#FF22C55E");
        DangerBrush = ParseBrush(Config.DangerColor, "#FFEF4444");
        DialTrackBrush = ParseBrush(Config.DialTrackColor, "#FF2E2E33");

        UiFont = new System.Windows.Media.FontFamily(
            string.IsNullOrWhiteSpace(Config.FontFamily)
                ? "Segoe UI Variable Display, Bahnschrift, Segoe UI"
                : Config.FontFamily);

        LoadCustomPetalAssets();
        ThemeReloaded?.Invoke();
    }

    /// <summary>
    /// Returns a custom drawn image for petal index (0..7) if present in theme/petals/.
    /// Supports both per-slot images (petal_1.png..petal_8.png / petal_1_active.png)
    /// and a shared rotated petal image (petal.png / petal_active.png).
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

    public string? FindAssetFile(string directory, string baseName)
    {
        if (!Directory.Exists(directory))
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

    private ImageSource? LoadOptionalAsset(string directory, string baseName)
    {
        var path = FindAssetFile(directory, baseName);
        return path != null ? LoadImageUnblocked(path) : null;
    }

    private void EnsureThemeDirectoriesAndDefaultFile()
    {
        try
        {
            Directory.CreateDirectory(ThemeDirectory);
            Directory.CreateDirectory(IconsDirectory);
            Directory.CreateDirectory(PetalsDirectory);

            if (!File.Exists(ThemeFilePath))
            {
                var defaultJson = JsonSerializer.Serialize(new ThemeConfig(), JsonOptions);
                File.WriteAllText(ThemeFilePath, defaultJson);
            }
        }
        catch
        {
            // Ignore filesystem errors gracefully and continue with in-memory defaults.
        }
    }

    private ThemeConfig LoadConfig()
    {
        try
        {
            if (File.Exists(ThemeFilePath))
            {
                var json = File.ReadAllText(ThemeFilePath);
                var loaded = JsonSerializer.Deserialize<ThemeConfig>(json, JsonOptions);
                if (loaded != null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if user JSON has syntax errors.
        }

        return new ThemeConfig();
    }

    private static void ClampConfig(ThemeConfig cfg)
    {
        cfg.CenterCircleRadius = Math.Clamp(cfg.CenterCircleRadius, 24.0, 56.0);
        cfg.PetalInnerRadius = Math.Clamp(cfg.PetalInnerRadius, cfg.CenterCircleRadius + 2.0, 72.0);
        cfg.PetalOuterRadius = Math.Clamp(cfg.PetalOuterRadius, cfg.PetalInnerRadius + 30.0, 128.0);
        cfg.PetalGapDegrees = Math.Clamp(cfg.PetalGapDegrees, 0.0, 14.0);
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

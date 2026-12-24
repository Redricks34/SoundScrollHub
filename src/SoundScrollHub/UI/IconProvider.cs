using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SoundScrollHub.UI;

/// <summary>
/// Resolves UI icons by checking the active theme pack's icons/&lt;name&gt;.(png|jpg|bmp) first,
/// and falling back to the built-in unified 24x24 geometric outline family (1.75 stroke, round caps/joins).
/// </summary>
public sealed class IconProvider
{
    private const double MasterStroke = 1.75;
    private static readonly ConcurrentDictionary<string, Geometry> ParsedGeometryCache = new(StringComparer.Ordinal);

    public static readonly string[] BuiltInIconNames =
    {
        "mixer", "exit", "settings", "pin", "cursor", "check", "cross",
        "power", "shield", "step", "theme", "animation", "appear", "popout",
        "trigger", "tap1", "tap2", "hold", "update", "autoupdate", "layout",
        "home", "apps", "folder", "links", "media", "play", "pause", "prev", "next", "seek",
        "input", "add", "trash", "replace", "back"
    };

    private readonly ThemeManager _theme;
    private readonly Dictionary<string, ImageSource?> _customIconCache = new(StringComparer.OrdinalIgnoreCase);

    public IconProvider(ThemeManager theme)
    {
        _theme = theme;
        _theme.ThemeReloaded += ClearCache;
    }

    public void ClearCache()
    {
        _customIconCache.Clear();
    }

    public bool HasCustomImage(string iconName)
    {
        return ResolveCustomImage(iconName) != null;
    }

    public FrameworkElement GetIcon(string iconName, SolidColorBrush vectorBrush, double size)
    {
        var customImage = ResolveCustomImage(iconName);
        if (customImage != null)
        {
            var img = new System.Windows.Controls.Image
            {
                Source = customImage,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }

        return CreateBuiltInVectorIcon(iconName, vectorBrush, size, _theme.UiFont);
    }

    public static FrameworkElement CreateBuiltInVectorIcon(
        string iconName,
        SolidColorBrush vectorBrush,
        double size,
        System.Windows.Media.FontFamily? fallbackFont = null)
    {
        return iconName.ToLowerInvariant() switch
        {
            "mixer" => CreateSpeakerIcon(vectorBrush, size),
            "exit" => CreateExitDoorIcon(vectorBrush, size),
            "settings" => CreateGearIcon(vectorBrush, size),
            "pin" => CreatePinIcon(vectorBrush, size),
            "cursor" => CreateCursorIcon(vectorBrush, size),
            "check" => CreateCheckIcon(vectorBrush, size),
            "cross" => CreateCrossIcon(vectorBrush, size),
            "power" => CreatePowerIcon(vectorBrush, size),
            "shield" => CreateShieldIcon(vectorBrush, size),
            "step" => CreateSpeakerIcon(vectorBrush, size),
            "theme" => CreateThemeIcon(vectorBrush, size),
            "animation" => CreateAnimationIcon(vectorBrush, size),
            "appear" => CreateAppearIcon(vectorBrush, size),
            "popout" => CreatePopOutIcon(vectorBrush, size),
            "trigger" => CreateTriggerIcon(vectorBrush, size),
            "tap1" => CreateTap1Icon(vectorBrush, size),
            "tap2" => CreateTap2Icon(vectorBrush, size),
            "hold" => CreateHoldIcon(vectorBrush, size),
            "update" => CreateUpdateIcon(vectorBrush, size),
            "autoupdate" => CreateAutoUpdateIcon(vectorBrush, size),
            "layout" => CreateLayoutIcon(vectorBrush, size),
            "home" => CreateHomeIcon(vectorBrush, size),
            "apps" => CreateAppsIcon(vectorBrush, size),
            "folder" => CreateFolderIcon(vectorBrush, size),
            "links" => CreateLinksIcon(vectorBrush, size),
            "media" => CreateMediaIcon(vectorBrush, size),
            "play" => CreatePlayIcon(vectorBrush, size),
            "pause" => CreatePauseIcon(vectorBrush, size),
            "prev" => CreatePrevTrackIcon(vectorBrush, size),
            "next" => CreateNextTrackIcon(vectorBrush, size),
            "seek" => CreateSeekIcon(vectorBrush, size),
            "input" => CreateInputIcon(vectorBrush, size),
            "add" => CreateAddIcon(vectorBrush, size),
            "trash" => CreateTrashIcon(vectorBrush, size),
            "replace" => CreateReplaceIcon(vectorBrush, size),
            "back" => CreateBackIcon(vectorBrush, size),
            _ => CreateFallbackText(iconName, vectorBrush, size, fallbackFont)
        };
    }

    private ImageSource? ResolveCustomImage(string iconName)
    {
        if (_customIconCache.TryGetValue(iconName, out var cached))
        {
            return cached;
        }

        var path = _theme.FindAssetFile(_theme.IconsDirectory, iconName);
        var loaded = path != null ? ThemeManager.LoadImageUnblocked(path) : null;
        _customIconCache[iconName] = loaded;
        return loaded;
    }

    private static FrameworkElement CreateFallbackText(
        string text,
        SolidColorBrush brush,
        double size,
        System.Windows.Media.FontFamily? font = null)
    {
        return new TextBlock
        {
            Text = text,
            Foreground = brush,
            FontFamily = font ?? new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = Math.Max(11, size * 0.6),
            FontWeight = FontWeights.Medium,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    // --- Unified 24x24 geometric outline icon family (MasterStroke = 1.75) ---

    private static Viewbox CreateSpeakerIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 3.5,9.5 L 7.5,9.5 L 12.5,5 L 12.5,19 L 7.5,14.5 L 3.5,14.5 Z", brush));
        c.Children.Add(StrokePath("M 15.8,8.8 A 4.6,4.6 0 0 1 15.8,15.2", brush));
        c.Children.Add(StrokePath("M 18.6,6 A 8.4,8.4 0 0 1 18.6,18", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateExitDoorIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 13,4 L 6,4 A 2,2 0 0 0 4,6 L 4,18 A 2,2 0 0 0 6,20 L 13,20", brush));
        c.Children.Add(StrokePath("M 10,12 L 20,12", brush));
        c.Children.Add(StrokePath("M 16.5,8.5 L 20,12 L 16.5,15.5", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateGearIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        // Continuous symmetric 8-tooth precision gear contour + inner axle ring
        c.Children.Add(StrokePath(
            "M 10.35,5.4 L 10.67,3.1 L 13.33,3.1 L 13.65,5.4 L 15.5,6.17 L 17.35,4.77 L 19.23,6.65 L 17.83,8.5 " +
            "L 18.6,10.35 L 20.9,10.67 L 20.9,13.33 L 18.6,13.65 L 17.83,15.5 L 19.23,17.35 L 17.35,19.23 L 15.5,17.83 " +
            "L 13.65,18.6 L 13.33,20.9 L 10.67,20.9 L 10.35,18.6 L 8.5,17.83 L 6.65,19.23 L 4.77,17.35 L 6.17,15.5 " +
            "L 5.4,13.65 L 3.1,13.33 L 3.1,10.67 L 5.4,10.35 L 6.17,8.5 L 4.77,6.65 L 6.65,4.77 L 8.5,6.17 Z",
            brush));
        c.Children.Add(StrokeCircle(12, 12, 3.0, brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreatePinIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 12,21 C 12,21 18.5,15.2 18.5,10 A 6.5,6.5 0 1 0 5.5,10 C 5.5,15.2 12,21 12,21 Z", brush));
        c.Children.Add(StrokeCircle(12, 10, 2.3, brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateCursorIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 5.5,4 L 18.5,10.8 L 12.8,12.6 L 11,18.5 Z", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateCheckIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 4.5,12.5 L 9.5,17.5 L 19.5,6.5", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateCrossIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 6,6 L 18,18 M 18,6 L 6,18", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreatePowerIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 12,3.5 L 12,11.5", brush));
        c.Children.Add(StrokePath("M 17.2,6.6 A 7.5,7.5 0 1 1 6.8,6.6", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateShieldIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 12,3.5 L 19,6.2 L 19,12 C 19,16.4 15.8,19.4 12,20.8 C 8.2,19.4 5,16.4 5,12 L 5,6.2 Z", brush));
        c.Children.Add(StrokePath("M 9,12.2 L 11.2,14.4 L 15.5,10", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateThemeIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath(
            "M 12,3.5 C 7.3,3.5 3.5,7.3 3.5,12 C 3.5,16.7 7.3,20.5 12,20.5 " +
            "C 13.3,20.5 14.3,19.6 14.3,18.4 C 14.3,17.8 14.1,17.3 13.7,16.9 " +
            "C 13.4,16.6 13.2,16.1 13.2,15.6 C 13.2,14.5 14.1,13.6 15.2,13.6 " +
            "L 17.2,13.6 C 19.1,13.6 20.5,12.2 20.5,10.3 C 20.5,6.4 16.7,3.5 12,3.5 Z",
            brush));
        c.Children.Add(FillDot(7.8, 10.8, 0.9, brush));
        c.Children.Add(FillDot(10.6, 7.5, 0.9, brush));
        c.Children.Add(FillDot(15.0, 8.2, 0.9, brush));
        return WrapIcon(c, size);
    }

    /// <summary>
    /// Built-in unreplaceable badge for the Default theme (never overridden by resource packs).
    /// </summary>
    public static FrameworkElement CreateDefaultThemeBadge(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokeCircle(12, 12, 8.5, brush));
        c.Children.Add(StrokeCircle(12, 12, 3.0, brush));
        c.Children.Add(StrokePath("M 12,3.5 L 12,9 M 12,15 L 12,20.5 M 3.5,12 L 9,12 M 15,12 L 20.5,12", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateAnimationIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokeCircle(15.5, 8.5, 4.0, brush));
        c.Children.Add(StrokePath("M 5.5,13.5 A 7.5,7.5 0 0 1 9.5,7.8", brush));
        c.Children.Add(StrokePath("M 4.5,18.5 A 11,11 0 0 1 11.5,12.5", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateAppearIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokeCircle(12, 12, 2.6, brush));
        c.Children.Add(StrokePath(
            "M 12,6.4 L 12,3.2 M 15.96,8.04 L 18.22,5.78 M 17.6,12 L 20.8,12 M 15.96,15.96 L 18.22,18.22 " +
            "M 12,17.6 L 12,20.8 M 8.04,15.96 L 5.78,18.22 M 6.4,12 L 3.2,12 M 8.04,8.04 L 5.78,5.78",
            brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreatePopOutIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 5,18 A 9.5,9.5 0 0 1 19,18", brush));
        c.Children.Add(StrokePath("M 12,13.5 L 12,4.5 M 8.5,8 L 12,4.5 L 15.5,8", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateTriggerIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        // Tactile push-button dome with 3 click rays (clearly distinct from download/update arrow)
        c.Children.Add(StrokePath("M 4.5,19 L 19.5,19", brush));
        c.Children.Add(StrokePath("M 7.5,19 L 7.5,14.5 A 4.5,4.5 0 0 1 16.5,14.5 L 16.5,19", brush));
        c.Children.Add(StrokePath("M 12,4.5 L 12,7 M 6.2,6.8 L 8,8.6 M 17.8,6.8 L 16,8.6", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateTap1Icon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 5.5,8.5 L 8.5,6.5 L 8.5,17.5 M 6,17.5 L 11,17.5", brush));
        c.Children.Add(StrokePath("M 14.5,10.5 L 19.5,15.5 M 19.5,10.5 L 14.5,15.5", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateTap2Icon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 5,9.2 A 2.8,2.8 0 0 1 10.6,9.2 C 10.6,11.6 5,14.5 5,17.5 L 11,17.5", brush));
        c.Children.Add(StrokePath("M 14.5,10.5 L 19.5,15.5 M 19.5,10.5 L 14.5,15.5", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateHoldIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 12,3.5 A 8.5,8.5 0 1 1 5.2,17.1", brush));
        c.Children.Add(StrokeCircle(12, 12, 3.2, brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateUpdateIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 12,4 L 12,14.5 M 8.2,10.8 L 12,14.6 L 15.8,10.8", brush));
        c.Children.Add(StrokePath("M 4.5,16.5 L 4.5,18.5 A 1.5,1.5 0 0 0 6,20 L 18,20 A 1.5,1.5 0 0 0 19.5,18.5 L 19.5,16.5", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateAutoUpdateIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 5,11 A 7.2,7.2 0 0 1 17.8,7.2 M 18.2,4.2 L 18.2,7.6 L 14.8,7.6", brush));
        c.Children.Add(StrokePath("M 19,13 A 7.2,7.2 0 0 1 6.2,16.8 M 5.8,19.8 L 5.8,16.4 L 9.2,16.4", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateLayoutIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        // 4-way move/drag arrows (clearly distinct from the 2x2 Apps grid)
        c.Children.Add(StrokePath("M 12,3.5 L 12,20.5 M 3.5,12 L 20.5,12", brush));
        c.Children.Add(StrokePath("M 9,6.5 L 12,3.5 L 15,6.5", brush));
        c.Children.Add(StrokePath("M 9,17.5 L 12,20.5 L 15,17.5", brush));
        c.Children.Add(StrokePath("M 6.5,9 L 3.5,12 L 6.5,15", brush));
        c.Children.Add(StrokePath("M 17.5,9 L 20.5,12 L 17.5,15", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateHomeIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 4,11 L 12,4 L 20,11", brush));
        c.Children.Add(StrokePath("M 6.5,9.5 L 6.5,18.5 A 1.5,1.5 0 0 0 8,20 L 16,20 A 1.5,1.5 0 0 0 17.5,18.5 L 17.5,9.5", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateAppsIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokeRect(4.5, 4.5, 6.0, 6.0, 1.6, brush));
        c.Children.Add(StrokeRect(13.5, 4.5, 6.0, 6.0, 1.6, brush));
        c.Children.Add(StrokeRect(4.5, 13.5, 6.0, 6.0, 1.6, brush));
        c.Children.Add(StrokeRect(13.5, 13.5, 6.0, 6.0, 1.6, brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateFolderIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath(
            "M 3.5,7 A 1.5,1.5 0 0 1 5,5.5 L 9.5,5.5 L 11.5,8 L 19,8 A 1.5,1.5 0 0 1 20.5,9.5 " +
            "L 20.5,17.5 A 1.5,1.5 0 0 1 19,19 L 5,19 A 1.5,1.5 0 0 1 3.5,17.5 Z",
            brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateLinksIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath(
            "M 10,13 A 5,5 0 0 0 17.54,13.54 L 20.54,10.54 A 5,5 0 0 0 13.46,3.46 L 11.75,5.17",
            brush));
        c.Children.Add(StrokePath(
            "M 14,11 A 5,5 0 0 0 6.46,10.46 L 3.46,13.46 A 5,5 0 0 0 10.54,20.54 L 12.25,18.83",
            brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateMediaIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 9,17.2 L 9,6 L 19,4.5 L 19,15.2", brush));
        c.Children.Add(StrokeCircle(6.8, 17.2, 2.2, brush));
        c.Children.Add(StrokeCircle(16.8, 15.2, 2.2, brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreatePlayIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 7.5,5 L 18.5,12 L 7.5,19 Z", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreatePauseIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokeRect(6.0, 5.5, 4.0, 13.0, 1.2, brush));
        c.Children.Add(StrokeRect(14.0, 5.5, 4.0, 13.0, 1.2, brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreatePrevTrackIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 6,6 L 6,18", brush));
        c.Children.Add(StrokePath("M 18,6 L 9.5,12 L 18,18 Z", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateNextTrackIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 6,6 L 14.5,12 L 6,18 Z", brush));
        c.Children.Add(StrokePath("M 18,6 L 18,18", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateSeekIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 12,4 A 8,8 0 1 1 5.6,7.2", brush));
        c.Children.Add(StrokePath("M 5.2,4.2 L 5.4,7.6 L 8.8,7.4", brush));
        c.Children.Add(StrokePath("M 12,8.5 L 12,12 L 14.8,13.6", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateInputIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokeRect(3.0, 5.5, 18.0, 13.0, 2.0, brush));
        c.Children.Add(StrokePath("M 7,10 L 7.5,10 M 11.75,10 L 12.25,10 M 16.5,10 L 17,10 M 8,14.5 L 16,14.5", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateAddIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 12,5 L 12,19 M 5,12 L 19,12", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateTrashIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 4.5,7 L 19.5,7 M 9,7 L 9,5 A 1,1 0 0 1 10,4 L 14,4 A 1,1 0 0 1 15,5 L 15,7", brush));
        c.Children.Add(StrokePath("M 6.5,7 L 7.4,18.6 A 1.5,1.5 0 0 0 8.9,20 L 15.1,20 A 1.5,1.5 0 0 0 16.6,18.6 L 17.5,7", brush));
        c.Children.Add(StrokePath("M 10.2,11 L 10.2,16 M 13.8,11 L 13.8,16", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateReplaceIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 5,8.5 L 19,8.5 M 15.5,5 L 19,8.5 L 15.5,12", brush));
        c.Children.Add(StrokePath("M 19,15.5 L 5,15.5 M 8.5,12 L 5,15.5 L 8.5,19", brush));
        return WrapIcon(c, size);
    }

    private static Viewbox CreateBackIcon(SolidColorBrush brush, double size)
    {
        var c = NewCanvas();
        c.Children.Add(StrokePath("M 9,5.5 L 4.5,10 L 9,14.5", brush));
        c.Children.Add(StrokePath("M 4.5,10 L 14.5,10 A 4.5,4.5 0 0 1 14.5,19 L 11,19", brush));
        return WrapIcon(c, size);
    }

    /// <summary>
    /// Updates the brush of an already-built vector icon in place without re-parsing SVG geometry
    /// or recreating WPF Visual Tree nodes.
    /// </summary>
    public static void RecolorIcon(FrameworkElement? element, SolidColorBrush newBrush)
    {
        if (element is TextBlock tb)
        {
            tb.Foreground = newBrush;
            return;
        }

        if (element is not Viewbox { Child: Canvas canvas })
        {
            return;
        }

        foreach (UIElement child in canvas.Children)
        {
            if (child is Shape shape)
            {
                if (shape.Stroke != null && shape.Stroke != System.Windows.Media.Brushes.Transparent)
                {
                    shape.Stroke = newBrush;
                }

                if (shape.Fill != null && shape.Fill != System.Windows.Media.Brushes.Transparent)
                {
                    shape.Fill = newBrush;
                }
            }
        }
    }

    // --- Geometry primitives ---

    private static Canvas NewCanvas() => new() { Width = 24, Height = 24 };

    private static Geometry GetCachedGeometry(string data)
    {
        return ParsedGeometryCache.GetOrAdd(data, static d =>
        {
            var g = Geometry.Parse(d);
            if (g.CanFreeze)
            {
                g.Freeze();
            }
            return g;
        });
    }

    private static Path StrokePath(string data, SolidColorBrush brush) => new()
    {
        Data = GetCachedGeometry(data),
        Stroke = brush,
        StrokeThickness = MasterStroke,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
        Fill = System.Windows.Media.Brushes.Transparent
    };

    private static Ellipse StrokeCircle(double cx, double cy, double r, SolidColorBrush brush)
    {
        var el = new Ellipse
        {
            Width = r * 2.0,
            Height = r * 2.0,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = brush,
            StrokeThickness = MasterStroke
        };
        Canvas.SetLeft(el, cx - r);
        Canvas.SetTop(el, cy - r);
        return el;
    }

    private static Ellipse FillDot(double cx, double cy, double r, SolidColorBrush brush)
    {
        var el = new Ellipse
        {
            Width = r * 2.0,
            Height = r * 2.0,
            Fill = brush
        };
        Canvas.SetLeft(el, cx - r);
        Canvas.SetTop(el, cy - r);
        return el;
    }

    private static System.Windows.Shapes.Rectangle StrokeRect(
        double x,
        double y,
        double w,
        double h,
        double rx,
        SolidColorBrush brush,
        double rotateDeg = 0.0)
    {
        var rect = new System.Windows.Shapes.Rectangle
        {
            Width = w,
            Height = h,
            RadiusX = rx,
            RadiusY = rx,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = brush,
            StrokeThickness = MasterStroke
        };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        if (Math.Abs(rotateDeg) > 0.01)
        {
            rect.RenderTransform = new RotateTransform(rotateDeg, w / 2.0, h / 2.0);
        }
        return rect;
    }

    private static Viewbox WrapIcon(Canvas canvas, double size)
    {
        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SoundScrollHub.UI;

/// <summary>
/// Resolves UI icons by checking %AppData%\SoundScrollHub\theme\icons\<name>.(png|jpg|bmp) first,
/// and falling back to built-in crisp flat vector icons when no custom image is present.
/// </summary>
public sealed class IconProvider
{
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
            "step" => CreateStepDialIcon(vectorBrush, size),
            "theme" => CreateThemeIcon(vectorBrush, size),
            "animation" => CreateAnimationIcon(vectorBrush, size),
            "appear" => CreateAppearIcon(vectorBrush, size),
            "popout" => CreatePopOutIcon(vectorBrush, size),
            "trigger" => CreateTriggerIcon(vectorBrush, size),
            "tap1" => CreateTapCountIcon("1×", vectorBrush, size),
            "tap2" => CreateTapCountIcon("2×", vectorBrush, size),
            "hold" => CreateHoldIcon(vectorBrush, size),
            "update" => CreateUpdateIcon(vectorBrush, size),
            "autoupdate" => CreateAutoUpdateIcon(vectorBrush, size),
            "layout" => CreateLayoutIcon(vectorBrush, size),
            "home" => CreateHomeIcon(vectorBrush, size),
            "apps" => CreateAppsIcon(vectorBrush, size),
            "add" => CreateAddIcon(vectorBrush, size),
            "trash" => CreateTrashIcon(vectorBrush, size),
            "replace" => CreateReplaceIcon(vectorBrush, size),
            "back" => CreateBackSymbol(vectorBrush, size),
            _ => CreateFallbackText(iconName, vectorBrush, size)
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

    private FrameworkElement CreateBackSymbol(SolidColorBrush brush, double size)
    {
        return new TextBlock
        {
            Text = "↩",
            Foreground = brush,
            FontFamily = _theme.SymbolFont,
            FontSize = Math.Max(14, size * 0.78),
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    private FrameworkElement CreateFallbackText(string text, SolidColorBrush brush, double size)
    {
        return new TextBlock
        {
            Text = text,
            Foreground = brush,
            FontFamily = _theme.UiFont,
            FontSize = Math.Max(12, size * 0.65),
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreateSpeakerIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 3,9 L 7.5,9 L 13,4.5 L 13,19.5 L 7.5,15 L 3,15 Z"),
            Fill = brush
        });

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 16,8.5 A 4.8,4.8 0 0 1 16,15.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 18.8,6 A 8.2,8.2 0 0 1 18.8,18"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateExitDoorIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 13,4 L 5,4 L 5,20 L 13,20"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 10,12 L 20,12"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 16.5,8.5 L 20.2,12 L 16.5,15.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateGearIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        const double toothW = 3.6;
        const double toothH = 4.0;
        const double toothTop = 1.8;
        const double toothLeft = 12.0 - (toothW / 2.0);

        for (var i = 0; i < 8; i++)
        {
            var angle = i * 45.0;
            var tooth = new System.Windows.Shapes.Rectangle
            {
                Width = toothW,
                Height = toothH,
                RadiusX = 0.8,
                RadiusY = 0.8,
                Fill = brush
            };
            Canvas.SetLeft(tooth, toothLeft);
            Canvas.SetTop(tooth, toothTop);
            tooth.RenderTransform = new RotateTransform(angle, toothW / 2.0, 12.0 - toothTop);
            canvas.Children.Add(tooth);
        }

        const double ringSize = 14.4;
        var ring = new Ellipse
        {
            Width = ringSize,
            Height = ringSize,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = brush,
            StrokeThickness = 3.4
        };
        Canvas.SetLeft(ring, 12.0 - (ringSize / 2.0));
        Canvas.SetTop(ring, 12.0 - (ringSize / 2.0));
        canvas.Children.Add(ring);

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreatePinIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,3 C 8.1,3 5,6.1 5,10 C 5,15.2 12,21 12,21 C 12,21 19,15.2 19,10 C 19,6.1 15.9,3 12,3 Z"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = System.Windows.Media.Brushes.Transparent
        });

        var dot = new Ellipse { Width = 5.0, Height = 5.0, Fill = brush };
        Canvas.SetLeft(dot, 9.5);
        Canvas.SetTop(dot, 7.5);
        canvas.Children.Add(dot);

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateCursorIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 6,4 L 6,19 L 10.5,14.8 L 13.8,20.5 L 16.2,19.2 L 13,13.6 L 18.5,13.2 Z"),
            Fill = brush
        });
        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateCheckIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 4.5,12.5 L 9.5,17.5 L 19.5,6.5"),
            Stroke = brush,
            StrokeThickness = 2.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });
        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateCrossIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 6,6 L 18,18 M 18,6 L 6,18"),
            Stroke = brush,
            StrokeThickness = 2.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });
        return WrapIcon(canvas, size);
    }

    private static Viewbox CreatePowerIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,3.5 L 12,11.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 16.6,6.4 A 7.2,7.2 0 1 1 7.4,6.4"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateShieldIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,3 L 19,6 L 19,12.2 C 19,16.4 15.9,19.6 12,21 C 8.1,19.6 5,16.4 5,12.2 L 5,6 Z"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = System.Windows.Media.Brushes.Transparent
        });

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 9,12 L 11.2,14.2 L 15.5,9.8"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateStepDialIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var bar1 = new System.Windows.Shapes.Rectangle { Width = 3.6, Height = 6.0, RadiusX = 1.0, RadiusY = 1.0, Fill = brush };
        Canvas.SetLeft(bar1, 4.0);
        Canvas.SetTop(bar1, 14.0);
        canvas.Children.Add(bar1);

        var bar2 = new System.Windows.Shapes.Rectangle { Width = 3.6, Height = 10.5, RadiusX = 1.0, RadiusY = 1.0, Fill = brush };
        Canvas.SetLeft(bar2, 10.2);
        Canvas.SetTop(bar2, 9.5);
        canvas.Children.Add(bar2);

        var bar3 = new System.Windows.Shapes.Rectangle { Width = 3.6, Height = 15.0, RadiusX = 1.0, RadiusY = 1.0, Fill = brush };
        Canvas.SetLeft(bar3, 16.4);
        Canvas.SetTop(bar3, 5.0);
        canvas.Children.Add(bar3);

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateThemeIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Minimalist layered swatch / palette icon
        var palette = new Path
        {
            Data = Geometry.Parse("M 12,3 C 7,3 3,7 3,12 C 3,17 7,21 12,21 C 13.4,21 14.4,20 14.4,18.8 C 14.4,18.2 14.2,17.7 13.8,17.3 C 13.5,16.9 13.3,16.5 13.3,16 C 13.3,14.9 14.2,14 15.3,14 L 17.5,14 C 19.5,14 21,12.5 21,10.5 C 21,6.2 17,3 12,3 Z"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = System.Windows.Media.Brushes.Transparent
        };
        canvas.Children.Add(palette);

        var dots = new (double x, double y)[] { (8.2, 10.2), (10.8, 7.2), (14.8, 7.8) };
        foreach (var (x, y) in dots)
        {
            var dot = new Ellipse { Width = 2.6, Height = 2.6, Fill = brush };
            Canvas.SetLeft(dot, x - 1.3);
            Canvas.SetTop(dot, y - 1.3);
            canvas.Children.Add(dot);
        }

        return WrapIcon(canvas, size);
    }

    /// <summary>
    /// Built-in unreplaceable badge for the Default theme (never overridden by resource packs).
    /// </summary>
    public static FrameworkElement CreateDefaultThemeBadge(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Outer ring representing the standard 8-petal wheel
        var outer = new Ellipse
        {
            Width = 18.0,
            Height = 18.0,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = brush,
            StrokeThickness = 2.0
        };
        Canvas.SetLeft(outer, 3.0);
        Canvas.SetTop(outer, 3.0);
        canvas.Children.Add(outer);

        // 4 subtle cardinal spokes + solid center hub dot
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,3 L 12,7.5 M 12,16.5 L 12,21 M 3,12 L 7.5,12 M 16.5,12 L 21,12"),
            Stroke = brush,
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        var centerDot = new Ellipse
        {
            Width = 5.4,
            Height = 5.4,
            Fill = brush
        };
        Canvas.SetLeft(centerDot, 9.3);
        Canvas.SetTop(centerDot, 9.3);
        canvas.Children.Add(centerDot);

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateAnimationIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Motion trail arcs + moving circle
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 4,15 A 7,7 0 0 1 11,8"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 5,19 A 10,10 0 0 1 14,10"),
            Stroke = brush,
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        var orb = new Ellipse
        {
            Width = 8.0,
            Height = 8.0,
            Fill = brush
        };
        Canvas.SetLeft(orb, 12.5);
        Canvas.SetTop(orb, 4.5);
        canvas.Children.Add(orb);

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateAppearIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Bursting rays from a central dot (open/close fan-out)
        var center = new Ellipse { Width = 6.0, Height = 6.0, Fill = brush };
        Canvas.SetLeft(center, 9.0);
        Canvas.SetTop(center, 9.0);
        canvas.Children.Add(center);

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,3 L 12,6.2 M 12,17.8 L 12,21 M 3,12 L 6.2,12 M 17.8,12 L 21,12 M 5.6,5.6 L 7.9,7.9 M 16.1,16.1 L 18.4,18.4 M 18.4,5.6 L 16.1,7.9 M 7.9,16.1 L 5.6,18.4"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreatePopOutIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Arrow sliding outward from an arc (petal pop-out)
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 5,17 A 10,10 0 0 1 19,17"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,13 L 12,4.5 M 8.5,8 L 12,4.5 L 15.5,8"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateTriggerIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Minimalist push-button / knob press icon (down arrow onto a button bar)
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,3.5 L 12,13.5 M 8.5,10 L 12,13.5 L 15.5,10"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 5,18.5 L 19,18.5"),
            Stroke = brush,
            StrokeThickness = 2.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        return WrapIcon(canvas, size);
    }

    private FrameworkElement CreateTapCountIcon(string label, SolidColorBrush brush, double size)
    {
        return new TextBlock
        {
            Text = label,
            Foreground = brush,
            FontFamily = _theme.UiFont,
            FontSize = Math.Max(13, size * 0.68),
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreateHoldIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Outer timer arc + solid inner press dot (represents hold duration)
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,3.5 A 8.5,8.5 0 1 1 5.2,17.2"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        var dot = new Ellipse { Width = 7.0, Height = 7.0, Fill = brush };
        Canvas.SetLeft(dot, 8.5);
        Canvas.SetTop(dot, 8.5);
        canvas.Children.Add(dot);

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateUpdateIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Downward download arrow
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,4 L 12,15 M 8,11.5 L 12,15.5 L 16,11.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        // Bottom tray bar
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 5,16.5 L 5,19.5 L 19,19.5 L 19,16.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateAutoUpdateIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Two opposing circular refresh arcs
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 5.5,10 A 7,7 0 0 1 17.5,7.2 M 18,4.2 L 18,7.6 L 14.6,7.6"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 18.5,14 A 7,7 0 0 1 6.5,16.8 M 6,19.8 L 6,16.4 L 9.4,16.4"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateLayoutIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // 4 clean rounded grid tiles representing customizable slot layout
        var positions = new (double x, double y)[] { (4, 4), (13.5, 4), (4, 13.5), (13.5, 13.5) };
        foreach (var (x, y) in positions)
        {
            var tile = new System.Windows.Shapes.Rectangle
            {
                Width = 6.5,
                Height = 6.5,
                RadiusX = 1.6,
                RadiusY = 1.6,
                Fill = System.Windows.Media.Brushes.Transparent,
                Stroke = brush,
                StrokeThickness = 2.0
            };
            Canvas.SetLeft(tile, x);
            Canvas.SetTop(tile, y);
            canvas.Children.Add(tile);
        }

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateHomeIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 4,11 L 12,4 L 20,11 M 6.5,9.5 L 6.5,19.5 L 17.5,19.5 L 17.5,9.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateAppsIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // 3x3 crisp app launcher dots
        double[] coords = { 5.5, 12.0, 18.5 };
        foreach (var y in coords)
        {
            foreach (var x in coords)
            {
                var dot = new Ellipse { Width = 3.6, Height = 3.6, Fill = brush };
                Canvas.SetLeft(dot, x - 1.8);
                Canvas.SetTop(dot, y - 1.8);
                canvas.Children.Add(dot);
            }
        }

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateAddIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 12,5 L 12,19 M 5,12 L 19,12"),
            Stroke = brush,
            StrokeThickness = 2.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateTrashIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 4.5,7 L 19.5,7 M 9,7 L 9,4.5 L 15,4.5 L 15,7 M 6.5,7 L 7.5,19.5 L 16.5,19.5 L 17.5,7 M 10,10.5 L 10,16 M 14,10.5 L 14,16"),
            Stroke = brush,
            StrokeThickness = 1.9,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateReplaceIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse("M 5,9 L 18,9 M 14.5,5.5 L 18.2,9 L 14.5,12.5 M 19,15 L 6,15 M 9.5,11.5 L 5.8,15 L 9.5,18.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        });

        return WrapIcon(canvas, size);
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

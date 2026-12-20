using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace SoundScrollHub.UI;

/// <summary>
/// Renders ready-to-edit PNG templates (petals, active petal, center medallion, wheel guide,
/// pack thumbnail, and all built-in icons) into a newly created starter theme pack.
/// </summary>
internal static class ThemeTemplateExporter
{
    private const int WheelCanvasPx = 560; // 2x resolution of the 280x280 radial menu
    private const int MedallionPx = 256;
    private const int IconPx = 128;

    public static void ExportTemplateAssets(string targetDir, ThemeConfig cfg)
    {
        var iconsDir = System.IO.Path.Combine(targetDir, "icons");
        var petalsDir = System.IO.Path.Combine(targetDir, "petals");
        Directory.CreateDirectory(iconsDir);
        Directory.CreateDirectory(petalsDir);

        var surfaceBrush = ParseFrozenBrush(cfg.SurfaceColor, "#F219191B");
        var centerBrush = ParseFrozenBrush(cfg.CenterSurfaceColor, "#FA101012");
        var borderBrush = ParseFrozenBrush(cfg.BorderColor, "#24EDEDED");
        var activeBrush = ParseFrozenBrush(cfg.ActiveSurfaceColor, "#FFE59500");
        var activeBorderBrush = ParseFrozenBrush(cfg.ActiveBorderColor, "#38FFFFFF");
        var iconBrush = ParseFrozenBrush(cfg.TextColor, "#FFEDEDED");
        var mutedBrush = ParseFrozenBrush(cfg.MutedTextColor, "#FF8E8E95");

        // 1. Pack thumbnail (256x256)
        ExportPackThumbnail(System.IO.Path.Combine(targetDir, "pack.png"), centerBrush, borderBrush, iconBrush, activeBrush);

        // 2. Top petals (560x560, 12-o'clock slot; auto-rotated across all 8 slots by SoundScrollHub)
        ExportTopPetal(System.IO.Path.Combine(petalsDir, "petal.png"), cfg, surfaceBrush, borderBrush, cfg.BorderThickness * 2.0);
        ExportTopPetal(System.IO.Path.Combine(petalsDir, "petal_active.png"), cfg, activeBrush, activeBorderBrush, cfg.ActiveBorderThickness * 2.0);

        // 3. Center circular medallion (256x256)
        ExportCenterMedallion(System.IO.Path.Combine(petalsDir, "center.png"), centerBrush, borderBrush);

        // 4. Designer alignment guide (560x560 — reference only, not loaded by the app)
        ExportWheelGuide(System.IO.Path.Combine(petalsDir, "wheel_guide.png"), cfg, activeBrush, mutedBrush);

        // 5. All built-in icons (128x128 transparent PNGs)
        foreach (var iconName in IconProvider.BuiltInIconNames)
        {
            ExportIconTemplate(System.IO.Path.Combine(iconsDir, $"{iconName}.png"), iconName, iconBrush);
        }

        // 6. Template usage guide README.txt
        WriteGuideReadme(System.IO.Path.Combine(targetDir, "README.txt"), cfg);
    }

    private static void ExportPackThumbnail(
        string filePath,
        SolidColorBrush bgBrush,
        SolidColorBrush borderBrush,
        SolidColorBrush iconBrush,
        SolidColorBrush accentBrush)
    {
        var root = new Grid
        {
            Width = MedallionPx,
            Height = MedallionPx,
            Background = System.Windows.Media.Brushes.Transparent
        };

        var tile = new Border
        {
            Width = 232,
            Height = 232,
            CornerRadius = new CornerRadius(52),
            Background = bgBrush,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(3),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };

        var innerCanvas = new Canvas { Width = 232, Height = 232 };
        var badge = IconProvider.CreateDefaultThemeBadge(iconBrush, 148);
        Canvas.SetLeft(badge, (232 - 148) / 2.0);
        Canvas.SetTop(badge, (232 - 148) / 2.0);
        innerCanvas.Children.Add(badge);

        // Small signature amber top-right accent arc
        var accentArc = new System.Windows.Shapes.Path
        {
            Data = RadialGeometry.CreateArc(116, 52, -80, -10),
            Stroke = accentBrush,
            StrokeThickness = 10,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        innerCanvas.Children.Add(accentArc);

        tile.Child = innerCanvas;
        root.Children.Add(tile);
        RenderToPng(root, MedallionPx, MedallionPx, filePath);
    }

    private static void ExportTopPetal(
        string filePath,
        ThemeConfig cfg,
        SolidColorBrush fill,
        SolidColorBrush stroke,
        double strokeThickness)
    {
        const double center = WheelCanvasPx / 2.0;
        var sweepAngle = (360.0 / 8.0) - cfg.PetalGapDegrees;
        var startAngle = -90.0 - (sweepAngle / 2.0);
        var endAngle = -90.0 + (sweepAngle / 2.0);

        var canvas = new Canvas
        {
            Width = WheelCanvasPx,
            Height = WheelCanvasPx,
            Background = System.Windows.Media.Brushes.Transparent
        };

        var sector = new System.Windows.Shapes.Path
        {
            Data = RadialGeometry.CreateAnnularSector(
                center,
                cfg.PetalInnerRadius * 2.0,
                cfg.PetalOuterRadius * 2.0,
                startAngle,
                endAngle,
                cfg.PetalCornerRadius * 2.0),
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            StrokeLineJoin = PenLineJoin.Round
        };
        canvas.Children.Add(sector);

        RenderToPng(canvas, WheelCanvasPx, WheelCanvasPx, filePath);
    }

    private static void ExportCenterMedallion(string filePath, SolidColorBrush fill, SolidColorBrush stroke)
    {
        var canvas = new Canvas
        {
            Width = MedallionPx,
            Height = MedallionPx,
            Background = System.Windows.Media.Brushes.Transparent
        };

        const double diameter = 240.0;
        const double offset = (MedallionPx - diameter) / 2.0;

        var circle = new Ellipse
        {
            Width = diameter,
            Height = diameter,
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = 3.0
        };
        Canvas.SetLeft(circle, offset);
        Canvas.SetTop(circle, offset);
        canvas.Children.Add(circle);

        RenderToPng(canvas, MedallionPx, MedallionPx, filePath);
    }

    private static void ExportWheelGuide(
        string filePath,
        ThemeConfig cfg,
        SolidColorBrush accentBrush,
        SolidColorBrush mutedBrush)
    {
        const double center = WheelCanvasPx / 2.0;
        var canvas = new Canvas
        {
            Width = WheelCanvasPx,
            Height = WheelCanvasPx,
            Background = System.Windows.Media.Brushes.Transparent
        };

        var slotStroke = ParseFrozenBrush("#99EDEDED", "#99EDEDED");
        var topSlotFill = ParseFrozenBrush("#22E59500", "#22E59500");
        var iconTargetStroke = ParseFrozenBrush("#776FE3F5", "#776FE3F5");
        var uiFont = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI");

        var sweepAngle = (360.0 / 8.0) - cfg.PetalGapDegrees;
        var iconRadius = (cfg.PetalInnerRadius + cfg.PetalOuterRadius); // 2x of midpoint radius

        for (var i = 0; i < 8; i++)
        {
            var mid = -90.0 + (i * 45.0);
            var start = mid - (sweepAngle / 2.0);
            var end = mid + (sweepAngle / 2.0);

            var sector = new System.Windows.Shapes.Path
            {
                Data = RadialGeometry.CreateAnnularSector(
                    center,
                    cfg.PetalInnerRadius * 2.0,
                    cfg.PetalOuterRadius * 2.0,
                    start,
                    end,
                    cfg.PetalCornerRadius * 2.0),
                Fill = i == 0 ? topSlotFill : System.Windows.Media.Brushes.Transparent,
                Stroke = i == 0 ? accentBrush : slotStroke,
                StrokeThickness = i == 0 ? 2.5 : 1.5,
                StrokeDashArray = i == 0 ? null : new DoubleCollection { 4, 3 }
            };
            canvas.Children.Add(sector);

            // Icon safe-zone circle (44x44 at 2x = 22x22 in wheel)
            var iconPos = RadialGeometry.PolarToCartesian(center, iconRadius, mid);
            var iconZone = new Ellipse
            {
                Width = 44,
                Height = 44,
                Fill = System.Windows.Media.Brushes.Transparent,
                Stroke = iconTargetStroke,
                StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 2, 2 }
            };
            Canvas.SetLeft(iconZone, iconPos.X - 22);
            Canvas.SetTop(iconZone, iconPos.Y - 22);
            canvas.Children.Add(iconZone);

            // Slot number label (1..8)
            var label = new TextBlock
            {
                Text = i == 0 ? "1 (TOP)" : (i + 1).ToString(),
                Foreground = i == 0 ? accentBrush : mutedBrush,
                FontFamily = uiFont,
                FontSize = i == 0 ? 13 : 14,
                FontWeight = FontWeights.SemiBold,
                Width = 64,
                TextAlignment = TextAlignment.Center
            };
            Canvas.SetLeft(label, iconPos.X - 32);
            Canvas.SetTop(label, iconPos.Y - 9);
            canvas.Children.Add(label);
        }

        // Center circle outline + crosshair
        var centerDia = cfg.CenterCircleRadius * 4.0;
        var centerCircle = new Ellipse
        {
            Width = centerDia,
            Height = centerDia,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = slotStroke,
            StrokeThickness = 2.0
        };
        Canvas.SetLeft(centerCircle, center - (centerDia / 2.0));
        Canvas.SetTop(centerCircle, center - (centerDia / 2.0));
        canvas.Children.Add(centerCircle);

        canvas.Children.Add(new Line { X1 = center - 16, Y1 = center, X2 = center + 16, Y2 = center, Stroke = accentBrush, StrokeThickness = 1.5 });
        canvas.Children.Add(new Line { X1 = center, Y1 = center - 16, X2 = center, Y2 = center + 16, Stroke = accentBrush, StrokeThickness = 1.5 });

        var centerText = new TextBlock
        {
            Text = "560×560\nCenter (280,280)",
            Foreground = mutedBrush,
            FontFamily = uiFont,
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            Width = 120
        };
        Canvas.SetLeft(centerText, center - 60);
        Canvas.SetTop(centerText, center + 20);
        canvas.Children.Add(centerText);

        RenderToPng(canvas, WheelCanvasPx, WheelCanvasPx, filePath);
    }

    private static void ExportIconTemplate(string filePath, string iconName, SolidColorBrush brush)
    {
        var root = new Grid
        {
            Width = IconPx,
            Height = IconPx,
            Background = System.Windows.Media.Brushes.Transparent
        };

        var icon = IconProvider.CreateBuiltInVectorIcon(iconName, brush, size: 96.0);
        icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        icon.VerticalAlignment = System.Windows.VerticalAlignment.Center;
        root.Children.Add(icon);

        RenderToPng(root, IconPx, IconPx, filePath);
    }

    private static void RenderToPng(FrameworkElement element, int widthPx, int heightPx, string filePath)
    {
        element.Measure(new System.Windows.Size(widthPx, heightPx));
        element.Arrange(new Rect(0, 0, widthPx, heightPx));
        element.UpdateLayout();

        var rtb = new RenderTargetBitmap(widthPx, heightPx, 96.0, 96.0, PixelFormats.Pbgra32);
        rtb.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using var fs = File.Create(filePath);
        encoder.Save(fs);
    }

    private static SolidColorBrush ParseFrozenBrush(string? hex, string fallbackHex)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) &&
                System.Windows.Media.ColorConverter.ConvertFromString(hex) is System.Windows.Media.Color color)
            {
                var b = new SolidColorBrush(color);
                b.Freeze();
                return b;
            }
        }
        catch
        {
            // Fall back below.
        }

        var fb = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(fallbackHex));
        fb.Freeze();
        return fb;
    }

    private static void WriteGuideReadme(string filePath, ThemeConfig cfg)
    {
        var sb = new StringBuilder();
        sb.AppendLine("SoundScrollHub — Шаблон темы / Theme Pack Template");
        sb.AppendLine("==================================================");
        sb.AppendLine();
        sb.AppendLine("Все PNG-файлы в этой папке уже имеют точные размеры и прозрачный фон —");
        sb.AppendLine("просто открывай их в Photoshop / Figma / Aseprite и перерисовывай поверх.");
        sb.AppendLine();
        sb.AppendLine("1. Превью пака:");
        sb.AppendLine("   - pack.png                  (256x256 PNG) — иконка темы в меню «Настройки -> Темы»");
        sb.AppendLine();
        sb.AppendLine("2. Лепестки и центр (папка petals/):");
        sb.AppendLine("   - petals/petal.png          (560x560 PNG) — верхний лепесток (на 12 часов), автоматически вращается на все 8 слотов");
        sb.AppendLine("   - petals/petal_active.png   (560x560 PNG) — он же в активном (выбранном) состоянии");
        sb.AppendLine("   - petals/center.png         (256x256 PNG) — центральный медальон колеса");
        sb.AppendLine("   - petals/wheel_guide.png    (560x560 PNG) — разметка-подложка с 8 слотами, центром (280,280) и зоной иконок");
        sb.AppendLine("                               (приложение этот файл не загружает — он только для удобства рисования)");
        sb.AppendLine();
        sb.AppendLine("   Дополнительно можно нарисовать индивидуальный арт для каждого из 8 слотов:");
        sb.AppendLine("   - petals/petal_1.png .. petal_8.png          (560x560 PNG, слот 1 = верх, далее по часовой)");
        sb.AppendLine("   - petals/petal_1_active.png .. petal_8_active.png");
        sb.AppendLine();
        sb.AppendLine("3. Иконки (папка icons/):");
        sb.AppendLine("   - icons/<name>.png          (128x128 PNG, прозрачный фон) — все 29 стандартных иконок.");
        sb.AppendLine("   - Совет: любой PNG в icons/ или petals/ можно УДАЛИТЬ — тогда для него автоматически");
        sb.AppendLine("     вернётся встроенный вектор (который сам перекрашивается в ActiveTextColor при выборе).");
        sb.AppendLine();
        sb.AppendLine("4. Цвета, шрифты и размеры (theme.json):");
        sb.AppendLine($"   - CenterCircleRadius: {cfg.CenterCircleRadius} (в 2x-шаблоне = {cfg.CenterCircleRadius * 2} px радиус)");
        sb.AppendLine($"   - PetalInnerRadius:   {cfg.PetalInnerRadius} (в 2x-шаблоне = {cfg.PetalInnerRadius * 2} px)");
        sb.AppendLine($"   - PetalOuterRadius:   {cfg.PetalOuterRadius} (в 2x-шаблоне = {cfg.PetalOuterRadius * 2} px)");
        sb.AppendLine();
        sb.AppendLine("5. Проверка без перезапуска:");
        sb.AppendLine("   Выбери тему в колесе (Настройки -> Темы) и после правки картинок нажимай");
        sb.AppendLine("   ПКМ по иконке в трее -> «Перезагрузить тему».");

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }
}

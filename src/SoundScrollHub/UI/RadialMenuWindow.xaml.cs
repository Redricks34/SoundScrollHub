using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SoundScrollHub.Native;

namespace SoundScrollHub.UI;

public partial class RadialMenuWindow : Window
{
    private const int PetalCount = 8;
    private const double CanvasSize = 280.0;
    private const double Center = CanvasSize / 2.0;

    private const double CenterCircleRadius = 32.0;
    private const double PetalInnerRadius = 44.0;
    private const double PetalOuterRadius = 124.0;
    private const double PetalGapDegrees = 4.5;

    // Flat, minimalist high-contrast palette (no gradients) visible on dark, light, and colorful backgrounds.
    private static readonly SolidColorBrush SurfaceBrush = CreateFrozenBrush(0xEB, 0x18, 0x18, 0x1B);
    private static readonly SolidColorBrush BorderBrushColor = CreateFrozenBrush(0xFF, 0xF4, 0xF4, 0xF5);
    private static readonly SolidColorBrush TextBrush = CreateFrozenBrush(0xFF, 0xF4, 0xF4, 0xF5);

    private static readonly SolidColorBrush ActiveSurfaceBrush = CreateFrozenBrush(0xFF, 0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush ActiveBorderBrush = CreateFrozenBrush(0xFF, 0x18, 0x18, 0x1B);
    private static readonly SolidColorBrush ActiveTextBrush = CreateFrozenBrush(0xFF, 0x18, 0x18, 0x1B);

    private readonly Path[] _petalPaths = new Path[PetalCount];
    private readonly TextBlock[] _petalLabels = new TextBlock[PetalCount];
    private int _selectedIndex = -1;

    public bool IsMenuOpen => IsVisible;

    public RadialMenuWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Win32Helper.ApplyOverlayWindowStyles(this);
        BuildRadialGeometry();
    }

    public void ShowAtCursor()
    {
        var (cursorDip, workArea) = Win32Helper.GetCursorAndWorkAreaInDips();

        var targetLeft = cursorDip.X - Center;
        var targetTop = cursorDip.Y - Center;

        // Keep the full radial menu inside the active monitor's working area.
        targetLeft = Math.Clamp(targetLeft, workArea.Left, workArea.Right - CanvasSize);
        targetTop = Math.Clamp(targetTop, workArea.Top, workArea.Bottom - CanvasSize);

        Left = targetLeft;
        Top = targetTop;

        SetSelectedIndex(-1);
        Show();
    }

    public void CloseMenu()
    {
        if (IsVisible)
        {
            Hide();
        }
    }

    public void StepSelection(int delta)
    {
        if (!IsVisible)
        {
            return;
        }

        if (_selectedIndex < 0)
        {
            SetSelectedIndex(delta >= 0 ? 0 : PetalCount - 1);
            return;
        }

        var next = (_selectedIndex + delta) % PetalCount;
        if (next < 0)
        {
            next += PetalCount;
        }

        SetSelectedIndex(next);
    }

    private void SetSelectedIndex(int index)
    {
        _selectedIndex = index;

        for (var i = 0; i < PetalCount; i++)
        {
            var isSelected = i == _selectedIndex;
            _petalPaths[i].Fill = isSelected ? ActiveSurfaceBrush : SurfaceBrush;
            _petalPaths[i].Stroke = isSelected ? ActiveBorderBrush : BorderBrushColor;
            _petalPaths[i].StrokeThickness = isSelected ? 2.0 : 1.5;
            _petalLabels[i].Foreground = isSelected ? ActiveTextBrush : TextBrush;
            _petalLabels[i].FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold;
        }
    }

    private void BuildRadialGeometry()
    {
        MenuCanvas.Children.Clear();

        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - PetalGapDegrees;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            // Start petal 0 centered at the top (-90 deg) and proceed clockwise.
            var midAngle = -90.0 + (i * sectorAngle);
            var startAngle = midAngle - (sweepAngle / 2.0);
            var endAngle = midAngle + (sweepAngle / 2.0);

            var petalPath = new Path
            {
                Data = CreateAnnularSectorGeometry(PetalInnerRadius, PetalOuterRadius, startAngle, endAngle),
                Fill = SurfaceBrush,
                Stroke = BorderBrushColor,
                StrokeThickness = 1.5,
                StrokeLineJoin = PenLineJoin.Round,
                Cursor = System.Windows.Input.Cursors.Hand
            };

            petalPath.MouseEnter += (_, _) => SetSelectedIndex(index);
            petalPath.MouseLeave += (_, _) =>
            {
                if (_selectedIndex == index)
                {
                    SetSelectedIndex(-1);
                }
            };
            petalPath.MouseLeftButtonDown += (_, _) => CloseMenu();

            _petalPaths[i] = petalPath;
            MenuCanvas.Children.Add(petalPath);

            var labelRadius = (PetalInnerRadius + PetalOuterRadius) / 2.0;
            var labelPoint = PolarToCartesian(labelRadius, midAngle);

            var label = new TextBlock
            {
                Text = (i + 1).ToString(),
                Foreground = TextBrush,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                IsHitTestVisible = false,
                TextAlignment = TextAlignment.Center,
                Width = 28,
                Height = 20
            };

            Canvas.SetLeft(label, labelPoint.X - (label.Width / 2.0));
            Canvas.SetTop(label, labelPoint.Y - (label.Height / 2.0));

            _petalLabels[i] = label;
            MenuCanvas.Children.Add(label);
        }

        // Simple center circle
        var centerCircle = new Ellipse
        {
            Width = CenterCircleRadius * 2.0,
            Height = CenterCircleRadius * 2.0,
            Fill = SurfaceBrush,
            Stroke = BorderBrushColor,
            StrokeThickness = 2.0,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        centerCircle.MouseLeftButtonDown += (_, _) => CloseMenu();

        Canvas.SetLeft(centerCircle, Center - CenterCircleRadius);
        Canvas.SetTop(centerCircle, Center - CenterCircleRadius);
        MenuCanvas.Children.Add(centerCircle);
    }

    private static Geometry CreateAnnularSectorGeometry(
        double innerRadius,
        double outerRadius,
        double startAngleDeg,
        double endAngleDeg)
    {
        var outerStart = PolarToCartesian(outerRadius, startAngleDeg);
        var outerEnd = PolarToCartesian(outerRadius, endAngleDeg);
        var innerEnd = PolarToCartesian(innerRadius, endAngleDeg);
        var innerStart = PolarToCartesian(innerRadius, startAngleDeg);

        var isLargeArc = (endAngleDeg - startAngleDeg) > 180.0;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(outerStart, isFilled: true, isClosed: true);
            ctx.ArcTo(
                outerEnd,
                new System.Windows.Size(outerRadius, outerRadius),
                0,
                isLargeArc,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
            ctx.LineTo(innerEnd, isStroked: true, isSmoothJoin: false);
            ctx.ArcTo(
                innerStart,
                new System.Windows.Size(innerRadius, innerRadius),
                0,
                isLargeArc,
                SweepDirection.Counterclockwise,
                isStroked: true,
                isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    private static System.Windows.Point PolarToCartesian(double radius, double angleDeg)
    {
        var rad = angleDeg * Math.PI / 180.0;
        return new System.Windows.Point(
            Center + (radius * Math.Cos(rad)),
            Center + (radius * Math.Sin(rad)));
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

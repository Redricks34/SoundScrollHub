using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SoundScrollHub.Settings;

namespace SoundScrollHub.UI;

public partial class ConfigWindow : Window
{
    private sealed record ActionDefinition(string Id, string Title, string Description, string IconName);

    private static readonly ActionDefinition[] AvailableActions =
    {
        new("mixer", "Микшер громкости", "Громкость приложений Windows", "mixer"),
        new("settings", "Настройки", "Позиция, автозапуск, шаг, темы", "settings"),
        new("exit", "Закрыть меню", "Быстрый выход из колеса", "exit")
    };

    private const string DragActionFormat = "SoundScrollHub.ActionId";
    private const string DragSlotFormat = "SoundScrollHub.SourceSlotIndex";
    private const double CanvasSize = 280.0;
    private const double Center = CanvasSize / 2.0;

    private static readonly SolidColorBrush CardBg = FreezeBrush(0x1A, 0x1D, 0x27);
    private static readonly SolidColorBrush CardHoverBg = FreezeBrush(0x22, 0x26, 0x34);
    private static readonly SolidColorBrush CardBorder = FreezeBrush(0x26, 0x2B, 0x3A);
    private static readonly SolidColorBrush AccentBrush = FreezeBrush(0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush MutedBrush = FreezeBrush(0x9A, 0xA1, 0xB2);
    private static readonly SolidColorBrush IconWellBg = FreezeBrush(0x10, 0x12, 0x18);

    private readonly SettingsService _settings;
    private readonly ThemeManager _theme;
    private readonly IconProvider _icons;

    // Non-destructive drop highlight overlay (never clears WheelPreviewCanvas mid-drag!)
    private Path? _dropHighlightPath;
    private TextBlock? _centerPreviewLabel;

    private int _selectedSlotIndex = -1;
    private int _dragHoverSlotIndex = -1;
    private bool _isSyncingControls;
    private bool _allowRealClose;

    private System.Windows.Point _dragStartPoint;
    private string? _pendingDragActionId;
    private int _pendingDragSourceSlot = -1;

    public ConfigWindow(SettingsService settings, ThemeManager theme, IconProvider icons)
    {
        _settings = settings;
        _theme = theme;
        _icons = icons;

        InitializeComponent();

        _settings.SettingsChanged += OnSettingsChanged;
        _theme.ThemeReloaded += OnThemeReloaded;

        SyncControlsFromSettings();
        RebuildDraggableActionCards();
        RebuildThemeCards();
        RenderWheelPreview();
    }

    public void ShowAndActivate()
    {
        SyncControlsFromSettings();
        RebuildDraggableActionCards();
        RebuildThemeCards();
        RenderWheelPreview();

        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    public void ForceClose()
    {
        _allowRealClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _settings.SettingsChanged -= OnSettingsChanged;
        _theme.ThemeReloaded -= OnThemeReloaded;
        base.OnClosing(e);
    }

    private void OnSettingsChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible)
            {
                return;
            }

            SyncControlsFromSettings();
            RebuildDraggableActionCards();
            RebuildThemeCards();
            RenderWheelPreview();
        });
    }

    private void OnThemeReloaded()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible)
            {
                return;
            }

            SyncControlsFromSettings();
            RebuildDraggableActionCards();
            RebuildThemeCards();
            RenderWheelPreview();
        });
    }

    private void SyncControlsFromSettings()
    {
        _isSyncingControls = true;
        try
        {
            var cur = _settings.Current;

            TriggerSingleRadio.IsChecked = cur.OpenTriggerMode == OpenTriggerMode.SinglePress;
            TriggerDoubleRadio.IsChecked = cur.OpenTriggerMode == OpenTriggerMode.DoublePress;
            TriggerHoldRadio.IsChecked = cur.OpenTriggerMode == OpenTriggerMode.Hold;
            UpdateTriggerHint(cur.OpenTriggerMode);

            ActiveThemeBadgeText.Text = _theme.ActiveThemeName;

            VolumeStepSlider.Value = Math.Clamp(cur.VolumeStepPercent, 1, 100);
            VolumeStepValueText.Text = $"±{cur.VolumeStepPercent}%";

            OpenAnimCheck.IsChecked = cur.OpenCloseAnimationEnabled;
            PopAnimCheck.IsChecked = cur.PetalHoverPopAnimationEnabled;
        }
        finally
        {
            _isSyncingControls = false;
        }
    }

    private void UpdateTriggerHint(OpenTriggerMode mode)
    {
        TriggerModeHintText.Text = mode switch
        {
            OpenTriggerMode.SinglePress => "Мгновенное открытие с одного нажатия крутилки",
            OpenTriggerMode.DoublePress => "1 клик = системный Mute Windows • 2 быстрых клика = колесо",
            OpenTriggerMode.Hold => "Короткий клик = системный Mute • зажатие (350 мс) = колесо",
            _ => string.Empty
        };
    }

    private void RebuildThemeCards()
    {
        ThemeCardsPanel.Children.Clear();
        var packs = _theme.GetAvailableThemePacks();

        foreach (var pack in packs)
        {
            var isActive = string.Equals(pack.Name, _theme.ActiveThemeName, StringComparison.OrdinalIgnoreCase);

            var card = new Border
            {
                Background = isActive ? FreezeBrush(0x21, 0x25, 0x35) : CardBg,
                BorderBrush = isActive ? AccentBrush : CardBorder,
                BorderThickness = new Thickness(isActive ? 1.5 : 1.0),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = System.Windows.Input.Cursors.Hand
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Pack thumbnail or unreplaceable Default badge
            FrameworkElement thumbContent;
            if (pack.IsBuiltIn)
            {
                thumbContent = IconProvider.CreateDefaultThemeBadge(
                    isActive ? AccentBrush : _theme.TextBrush,
                    22.0);
            }
            else if (pack.PackIcon != null)
            {
                var img = new System.Windows.Controls.Image
                {
                    Source = pack.PackIcon,
                    Width = 34,
                    Height = 34,
                    Stretch = Stretch.UniformToFill
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                thumbContent = img;
            }
            else
            {
                thumbContent = new TextBlock
                {
                    Text = pack.Name.Substring(0, Math.Min(2, pack.Name.Length)).ToUpperInvariant(),
                    Foreground = _theme.TextBrush,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            var thumbBox = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(7),
                Background = IconWellBg,
                BorderBrush = CardBorder,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Child = thumbContent
            };
            Grid.SetColumn(thumbBox, 0);
            grid.Children.Add(thumbBox);

            var infoStack = new StackPanel
            {
                Margin = new Thickness(10, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            infoStack.Children.Add(new TextBlock
            {
                Text = pack.Name,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextBrush
            });
            infoStack.Children.Add(new TextBlock
            {
                Text = pack.IsBuiltIn ? "Встроенная плоская тема" : "Пользовательская тема из themes/",
                FontSize = 11,
                Foreground = MutedBrush
            });
            Grid.SetColumn(infoStack, 1);
            grid.Children.Add(infoStack);

            if (isActive)
            {
                var activePill = new Border
                {
                    Background = FreezeBrush(0x2B, 0xF5, 0x9E, 0x0B),
                    BorderBrush = FreezeBrush(0x66, 0xF5, 0x9E, 0x0B),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(8, 3, 8, 3),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "Активна",
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        Foreground = AccentBrush
                    }
                };
                Grid.SetColumn(activePill, 2);
                grid.Children.Add(activePill);
            }

            card.Child = grid;

            var packName = pack.Name;
            card.MouseEnter += (_, _) =>
            {
                if (!isActive)
                {
                    card.Background = CardHoverBg;
                    card.BorderBrush = FreezeBrush(0x45, 0x4D, 0x66);
                }
            };
            card.MouseLeave += (_, _) =>
            {
                if (!isActive)
                {
                    card.Background = CardBg;
                    card.BorderBrush = CardBorder;
                }
            };
            card.MouseLeftButtonDown += (_, _) =>
            {
                _theme.ApplyTheme(packName);
                _settings.Current.ActiveTheme = _theme.ActiveThemeName;
                ActiveThemeBadgeText.Text = _theme.ActiveThemeName;
                _settings.Save();
                RebuildThemeCards();
                RebuildDraggableActionCards();
                RenderWheelPreview();
            };

            ThemeCardsPanel.Children.Add(card);
        }
    }

    private void RebuildDraggableActionCards()
    {
        DraggableActionsPanel.Children.Clear();
        var slots = _settings.Current.MainMenuSlots;

        foreach (var def in AvailableActions)
        {
            var assignedIndex = Array.FindIndex(slots, s => string.Equals(s, def.Id, StringComparison.OrdinalIgnoreCase));
            var badgeText = assignedIndex >= 0 ? $"#{assignedIndex + 1}" : "—";

            var card = new Border
            {
                Background = CardBg,
                BorderBrush = CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = System.Windows.Input.Cursors.SizeAll
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var grip = new TextBlock
            {
                Text = "⋮⋮",
                FontSize = 12,
                Foreground = FreezeBrush(0x55, 0x5D, 0x73),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(grip, 0);
            grid.Children.Add(grip);

            var iconBox = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(7),
                Background = IconWellBg,
                BorderBrush = CardBorder,
                BorderThickness = new Thickness(1),
                Child = _icons.GetIcon(def.IconName, _theme.TextBrush, 19.0)
            };
            Grid.SetColumn(iconBox, 1);
            grid.Children.Add(iconBox);

            var textStack = new StackPanel
            {
                Margin = new Thickness(10, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            textStack.Children.Add(new TextBlock
            {
                Text = def.Title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextBrush
            });
            textStack.Children.Add(new TextBlock
            {
                Text = def.Description,
                FontSize = 11,
                Foreground = MutedBrush,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(textStack, 2);
            grid.Children.Add(textStack);

            var badge = new Border
            {
                Background = assignedIndex >= 0
                    ? FreezeBrush(0x2B, 0xF5, 0x9E, 0x0B)
                    : FreezeBrush(0x25, 0x2A, 0x38),
                BorderBrush = assignedIndex >= 0
                    ? FreezeBrush(0x66, 0xF5, 0x9E, 0x0B)
                    : CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = badgeText,
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = assignedIndex >= 0 ? AccentBrush : MutedBrush
                }
            };
            Grid.SetColumn(badge, 3);
            grid.Children.Add(badge);

            card.Child = grid;

            var actionId = def.Id;
            card.MouseEnter += (_, _) =>
            {
                card.Background = CardHoverBg;
                card.BorderBrush = AccentBrush;
            };
            card.MouseLeave += (_, _) =>
            {
                card.Background = CardBg;
                card.BorderBrush = CardBorder;
            };

            card.PreviewMouseLeftButtonDown += (_, e) =>
            {
                _dragStartPoint = e.GetPosition(this);
                _pendingDragActionId = actionId;
                _pendingDragSourceSlot = -1;
            };

            card.PreviewMouseLeftButtonUp += (_, _) =>
            {
                if (_pendingDragActionId == actionId && _selectedSlotIndex >= 0 && _selectedSlotIndex < 8)
                {
                    _pendingDragActionId = null;
                    AssignActionToSlot(actionId, _selectedSlotIndex, sourceSlot: -1);
                }
            };

            card.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || _pendingDragActionId != actionId)
                {
                    return;
                }

                var pos = e.GetPosition(this);
                if (Math.Abs(pos.X - _dragStartPoint.X) > 4 || Math.Abs(pos.Y - _dragStartPoint.Y) > 4)
                {
                    var data = new System.Windows.DataObject();
                    data.SetData(DragActionFormat, actionId);
                    _pendingDragActionId = null;
                    DragDrop.DoDragDrop(card, data, System.Windows.DragDropEffects.Move);
                    ClearDropHighlight();
                }
            };

            DraggableActionsPanel.Children.Add(card);
        }
    }

    /// <summary>
    /// Computes which of the 8 radial petals (0..7) a canvas point lies over using polar coordinates.
    /// Works identically for vector themes and custom drawn PNG petal themes.
    /// </summary>
    private int HitTestPetalIndex(System.Windows.Point pos)
    {
        var dx = pos.X - Center;
        var dy = pos.Y - Center;
        var dist = Math.Sqrt((dx * dx) + (dy * dy));

        var cfg = _theme.Config;
        if (dist < cfg.CenterCircleRadius * 0.7 || dist > cfg.PetalOuterRadius + 24.0)
        {
            return -1;
        }

        var angle = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        var shifted = ((angle + 90.0 + 22.5) % 360.0 + 360.0) % 360.0;
        return (int)(shifted / 45.0) % 8;
    }

    private void WheelPreviewCanvas_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DragActionFormat))
        {
            e.Effects = System.Windows.DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var pos = e.GetPosition(WheelPreviewCanvas);
        var hovered = HitTestPetalIndex(pos);
        e.Effects = hovered >= 0 ? System.Windows.DragDropEffects.Move : System.Windows.DragDropEffects.None;

        if (hovered != _dragHoverSlotIndex)
        {
            _dragHoverSlotIndex = hovered;
            UpdateDropHighlightVisual();
        }

        e.Handled = true;
    }

    private void WheelPreviewCanvas_DragLeave(object sender, System.Windows.DragEventArgs e)
    {
        ClearDropHighlight();
    }

    private void WheelPreviewCanvas_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DragActionFormat) &&
            e.Data.GetData(DragActionFormat) is string droppedAction)
        {
            var pos = e.GetPosition(WheelPreviewCanvas);
            var targetSlot = HitTestPetalIndex(pos);
            if (targetSlot >= 0)
            {
                var sourceSlot = e.Data.GetDataPresent(DragSlotFormat)
                    ? (int)e.Data.GetData(DragSlotFormat)
                    : -1;
                AssignActionToSlot(droppedAction, targetSlot, sourceSlot);
            }
        }

        ClearDropHighlight();
        e.Handled = true;
    }

    private void ClearDropHighlight()
    {
        _dragHoverSlotIndex = -1;
        UpdateDropHighlightVisual();
    }

    private void UpdateDropHighlightVisual()
    {
        if (_dropHighlightPath == null)
        {
            return;
        }

        if (_dragHoverSlotIndex < 0)
        {
            _dropHighlightPath.Visibility = Visibility.Collapsed;
            if (_centerPreviewLabel != null)
            {
                var slots = _settings.Current.MainMenuSlots;
                _centerPreviewLabel.Text = _selectedSlotIndex >= 0
                    ? GetActionShortTitle(slots[_selectedSlotIndex], _selectedSlotIndex)
                    : _theme.ActiveThemeName;
            }
            return;
        }

        var cfg = _theme.Config;
        var sectorAngle = 360.0 / 8.0;
        var sweepAngle = sectorAngle - cfg.PetalGapDegrees;
        var midAngle = -90.0 + (_dragHoverSlotIndex * sectorAngle);
        var startAngle = midAngle - (sweepAngle / 2.0);
        var endAngle = midAngle + (sweepAngle / 2.0);

        _dropHighlightPath.Data = RadialGeometry.CreateAnnularSector(
            Center,
            cfg.PetalInnerRadius,
            cfg.PetalOuterRadius,
            startAngle,
            endAngle);
        _dropHighlightPath.Visibility = Visibility.Visible;

        if (_centerPreviewLabel != null)
        {
            _centerPreviewLabel.Text = $"Слот #{_dragHoverSlotIndex + 1}";
        }
    }

    private void RenderWheelPreview()
    {
        WheelPreviewCanvas.Children.Clear();

        var cfg = _theme.Config;
        var slots = _settings.Current.MainMenuSlots;
        const int petalCount = 8;
        var sectorAngle = 360.0 / petalCount;
        var sweepAngle = sectorAngle - cfg.PetalGapDegrees;

        for (var i = 0; i < petalCount; i++)
        {
            var slotIndex = i;
            var actionId = slots[slotIndex] ?? string.Empty;
            var isEmpty = string.IsNullOrEmpty(actionId);
            var isSelected = slotIndex == _selectedSlotIndex;

            var midAngle = -90.0 + (i * sectorAngle);
            var startAngle = midAngle - (sweepAngle / 2.0);
            var endAngle = midAngle + (sweepAngle / 2.0);

            var rad = midAngle * Math.PI / 180.0;
            var popOffset = isSelected ? Math.Min(7.0, cfg.SelectedPopOutDistance) : 0.0;
            var petalContainer = new Canvas
            {
                Width = CanvasSize,
                Height = CanvasSize,
                Background = System.Windows.Media.Brushes.Transparent,
                RenderTransform = new TranslateTransform(Math.Cos(rad) * popOffset, Math.Sin(rad) * popOffset)
            };
            System.Windows.Controls.Panel.SetZIndex(petalContainer, isSelected ? 2 : 0);

            var fill = isSelected ? _theme.ActiveSurfaceBrush : (isEmpty ? _theme.DimSurfaceBrush : _theme.SurfaceBrush);
            var stroke = isSelected ? _theme.ActiveBorderBrush : (isEmpty ? _theme.DimBorderBrush : _theme.BorderBrush);
            var fg = isSelected ? _theme.ActiveTextBrush : (isEmpty ? _theme.MutedTextBrush : _theme.TextBrush);
            var thickness = isSelected ? cfg.ActiveBorderThickness : (isEmpty ? Math.Max(0.75, cfg.BorderThickness - 0.25) : cfg.BorderThickness);

            var customPetal = _theme.GetCustomPetalImage(slotIndex, isSelected, out var shouldRotate);
            if (customPetal != null)
            {
                var customImg = new System.Windows.Controls.Image
                {
                    Source = customPetal,
                    Width = CanvasSize,
                    Height = CanvasSize,
                    Stretch = Stretch.Uniform,
                    Opacity = isEmpty && !isSelected ? 0.55 : 1.0,
                    IsHitTestVisible = false,
                    RenderTransform = new RotateTransform(shouldRotate ? (midAngle + 90.0) : 0.0, Center, Center)
                };
                RenderOptions.SetBitmapScalingMode(customImg, BitmapScalingMode.HighQuality);
                petalContainer.Children.Add(customImg);
            }

            var petalPath = new Path
            {
                Data = RadialGeometry.CreateAnnularSector(
                    Center,
                    cfg.PetalInnerRadius,
                    cfg.PetalOuterRadius,
                    startAngle,
                    endAngle),
                Fill = customPetal != null ? FreezeBrush(0x01, 0x00, 0x00, 0x00) : fill,
                Stroke = customPetal != null ? System.Windows.Media.Brushes.Transparent : stroke,
                StrokeThickness = customPetal != null ? 0 : thickness,
                StrokeLineJoin = PenLineJoin.Round,
                Cursor = isEmpty ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.SizeAll
            };

            petalPath.MouseLeftButtonDown += (_, e) =>
            {
                _selectedSlotIndex = slotIndex;
                UpdateSelectedSlotBar();
                RenderWheelPreview();

                if (!string.IsNullOrEmpty(slots[slotIndex]))
                {
                    _dragStartPoint = e.GetPosition(this);
                    _pendingDragActionId = slots[slotIndex];
                    _pendingDragSourceSlot = slotIndex;
                }
            };

            petalPath.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed ||
                    _pendingDragSourceSlot != slotIndex ||
                    string.IsNullOrEmpty(_pendingDragActionId))
                {
                    return;
                }

                var pos = e.GetPosition(this);
                if (Math.Abs(pos.X - _dragStartPoint.X) > 4 || Math.Abs(pos.Y - _dragStartPoint.Y) > 4)
                {
                    var data = new System.Windows.DataObject();
                    data.SetData(DragActionFormat, _pendingDragActionId);
                    data.SetData(DragSlotFormat, slotIndex);
                    _pendingDragActionId = null;
                    _pendingDragSourceSlot = -1;
                    DragDrop.DoDragDrop(WheelPreviewCanvas, data, System.Windows.DragDropEffects.Move);
                    ClearDropHighlight();
                }
            };

            petalContainer.Children.Add(petalPath);

            var contentCenter = RadialGeometry.PolarToCartesian(
                Center,
                (cfg.PetalInnerRadius + cfg.PetalOuterRadius) / 2.0,
                midAngle);

            if (!isEmpty)
            {
                var icon = _icons.GetIcon(actionId, fg, 22.0);
                icon.Width = 22.0;
                icon.Height = 22.0;
                Canvas.SetLeft(icon, contentCenter.X - 11.0);
                Canvas.SetTop(icon, contentCenter.Y - 11.0);
                petalContainer.Children.Add(icon);
            }
            else
            {
                var num = new TextBlock
                {
                    Text = (slotIndex + 1).ToString(),
                    Foreground = fg,
                    FontFamily = _theme.UiFont,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center,
                    Width = 24,
                    Height = 18,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(num, contentCenter.X - 12.0);
                Canvas.SetTop(num, contentCenter.Y - 9.0);
                petalContainer.Children.Add(num);
            }

            WheelPreviewCanvas.Children.Add(petalContainer);
        }

        // Persistent non-destructive green drop highlight overlay (ZIndex = 4)
        var confirmColor = _theme.ConfirmBrush.Color;
        _dropHighlightPath = new Path
        {
            Fill = FreezeBrush(0x88, confirmColor.R, confirmColor.G, confirmColor.B),
            Stroke = _theme.ConfirmBrush,
            StrokeThickness = 2.5,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        System.Windows.Controls.Panel.SetZIndex(_dropHighlightPath, 4);
        WheelPreviewCanvas.Children.Add(_dropHighlightPath);

        // Center circle (uses CustomCenterImage when active theme provides center.png)
        var centerR = cfg.CenterCircleRadius;
        var diameter = centerR * 2.0;
        var centerContainer = new Canvas
        {
            Width = CanvasSize,
            Height = CanvasSize,
            IsHitTestVisible = false
        };
        System.Windows.Controls.Panel.SetZIndex(centerContainer, 5);

        if (_theme.CustomCenterImage != null)
        {
            var centerImg = new System.Windows.Controls.Image
            {
                Source = _theme.CustomCenterImage,
                Width = diameter,
                Height = diameter,
                Stretch = Stretch.Uniform
            };
            RenderOptions.SetBitmapScalingMode(centerImg, BitmapScalingMode.HighQuality);
            Canvas.SetLeft(centerImg, Center - centerR);
            Canvas.SetTop(centerImg, Center - centerR);
            centerContainer.Children.Add(centerImg);
        }
        else
        {
            var centerCircle = new Ellipse
            {
                Width = diameter,
                Height = diameter,
                Fill = _theme.SurfaceBrush,
                Stroke = _theme.BorderBrush,
                StrokeThickness = cfg.ActiveBorderThickness
            };
            Canvas.SetLeft(centerCircle, Center - centerR);
            Canvas.SetTop(centerCircle, Center - centerR);
            centerContainer.Children.Add(centerCircle);
        }

        var centerGrid = new Grid { Width = diameter, Height = diameter };
        Canvas.SetLeft(centerGrid, Center - centerR);
        Canvas.SetTop(centerGrid, Center - centerR);

        _centerPreviewLabel = new TextBlock
        {
            Text = _selectedSlotIndex >= 0
                ? GetActionShortTitle(slots[_selectedSlotIndex], _selectedSlotIndex)
                : _theme.ActiveThemeName,
            Foreground = _theme.TextBrush,
            FontFamily = _theme.UiFont,
            FontSize = cfg.CenterTitleFontSize,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = diameter - 14
        };
        centerGrid.Children.Add(_centerPreviewLabel);
        centerContainer.Children.Add(centerGrid);
        WheelPreviewCanvas.Children.Add(centerContainer);

        UpdateSelectedSlotBar();
        UpdateDropHighlightVisual();
    }

    private void AssignActionToSlot(string actionId, int targetSlot, int sourceSlot)
    {
        var slots = _settings.Current.MainMenuSlots;
        if (targetSlot < 0 || targetSlot >= slots.Length || sourceSlot == targetSlot)
        {
            return;
        }

        var existingSlot = sourceSlot >= 0
            ? sourceSlot
            : Array.FindIndex(slots, s => string.Equals(s, actionId, StringComparison.OrdinalIgnoreCase));

        var previousTargetAction = slots[targetSlot];

        if (existingSlot >= 0 && existingSlot != targetSlot)
        {
            slots[existingSlot] = previousTargetAction;
        }

        slots[targetSlot] = actionId;
        _selectedSlotIndex = targetSlot;

        _settings.Save();
        RebuildDraggableActionCards();
        RenderWheelPreview();
    }

    private void UpdateSelectedSlotBar()
    {
        if (_selectedSlotIndex < 0 || _selectedSlotIndex >= 8)
        {
            SelectedSlotHeaderText.Text = "Выбери лепесток или перетащи кнопку";
            SelectedSlotHintText.Text = "Работает и перетаскивание, и клик по лепестку + клик справа";
            ClearSlotBtn.IsEnabled = false;
            return;
        }

        var actionId = _settings.Current.MainMenuSlots[_selectedSlotIndex];
        SelectedSlotHeaderText.Text = $"Лепесток #{_selectedSlotIndex + 1} — {GetActionTitle(actionId, _selectedSlotIndex)}";
        SelectedSlotHintText.Text = string.IsNullOrEmpty(actionId)
            ? "Перетащи кнопку справа сюда или просто кликни по ней"
            : "Перетащи этот лепесток на другой слот или нажми «Очистить»";
        ClearSlotBtn.IsEnabled = !string.IsNullOrEmpty(actionId);
    }

    private static string GetActionTitle(string? actionId, int slotIndex)
    {
        if (string.IsNullOrWhiteSpace(actionId))
        {
            return "Пустой слот";
        }

        var found = Array.Find(AvailableActions, a => string.Equals(a.Id, actionId, StringComparison.OrdinalIgnoreCase));
        return found?.Title ?? actionId;
    }

    private static string GetActionShortTitle(string? actionId, int slotIndex)
    {
        return actionId switch
        {
            "mixer" => "Микшер",
            "settings" => "Настройки",
            "exit" => "Закрыть",
            _ => $"Слот {slotIndex + 1}"
        };
    }

    private void MainTab_Changed(object sender, RoutedEventArgs e)
    {
        if (LayoutTabPanel == null || ThemesTabPanel == null || SettingsTabPanel == null)
        {
            return;
        }

        LayoutTabPanel.Visibility = TabLayoutRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ThemesTabPanel.Visibility = TabThemesRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsTabPanel.Visibility = TabSettingsRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Hide();

    private void ClearSlotBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedSlotIndex < 0 || _selectedSlotIndex >= 8)
        {
            return;
        }

        _settings.Current.MainMenuSlots[_selectedSlotIndex] = string.Empty;
        _settings.Save();
        RebuildDraggableActionCards();
        RenderWheelPreview();
    }

    private void ResetLayoutBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.Current.MainMenuSlots = AppSettings.CreateDefaultMainMenuSlots();
        _selectedSlotIndex = -1;
        _settings.Save();
        RebuildDraggableActionCards();
        RenderWheelPreview();
    }

    private void TriggerModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_isSyncingControls)
        {
            return;
        }

        var mode = TriggerDoubleRadio.IsChecked == true
            ? OpenTriggerMode.DoublePress
            : TriggerHoldRadio.IsChecked == true
                ? OpenTriggerMode.Hold
                : OpenTriggerMode.SinglePress;

        UpdateTriggerHint(mode);
        _settings.Current.OpenTriggerMode = mode;
        _settings.Save();
    }

    private void VolumeStepSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var step = (int)Math.Round(e.NewValue);
        if (VolumeStepValueText != null)
        {
            VolumeStepValueText.Text = $"±{step}%";
        }

        if (_isSyncingControls)
        {
            return;
        }

        _settings.Current.VolumeStepPercent = Math.Clamp(step, 1, 100);
        _settings.Save();
    }

    private void VolumePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && int.TryParse(btn.Tag?.ToString(), out var preset))
        {
            VolumeStepSlider.Value = Math.Clamp(preset, 1, 100);
        }
    }

    private void AnimCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isSyncingControls)
        {
            return;
        }

        _settings.Current.OpenCloseAnimationEnabled = OpenAnimCheck.IsChecked == true;
        _settings.Current.PetalHoverPopAnimationEnabled = PopAnimCheck.IsChecked == true;
        _settings.Save();
    }

    private void OpenThemesBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _theme.ThemesRootDirectory,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore explorer launch errors.
        }
    }

    private void ReloadThemeBtn_Click(object sender, RoutedEventArgs e)
    {
        _theme.Reload();
        SyncControlsFromSettings();
        RebuildThemeCards();
        RebuildDraggableActionCards();
        RenderWheelPreview();
    }

    private static SolidColorBrush FreezeBrush(byte r, byte g, byte b) => FreezeBrush(0xFF, r, g, b);

    private static SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

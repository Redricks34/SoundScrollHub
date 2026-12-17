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
        new("mixer", "Микшер громкости", "Громкость приложений из микшера Windows", "mixer"),
        new("settings", "Настройки", "Позиция, автозапуск, шаг, темы и анимации", "settings"),
        new("exit", "Закрыть меню", "Быстрое закрытие радиального колеса", "exit")
    };

    private const string DragActionFormat = "SoundScrollHub.ActionId";
    private const string DragSlotFormat = "SoundScrollHub.SourceSlotIndex";
    private const double CanvasSize = 280.0;
    private const double Center = CanvasSize / 2.0;

    private readonly SettingsService _settings;
    private readonly ThemeManager _theme;
    private readonly IconProvider _icons;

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
        RenderWheelPreview();
    }

    public void ShowAndActivate()
    {
        SyncControlsFromSettings();
        RebuildDraggableActionCards();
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

            RebuildDraggableActionCards();
            RenderWheelPreview();
        });
    }

    private void SyncControlsFromSettings()
    {
        _isSyncingControls = true;
        try
        {
            var cur = _settings.Current;

            foreach (ComboBoxItem item in TriggerModeCombo.Items)
            {
                if (string.Equals(item.Tag?.ToString(), cur.OpenTriggerMode.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    TriggerModeCombo.SelectedItem = item;
                    break;
                }
            }

            var packs = _theme.GetAvailableThemePacks();
            ThemeCombo.Items.Clear();
            foreach (var pack in packs)
            {
                ThemeCombo.Items.Add(pack.Name);
            }
            ThemeCombo.SelectedItem = _theme.ActiveThemeName;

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

    private void RebuildDraggableActionCards()
    {
        DraggableActionsPanel.Children.Clear();
        var slots = _settings.Current.MainMenuSlots;

        foreach (var def in AvailableActions)
        {
            var assignedIndex = Array.FindIndex(slots, s => string.Equals(s, def.Id, StringComparison.OrdinalIgnoreCase));
            var badgeText = assignedIndex >= 0 ? $"Лепесток {assignedIndex + 1}" : "Не назначено";

            var card = new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x24)),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x32, 0x32, 0x38)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = System.Windows.Input.Cursors.SizeAll
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconBox = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x14, 0x14, 0x17)),
                Child = _icons.GetIcon(def.IconName, _theme.TextBrush, 18.0)
            };
            Grid.SetColumn(iconBox, 0);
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
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA1, 0xA1, 0xAA)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(textStack, 1);
            grid.Children.Add(textStack);

            var badge = new Border
            {
                Background = assignedIndex >= 0
                    ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x33, 0xF5, 0x9E, 0x0B))
                    : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x27, 0x27, 0x2A)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 3, 7, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = badgeText,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = assignedIndex >= 0
                        ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0x9E, 0x0B))
                        : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA1, 0xA1, 0xAA))
                }
            };
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            card.Child = grid;

            var actionId = def.Id;
            card.MouseEnter += (_, _) =>
                card.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0x9E, 0x0B));
            card.MouseLeave += (_, _) =>
                card.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x32, 0x32, 0x38));

            card.PreviewMouseLeftButtonDown += (_, e) =>
            {
                _dragStartPoint = e.GetPosition(this);
                _pendingDragActionId = actionId;
                _pendingDragSourceSlot = -1;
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
                    _dragHoverSlotIndex = -1;
                    RenderWheelPreview();
                }
            };

            DraggableActionsPanel.Children.Add(card);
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
            var isDropTarget = slotIndex == _dragHoverSlotIndex;

            var midAngle = -90.0 + (i * sectorAngle);
            var startAngle = midAngle - (sweepAngle / 2.0);
            var endAngle = midAngle + (sweepAngle / 2.0);

            SolidColorBrush fill;
            SolidColorBrush stroke;
            SolidColorBrush fg;
            double thickness;

            if (isDropTarget)
            {
                fill = _theme.ConfirmBrush;
                stroke = _theme.ActiveBorderBrush;
                fg = _theme.ActiveTextBrush;
                thickness = 2.4;
            }
            else if (isSelected)
            {
                fill = _theme.ActiveSurfaceBrush;
                stroke = _theme.ActiveBorderBrush;
                fg = _theme.ActiveTextBrush;
                thickness = 2.0;
            }
            else if (isEmpty)
            {
                fill = _theme.DimSurfaceBrush;
                stroke = _theme.DimBorderBrush;
                fg = _theme.MutedTextBrush;
                thickness = 1.25;
            }
            else
            {
                fill = _theme.SurfaceBrush;
                stroke = _theme.BorderBrush;
                fg = _theme.TextBrush;
                thickness = 1.5;
            }

            var petalPath = new Path
            {
                Data = RadialGeometry.CreateAnnularSector(
                    Center,
                    cfg.PetalInnerRadius,
                    cfg.PetalOuterRadius,
                    startAngle,
                    endAngle),
                Fill = fill,
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeLineJoin = PenLineJoin.Round,
                AllowDrop = true,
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
                    DragDrop.DoDragDrop(petalPath, data, System.Windows.DragDropEffects.Move);
                    _dragHoverSlotIndex = -1;
                    RenderWheelPreview();
                }
            };

            petalPath.DragEnter += (_, e) =>
            {
                if (e.Data.GetDataPresent(DragActionFormat))
                {
                    e.Effects = System.Windows.DragDropEffects.Move;
                    if (_dragHoverSlotIndex != slotIndex)
                    {
                        _dragHoverSlotIndex = slotIndex;
                        RenderWheelPreview();
                    }
                }
                else
                {
                    e.Effects = System.Windows.DragDropEffects.None;
                }
                e.Handled = true;
            };

            petalPath.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(DragActionFormat)
                    ? System.Windows.DragDropEffects.Move
                    : System.Windows.DragDropEffects.None;
                e.Handled = true;
            };

            petalPath.Drop += (_, e) =>
            {
                if (e.Data.GetDataPresent(DragActionFormat) &&
                    e.Data.GetData(DragActionFormat) is string droppedAction)
                {
                    var sourceSlot = e.Data.GetDataPresent(DragSlotFormat)
                        ? (int)e.Data.GetData(DragSlotFormat)
                        : -1;
                    AssignActionToSlot(droppedAction, slotIndex, sourceSlot);
                }

                _dragHoverSlotIndex = -1;
                e.Handled = true;
            };

            WheelPreviewCanvas.Children.Add(petalPath);

            // Petal content (icon or slot number)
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
                WheelPreviewCanvas.Children.Add(icon);
            }
            else
            {
                var num = new TextBlock
                {
                    Text = (slotIndex + 1).ToString(),
                    Foreground = fg,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center,
                    Width = 24,
                    Height = 18,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(num, contentCenter.X - 12.0);
                Canvas.SetTop(num, contentCenter.Y - 9.0);
                WheelPreviewCanvas.Children.Add(num);
            }
        }

        // Center circle readout
        var centerR = cfg.CenterCircleRadius;
        var diameter = centerR * 2.0;
        var centerCircle = new Ellipse
        {
            Width = diameter,
            Height = diameter,
            Fill = _theme.SurfaceBrush,
            Stroke = _theme.BorderBrush,
            StrokeThickness = 2.0,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(centerCircle, Center - centerR);
        Canvas.SetTop(centerCircle, Center - centerR);
        WheelPreviewCanvas.Children.Add(centerCircle);

        var centerGrid = new Grid
        {
            Width = diameter,
            Height = diameter,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(centerGrid, Center - centerR);
        Canvas.SetTop(centerGrid, Center - centerR);

        var centerLabel = _dragHoverSlotIndex >= 0
            ? $"Слот {_dragHoverSlotIndex + 1}"
            : _selectedSlotIndex >= 0
                ? GetActionTitle(slots[_selectedSlotIndex], _selectedSlotIndex)
                : "Превью";

        centerGrid.Children.Add(new TextBlock
        {
            Text = centerLabel,
            Foreground = _theme.TextBrush,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = diameter - 12
        });

        WheelPreviewCanvas.Children.Add(centerGrid);
        UpdateSelectedSlotBar();
    }

    private void AssignActionToSlot(string actionId, int targetSlot, int sourceSlot)
    {
        var slots = _settings.Current.MainMenuSlots;
        if (targetSlot < 0 || targetSlot >= slots.Length)
        {
            return;
        }

        if (sourceSlot == targetSlot)
        {
            return;
        }

        var existingSlot = sourceSlot >= 0
            ? sourceSlot
            : Array.FindIndex(slots, s => string.Equals(s, actionId, StringComparison.OrdinalIgnoreCase));

        var previousTargetAction = slots[targetSlot];

        // Move or swap cleanly so built-in modules never duplicate unexpectedly.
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
            SelectedSlotText.Text = "Выбери лепесток";
            ClearSlotBtn.IsEnabled = false;
            return;
        }

        var actionId = _settings.Current.MainMenuSlots[_selectedSlotIndex];
        SelectedSlotText.Text = $"Лепесток {_selectedSlotIndex + 1}: {GetActionTitle(actionId, _selectedSlotIndex)}";
        ClearSlotBtn.IsEnabled = !string.IsNullOrEmpty(actionId);
    }

    private static string GetActionTitle(string? actionId, int slotIndex)
    {
        if (string.IsNullOrWhiteSpace(actionId))
        {
            return $"Пусто ({slotIndex + 1})";
        }

        var found = Array.Find(AvailableActions, a => string.Equals(a.Id, actionId, StringComparison.OrdinalIgnoreCase));
        return found?.Title ?? actionId;
    }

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

    private void TriggerModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingControls || TriggerModeCombo.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        if (Enum.TryParse<OpenTriggerMode>(item.Tag?.ToString(), out var mode))
        {
            _settings.Current.OpenTriggerMode = mode;
            _settings.Save();
        }
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingControls || ThemeCombo.SelectedItem is not string themeName)
        {
            return;
        }

        _theme.ApplyTheme(themeName);
        _settings.Current.ActiveTheme = _theme.ActiveThemeName;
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
}

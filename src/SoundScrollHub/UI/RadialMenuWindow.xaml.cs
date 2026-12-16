using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SoundScrollHub.Audio;
using SoundScrollHub.Native;

namespace SoundScrollHub.UI;

public partial class RadialMenuWindow : Window
{
    private enum MenuViewMode
    {
        MainMenu,
        MixerApps,
        AppVolumeAdjust
    }

    private enum PageScrollDirection
    {
        None,
        Forward,
        Backward
    }

    private const int PetalCount = 8;
    private const int ExitDoorPetalIndex = 4;   // Cell 5 (1-based) in MainMenu
    private const int PageScrollPetalIndex = 4; // Cell 5 (1-based) in MixerApps
    private const int BackPetalIndex = 5;       // Cell 6 (1-based) in MixerApps
    private static readonly int[] AppSlotPetalIndices = { 0, 1, 2, 3, 6, 7 }; // Cells 1,2,3,4,7,8

    private const double CanvasSize = 280.0;
    private const double Center = CanvasSize / 2.0;

    private const double CenterCircleRadius = 38.0;
    private const double PetalInnerRadius = 48.0;
    private const double PetalOuterRadius = 126.0;
    private const double PetalGapDegrees = 4.5;

    private const double DialOuterRadius = 96.0;
    private const double DialRingRadius = 80.0;
    private const double DialRingThickness = 14.0;
    private const float VolumeStep = 0.01f; // 1% per knob detent

    // Flat, minimalist high-contrast palette (zero gradients) visible on any background.
    private static readonly SolidColorBrush SurfaceBrush = CreateFrozenBrush(0xEB, 0x18, 0x18, 0x1B);
    private static readonly SolidColorBrush DimSurfaceBrush = CreateFrozenBrush(0xB8, 0x18, 0x18, 0x1B);
    private static readonly SolidColorBrush BorderBrushColor = CreateFrozenBrush(0xFF, 0xF4, 0xF4, 0xF5);
    private static readonly SolidColorBrush DimBorderBrush = CreateFrozenBrush(0xFF, 0x71, 0x71, 0x7A);
    private static readonly SolidColorBrush TextBrush = CreateFrozenBrush(0xFF, 0xF4, 0xF4, 0xF5);
    private static readonly SolidColorBrush MutedTextBrush = CreateFrozenBrush(0xFF, 0xA1, 0xA1, 0xAA);

    private static readonly SolidColorBrush ActiveSurfaceBrush = CreateFrozenBrush(0xFF, 0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush ActiveBorderBrush = CreateFrozenBrush(0xFF, 0x18, 0x18, 0x1B);
    private static readonly SolidColorBrush ActiveTextBrush = CreateFrozenBrush(0xFF, 0x18, 0x18, 0x1B);

    private static readonly SolidColorBrush ArmedBackBrush = CreateFrozenBrush(0xFF, 0xEF, 0x44, 0x44);
    private static readonly SolidColorBrush DialTrackBrush = CreateFrozenBrush(0xFF, 0x2E, 0x2E, 0x33);

    private readonly WindowsAudioMixerService _mixerService = new();
    private readonly DispatcherTimer _backConfirmTimer;

    private MenuViewMode _mode = MenuViewMode.MainMenu;
    private int _selectedIndex = -1;

    // Volume mixer state
    private List<AudioAppEntry> _audioApps = new();
    private bool _isLoadingApps;
    private int _currentPage;
    private PageScrollDirection _pageDirection = PageScrollDirection.None;
    private bool _backArmed;
    private AudioAppEntry? _activeApp;

    public bool IsMenuOpen => IsVisible;

    public RadialMenuWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Win32Helper.ApplyOverlayWindowStyles(this);

        _backConfirmTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        _backConfirmTimer.Tick += (_, _) =>
        {
            DisarmBackConfirmation();
            if (IsVisible && _mode == MenuViewMode.MixerApps)
            {
                RenderCurrentView();
            }
        };

        RenderCurrentView();
    }

    public void ShowAtCursor()
    {
        var (cursorDip, workArea) = Win32Helper.GetCursorAndWorkAreaInDips();

        var targetLeft = cursorDip.X - Center;
        var targetTop = cursorDip.Y - Center;

        targetLeft = Math.Clamp(targetLeft, workArea.Left, workArea.Right - CanvasSize);
        targetTop = Math.Clamp(targetTop, workArea.Top, workArea.Bottom - CanvasSize);

        Left = targetLeft;
        Top = targetTop;

        _mode = MenuViewMode.MainMenu;
        _selectedIndex = -1;
        _activeApp = null;
        _pageDirection = PageScrollDirection.None;
        DisarmBackConfirmation();

        RenderCurrentView();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    public void CloseMenu()
    {
        DisarmBackConfirmation();
        if (IsVisible)
        {
            Hide();
        }
    }

    public void HandleRotate(int delta)
    {
        if (!IsVisible)
        {
            return;
        }

        if (_mode == MenuViewMode.AppVolumeAdjust)
        {
            AdjustActiveAppVolume(delta);
            return;
        }

        var prevIndex = _selectedIndex;
        int nextIndex;

        if (_selectedIndex < 0)
        {
            nextIndex = delta >= 0 ? 0 : PetalCount - 1;
        }
        else
        {
            nextIndex = (_selectedIndex + delta) % PetalCount;
            if (nextIndex < 0)
            {
                nextIndex += PetalCount;
            }
        }

        if (nextIndex != BackPetalIndex)
        {
            DisarmBackConfirmation();
        }

        if (_mode == MenuViewMode.MixerApps)
        {
            var totalPages = GetTotalPages();
            if (nextIndex == PageScrollPetalIndex && totalPages > 1)
            {
                // Continuous automatic page turning when crossing cell 5:
                // from cell 4 (index 3) => next page; from cell 6 (index 5) => previous page.
                if (prevIndex == 3 || delta > 0)
                {
                    _pageDirection = PageScrollDirection.Forward;
                    _currentPage = (_currentPage + 1) % totalPages;
                }
                else if (prevIndex == 5 || delta < 0)
                {
                    _pageDirection = PageScrollDirection.Backward;
                    _currentPage = (_currentPage - 1 + totalPages) % totalPages;
                }
            }
            else
            {
                _pageDirection = PageScrollDirection.None;
            }
        }

        _selectedIndex = nextIndex;
        RenderCurrentView();
    }

    public void HandleConfirmPress()
    {
        if (!IsVisible)
        {
            return;
        }

        switch (_mode)
        {
            case MenuViewMode.MainMenu:
                if (_selectedIndex == 0)
                {
                    EnterMixerAppsMode();
                }
                else if (_selectedIndex == ExitDoorPetalIndex || _selectedIndex < 0)
                {
                    CloseMenu();
                }
                break;

            case MenuViewMode.MixerApps:
                HandleMixerConfirmPress();
                break;

            case MenuViewMode.AppVolumeAdjust:
                // Confirm volume adjustment and return to the mixer app list.
                ReturnToMixerAppsFromDial();
                break;
        }
    }

    public void HandleEscape()
    {
        if (!IsVisible)
        {
            return;
        }

        if (_mode == MenuViewMode.AppVolumeAdjust)
        {
            ReturnToMixerAppsFromDial();
        }
        else
        {
            CloseMenu();
        }
    }

    private void EnterMixerAppsMode()
    {
        _currentPage = 0;
        _pageDirection = PageScrollDirection.None;
        _activeApp = null;
        DisarmBackConfirmation();

        _mode = MenuViewMode.MixerApps;
        _isLoadingApps = true;
        _selectedIndex = _audioApps.Count > 0 ? 0 : BackPetalIndex;
        RenderCurrentView();

        RefreshAudioAppsAsync(keepKey: null);
    }

    private void ReturnToMixerAppsFromDial()
    {
        var previousKey = _activeApp?.Key;
        _activeApp = null;
        _mode = MenuViewMode.MixerApps;
        DisarmBackConfirmation();
        RenderCurrentView();

        RefreshAudioAppsAsync(keepKey: previousKey);
    }

    private void RefreshAudioAppsAsync(string? keepKey)
    {
        _ = Task.Run(() => _mixerService.GetAppSessions()).ContinueWith(t =>
        {
            if (t.IsFaulted || t.IsCanceled)
            {
                return;
            }

            var apps = t.Result;
            Dispatcher.BeginInvoke(() =>
            {
                _audioApps = apps;
                _isLoadingApps = false;

                if (_mode != MenuViewMode.MixerApps)
                {
                    return;
                }

                var totalPages = GetTotalPages();
                if (_currentPage >= totalPages)
                {
                    _currentPage = Math.Max(0, totalPages - 1);
                }

                if (!string.IsNullOrEmpty(keepKey))
                {
                    var idxInList = _audioApps.FindIndex(a =>
                        string.Equals(a.Key, keepKey, StringComparison.OrdinalIgnoreCase));
                    if (idxInList >= 0)
                    {
                        _currentPage = idxInList / AppSlotPetalIndices.Length;
                        var slot = idxInList % AppSlotPetalIndices.Length;
                        _selectedIndex = AppSlotPetalIndices[slot];
                    }
                }
                else if (_selectedIndex == BackPetalIndex && _audioApps.Count > 0)
                {
                    _selectedIndex = 0;
                }

                if (IsVisible)
                {
                    RenderCurrentView();
                }
            });
        });
    }

    private void HandleMixerConfirmPress()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            if (_backArmed)
            {
                DisarmBackConfirmation();
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = 0;
                _pageDirection = PageScrollDirection.None;
                RenderCurrentView();
            }
            else
            {
                _backArmed = true;
                _backConfirmTimer.Stop();
                _backConfirmTimer.Start();
                RenderCurrentView();
            }
            return;
        }

        DisarmBackConfirmation();

        if (_selectedIndex == PageScrollPetalIndex)
        {
            var totalPages = GetTotalPages();
            if (totalPages > 1)
            {
                var step = _pageDirection == PageScrollDirection.Backward ? -1 : 1;
                _currentPage = (_currentPage + step) % totalPages;
                if (_currentPage < 0)
                {
                    _currentPage += totalPages;
                }
                RenderCurrentView();
            }
            return;
        }

        var app = GetAppAtPetalIndex(_selectedIndex);
        if (app != null)
        {
            _activeApp = app;
            _mode = MenuViewMode.AppVolumeAdjust;
            RenderCurrentView();
            return;
        }

        if (_selectedIndex < 0)
        {
            CloseMenu();
        }
    }

    private void AdjustActiveAppVolume(int delta)
    {
        if (_activeApp == null)
        {
            return;
        }

        var currentPercent = (int)Math.Round(_activeApp.Volume * 100f);
        var nextPercent = Math.Clamp(currentPercent + (delta * (int)Math.Round(VolumeStep * 100f)), 0, 100);
        var nextVolume = nextPercent / 100f;

        _mixerService.QueueSetAppVolume(_activeApp, nextVolume, unmuteIfIncreasing: delta > 0);
        RenderCurrentView();
    }

    private void DisarmBackConfirmation()
    {
        _backArmed = false;
        _backConfirmTimer.Stop();
    }

    private int GetTotalPages()
    {
        return Math.Max(1, (int)Math.Ceiling(_audioApps.Count / (double)AppSlotPetalIndices.Length));
    }

    private AudioAppEntry? GetAppAtPetalIndex(int petalIndex)
    {
        var slotPos = Array.IndexOf(AppSlotPetalIndices, petalIndex);
        if (slotPos < 0)
        {
            return null;
        }

        var appIndex = (_currentPage * AppSlotPetalIndices.Length) + slotPos;
        return appIndex >= 0 && appIndex < _audioApps.Count ? _audioApps[appIndex] : null;
    }

    private void RenderCurrentView()
    {
        MenuCanvas.Children.Clear();

        switch (_mode)
        {
            case MenuViewMode.MainMenu:
                RenderMainMenu();
                break;

            case MenuViewMode.MixerApps:
                RenderMixerApps();
                break;

            case MenuViewMode.AppVolumeAdjust:
                RenderAppVolumeDial();
                break;
        }
    }

    private void RenderMainMenu()
    {
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - PetalGapDegrees;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isSelected = index == _selectedIndex;
            var midAngle = -90.0 + (i * sectorAngle);
            var startAngle = midAngle - (sweepAngle / 2.0);
            var endAngle = midAngle + (sweepAngle / 2.0);

            var petalPath = CreatePetalPath(
                startAngle,
                endAngle,
                isSelected ? ActiveSurfaceBrush : SurfaceBrush,
                isSelected ? ActiveBorderBrush : BorderBrushColor,
                isSelected ? 2.0 : 1.5);

            petalPath.MouseEnter += (_, _) =>
            {
                if (_selectedIndex != index)
                {
                    _selectedIndex = index;
                    RenderCurrentView();
                }
            };
            petalPath.MouseLeftButtonDown += (_, _) =>
            {
                _selectedIndex = index;
                HandleConfirmPress();
            };

            MenuCanvas.Children.Add(petalPath);

            var contentCenter = PolarToCartesian((PetalInnerRadius + PetalOuterRadius) / 2.0, midAngle);
            var fg = isSelected ? ActiveTextBrush : TextBrush;

            if (i == 0)
            {
                // Petal 1: Speaker / Volume Mixer icon
                var speakerIcon = CreateSpeakerIcon(fg, size: 24.0);
                PlaceCentered(speakerIcon, contentCenter, 24.0, 24.0);
            }
            else if (i == ExitDoorPetalIndex)
            {
                // Petal 5: Exit door icon (close radial menu)
                var exitIcon = CreateExitDoorIcon(fg, size: 22.0);
                PlaceCentered(exitIcon, contentCenter, 22.0, 22.0);
            }
            else
            {
                var label = CreateCenteredText(
                    (i + 1).ToString(),
                    fg,
                    14,
                    isSelected ? FontWeights.Bold : FontWeights.SemiBold,
                    28);
                PlaceCentered(label, contentCenter, 28, 20);
            }
        }

        var centerTitle = _selectedIndex switch
        {
            0 => "Микшер",
            ExitDoorPetalIndex => "Закрыть",
            _ => string.Empty
        };
        RenderCenterCircle(centerTitle, null, () => CloseMenu());
    }

    private void RenderMixerApps()
    {
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - PetalGapDegrees;
        var totalPages = GetTotalPages();

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isSelected = index == _selectedIndex;
            var midAngle = -90.0 + (i * sectorAngle);
            var startAngle = midAngle - (sweepAngle / 2.0);
            var endAngle = midAngle + (sweepAngle / 2.0);

            var isPagePetal = index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var app = (!isPagePetal && !isBackPetal) ? GetAppAtPetalIndex(index) : null;
            var isEmptySlot = (!isPagePetal && !isBackPetal && app == null) || (isPagePetal && totalPages <= 1);

            SolidColorBrush fill;
            SolidColorBrush stroke;
            SolidColorBrush fg;
            double strokeThickness;

            if (isBackPetal && _backArmed)
            {
                fill = ArmedBackBrush;
                stroke = ActiveBorderBrush;
                fg = TextBrush;
                strokeThickness = 2.0;
            }
            else if (isSelected)
            {
                fill = ActiveSurfaceBrush;
                stroke = ActiveBorderBrush;
                fg = ActiveTextBrush;
                strokeThickness = 2.0;
            }
            else if (isEmptySlot)
            {
                fill = DimSurfaceBrush;
                stroke = DimBorderBrush;
                fg = MutedTextBrush;
                strokeThickness = 1.25;
            }
            else
            {
                fill = SurfaceBrush;
                stroke = BorderBrushColor;
                fg = TextBrush;
                strokeThickness = 1.5;
            }

            var petalPath = CreatePetalPath(startAngle, endAngle, fill, stroke, strokeThickness);

            petalPath.MouseEnter += (_, _) =>
            {
                if (_selectedIndex != index)
                {
                    if (index != BackPetalIndex)
                    {
                        DisarmBackConfirmation();
                    }

                    if (index == PageScrollPetalIndex && _pageDirection == PageScrollDirection.None)
                    {
                        _pageDirection = PageScrollDirection.Forward;
                    }
                    else if (index != PageScrollPetalIndex)
                    {
                        _pageDirection = PageScrollDirection.None;
                    }

                    _selectedIndex = index;
                    RenderCurrentView();
                }
            };
            petalPath.MouseLeftButtonDown += (_, _) =>
            {
                _selectedIndex = index;
                HandleMixerConfirmPress();
            };

            MenuCanvas.Children.Add(petalPath);

            var contentCenter = PolarToCartesian((PetalInnerRadius + PetalOuterRadius) / 2.0, midAngle);

            if (isPagePetal)
            {
                RenderPageScrollPetalContent(contentCenter, fg, totalPages, isSelected);
            }
            else if (isBackPetal)
            {
                RenderBackPetalContent(contentCenter, fg);
            }
            else if (app != null)
            {
                RenderAppPetalContent(contentCenter, app, fg, isSelected);
            }
            else
            {
                var dot = new Ellipse
                {
                    Width = 5,
                    Height = 5,
                    Fill = DimBorderBrush,
                    IsHitTestVisible = false
                };
                PlaceCentered(dot, contentCenter, 5, 5);
            }
        }

        // Center circle readout for the currently highlighted petal
        string centerTop;
        string? centerSub = null;

        if (_selectedIndex == BackPetalIndex)
        {
            centerTop = _backArmed ? "Ещё раз" : "Назад";
            centerSub = _backArmed ? "нажми" : "×2";
        }
        else if (_selectedIndex == PageScrollPetalIndex)
        {
            if (totalPages > 1)
            {
                centerTop = _pageDirection == PageScrollDirection.Backward ? "← Назад" : "Вперёд →";
                centerSub = $"{_currentPage + 1}/{totalPages}";
            }
            else
            {
                centerTop = "Микшер";
                centerSub = "1/1";
            }
        }
        else
        {
            var selectedApp = GetAppAtPetalIndex(_selectedIndex);
            if (selectedApp != null)
            {
                centerTop = Truncate(selectedApp.Name, 10);
                centerSub = selectedApp.IsMuted ? "MUTE" : $"{(int)Math.Round(selectedApp.Volume * 100)}%";
            }
            else
            {
                centerTop = "Микшер";
                centerSub = _isLoadingApps
                    ? "..."
                    : _audioApps.Count == 0
                        ? "пусто"
                        : $"{_currentPage + 1}/{totalPages}";
            }
        }

        RenderCenterCircle(centerTop, centerSub, () => CloseMenu());
    }

    private void RenderPageScrollPetalContent(System.Windows.Point center, SolidColorBrush fg, int totalPages, bool isSelected)
    {
        var panel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        string arrowText;
        if (totalPages <= 1)
        {
            arrowText = "—";
        }
        else if (isSelected && _pageDirection == PageScrollDirection.Forward)
        {
            arrowText = "»";
        }
        else if (isSelected && _pageDirection == PageScrollDirection.Backward)
        {
            arrowText = "«";
        }
        else
        {
            arrowText = "« »";
        }

        panel.Children.Add(new TextBlock
        {
            Text = arrowText,
            Foreground = fg,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            LineHeight = 16
        });

        panel.Children.Add(new TextBlock
        {
            Text = $"{_currentPage + 1}/{totalPages}",
            Foreground = fg,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center
        });

        PlaceCentered(panel, center, 44, 32);
    }

    private void RenderBackPetalContent(System.Windows.Point center, SolidColorBrush fg)
    {
        var panel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        panel.Children.Add(new TextBlock
        {
            Text = "↩",
            Foreground = fg,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Symbol"),
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            LineHeight = 17
        });

        panel.Children.Add(new TextBlock
        {
            Text = _backArmed ? "×2!" : "×2",
            Foreground = fg,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center
        });

        PlaceCentered(panel, center, 40, 32);
    }

    private void RenderAppPetalContent(System.Windows.Point center, AudioAppEntry app, SolidColorBrush fg, bool isSelected)
    {
        var panel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        if (app.Icon != null)
        {
            panel.Children.Add(new System.Windows.Controls.Image
            {
                Source = app.Icon,
                Width = 22,
                Height = 22,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 2)
            });
        }
        else if (app.IsSystemSounds)
        {
            var icon = CreateSpeakerIcon(fg, size: 20.0);
            icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 0, 2);
            panel.Children.Add(icon);
        }
        else
        {
            var initials = string.IsNullOrWhiteSpace(app.Name)
                ? "?"
                : app.Name.Substring(0, Math.Min(2, app.Name.Length)).ToUpperInvariant();
            panel.Children.Add(new TextBlock
            {
                Text = initials,
                Foreground = fg,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 2)
            });
        }

        var volText = app.IsMuted ? "MUTE" : $"{(int)Math.Round(app.Volume * 100)}%";
        panel.Children.Add(new TextBlock
        {
            Text = volText,
            Foreground = fg,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 10,
            FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center
        });

        PlaceCentered(panel, center, 44, 38);
    }

    private void RenderAppVolumeDial()
    {
        if (_activeApp == null)
        {
            return;
        }

        var volume = Math.Clamp(_activeApp.Volume, 0f, 1f);
        var percent = (int)Math.Round(volume * 100f);

        // Flat solid background disc with high-contrast outline
        var outerDisc = new Ellipse
        {
            Width = DialOuterRadius * 2.0,
            Height = DialOuterRadius * 2.0,
            Fill = SurfaceBrush,
            Stroke = BorderBrushColor,
            StrokeThickness = 2.0,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        outerDisc.MouseLeftButtonDown += (_, _) => ReturnToMixerAppsFromDial();
        Canvas.SetLeft(outerDisc, Center - DialOuterRadius);
        Canvas.SetTop(outerDisc, Center - DialOuterRadius);
        MenuCanvas.Children.Add(outerDisc);

        // WPF Ellipse draws its stroke inside its bounds, while Path draws centered on the arc radius.
        // Sizing the ellipses to (2 * DialRingRadius + DialRingThickness) aligns their stroke centerline
        // identically with CreateArcGeometry(DialRingRadius, ...).
        var ringEllipseSize = (DialRingRadius * 2.0) + DialRingThickness;
        var ringEllipseOffset = Center - (ringEllipseSize / 2.0);

        // Background track ring (full 360 deg)
        var trackRing = new Ellipse
        {
            Width = ringEllipseSize,
            Height = ringEllipseSize,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = DialTrackBrush,
            StrokeThickness = DialRingThickness,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(trackRing, ringEllipseOffset);
        Canvas.SetTop(trackRing, ringEllipseOffset);
        MenuCanvas.Children.Add(trackRing);

        // Filled progress arc (clockwise from 12 o'clock)
        if (percent >= 100)
        {
            var fullRing = new Ellipse
            {
                Width = ringEllipseSize,
                Height = ringEllipseSize,
                Fill = System.Windows.Media.Brushes.Transparent,
                Stroke = ActiveSurfaceBrush,
                StrokeThickness = DialRingThickness,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(fullRing, ringEllipseOffset);
            Canvas.SetTop(fullRing, ringEllipseOffset);
            MenuCanvas.Children.Add(fullRing);
        }
        else if (percent > 0)
        {
            var sweepDegrees = (percent / 100.0) * 360.0;
            var arcPath = new Path
            {
                Data = CreateArcGeometry(DialRingRadius, -90.0, -90.0 + sweepDegrees),
                Stroke = ActiveSurfaceBrush,
                StrokeThickness = DialRingThickness,
                StrokeStartLineCap = PenLineCap.Flat,
                StrokeEndLineCap = PenLineCap.Flat,
                IsHitTestVisible = false
            };
            MenuCanvas.Children.Add(arcPath);
        }

        // Center content: icon, big percentage, app name
        var centerStack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        if (_activeApp.Icon != null)
        {
            centerStack.Children.Add(new System.Windows.Controls.Image
            {
                Source = _activeApp.Icon,
                Width = 24,
                Height = 24,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }
        else
        {
            var icon = CreateSpeakerIcon(TextBrush, 22.0);
            icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 0, 4);
            centerStack.Children.Add(icon);
        }

        centerStack.Children.Add(new TextBlock
        {
            Text = _activeApp.IsMuted ? "MUTE" : $"{percent}%",
            Foreground = TextBrush,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 26,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            LineHeight = 28
        });

        centerStack.Children.Add(new TextBlock
        {
            Text = Truncate(_activeApp.Name, 14),
            Foreground = MutedTextBrush,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0)
        });

        PlaceCentered(centerStack, new System.Windows.Point(Center, Center), 124, 92);
    }

    private void RenderCenterCircle(string title, string? subtitle, Action onClick)
    {
        var centerCircle = new Ellipse
        {
            Width = CenterCircleRadius * 2.0,
            Height = CenterCircleRadius * 2.0,
            Fill = SurfaceBrush,
            Stroke = BorderBrushColor,
            StrokeThickness = 2.0,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        centerCircle.MouseLeftButtonDown += (_, _) => onClick();

        Canvas.SetLeft(centerCircle, Center - CenterCircleRadius);
        Canvas.SetTop(centerCircle, Center - CenterCircleRadius);
        MenuCanvas.Children.Add(centerCircle);

        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(subtitle))
        {
            return;
        }

        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        if (!string.IsNullOrWhiteSpace(title))
        {
            stack.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = TextBrush,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center
            });
        }

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            stack.Children.Add(new TextBlock
            {
                Text = subtitle,
                Foreground = ActiveSurfaceBrush,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center
            });
        }

        PlaceCentered(stack, new System.Windows.Point(Center, Center), CenterCircleRadius * 1.8, 34);
    }

    private static Path CreatePetalPath(
        double startAngle,
        double endAngle,
        SolidColorBrush fill,
        SolidColorBrush stroke,
        double strokeThickness)
    {
        return new Path
        {
            Data = CreateAnnularSectorGeometry(PetalInnerRadius, PetalOuterRadius, startAngle, endAngle),
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            StrokeLineJoin = PenLineJoin.Round,
            Cursor = System.Windows.Input.Cursors.Hand
        };
    }

    private static Viewbox CreateSpeakerIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Flat speaker cone
        var body = new Path
        {
            Data = Geometry.Parse("M 3,9 L 7.5,9 L 13,4.5 L 13,19.5 L 7.5,15 L 3,15 Z"),
            Fill = brush
        };
        canvas.Children.Add(body);

        // Two flat sound wave arcs
        var wave1 = new Path
        {
            Data = Geometry.Parse("M 16,8.5 A 4.8,4.8 0 0 1 16,15.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(wave1);

        var wave2 = new Path
        {
            Data = Geometry.Parse("M 18.8,6 A 8.2,8.2 0 0 1 18.8,18"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(wave2);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreateExitDoorIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Door frame (open on right side)
        var frame = new Path
        {
            Data = Geometry.Parse("M 13,4 L 5,4 L 5,20 L 13,20"),
            Stroke = brush,
            StrokeThickness = 2.1,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        canvas.Children.Add(frame);

        // Exit arrow pointing right out of the door
        var arrowShaft = new Path
        {
            Data = Geometry.Parse("M 10,12 L 20,12"),
            Stroke = brush,
            StrokeThickness = 2.1,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(arrowShaft);

        var arrowHead = new Path
        {
            Data = Geometry.Parse("M 16.5,8.5 L 20.2,12 L 16.5,15.5"),
            Stroke = brush,
            StrokeThickness = 2.1,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        canvas.Children.Add(arrowHead);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }

    private static TextBlock CreateCenteredText(
        string text,
        SolidColorBrush fg,
        double fontSize,
        FontWeight weight,
        double width)
    {
        return new TextBlock
        {
            Text = text,
            Foreground = fg,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = fontSize,
            FontWeight = weight,
            IsHitTestVisible = false,
            TextAlignment = TextAlignment.Center,
            Width = width,
            Height = 20
        };
    }

    private void PlaceCentered(FrameworkElement element, System.Windows.Point center, double width, double height)
    {
        element.Width = width;
        element.Height = height;
        Canvas.SetLeft(element, center.X - (width / 2.0));
        Canvas.SetTop(element, center.Y - (height / 2.0));
        MenuCanvas.Children.Add(element);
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

    private static Geometry CreateArcGeometry(double radius, double startAngleDeg, double endAngleDeg)
    {
        var start = PolarToCartesian(radius, startAngleDeg);
        var end = PolarToCartesian(radius, endAngleDeg);
        var isLargeArc = (endAngleDeg - startAngleDeg) > 180.0;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, isFilled: false, isClosed: false);
            ctx.ArcTo(
                end,
                new System.Windows.Size(radius, radius),
                0,
                isLargeArc,
                SweepDirection.Clockwise,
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

    private static string Truncate(string value, int maxLen)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLen)
        {
            return value;
        }

        return value.Substring(0, maxLen - 1) + "…";
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

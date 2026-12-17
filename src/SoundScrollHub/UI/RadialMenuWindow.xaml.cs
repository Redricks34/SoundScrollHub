using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SoundScrollHub.Audio;
using SoundScrollHub.Native;
using SoundScrollHub.Settings;

namespace SoundScrollHub.UI;

public partial class RadialMenuWindow : Window
{
    private enum MenuViewMode
    {
        MainMenu,
        MixerApps,
        AppVolumeAdjust,
        SettingsMenu,
        PositionSettings,
        PinPositionPicker,
        AutostartSettings,
        VolumeStepAdjust
    }

    private enum PageScrollDirection
    {
        None,
        Forward,
        Backward
    }

    private const int PetalCount = 8;
    private const int ExitDoorPetalIndex = 4;   // Cell 5 (1-based) in MainMenu
    private const int SettingsPetalIndex = 7;   // Cell 8 (1-based) in MainMenu
    private const int PageScrollPetalIndex = 4; // Cell 5 (1-based) in MixerApps
    private const int BackPetalIndex = 5;       // Cell 6 (1-based) in submenus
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
    private static readonly SolidColorBrush ConfirmGreenBrush = CreateFrozenBrush(0xFF, 0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush DialTrackBrush = CreateFrozenBrush(0xFF, 0x2E, 0x2E, 0x33);

    private readonly WindowsAudioMixerService _mixerService = new();
    private readonly SettingsService _settingsService = new();
    private readonly AutostartService _autostartService = new();
    private readonly DispatcherTimer _backConfirmTimer;
    private readonly DispatcherTimer _pinFollowTimer;
    private bool _isUpdatingAutostart;

    private MenuViewMode _mode = MenuViewMode.MainMenu;
    private int _selectedIndex = -1;

    // Volume mixer state
    private List<AudioAppEntry> _audioApps = new();
    private bool _isLoadingApps;
    private int _currentPage;
    private PageScrollDirection _pageDirection = PageScrollDirection.None;
    private bool _backArmed;
    private AudioAppEntry? _activeApp;

    // Pin position picker state
    private bool _isPlacingPinned;
    private double _pendingPinCenterX;
    private double _pendingPinCenterY;
    private double _restoreLeft;
    private double _restoreTop;

    // Volume step picker state
    private int _pendingVolumeStep = 1;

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

        _pinFollowTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _pinFollowTimer.Tick += (_, _) => UpdatePinnedPreviewPosition();

        RenderCurrentView();
    }

    public void ShowAtCursor()
    {
        if (_settingsService.Current.PositionMode == MenuPositionMode.Pinned)
        {
            var pinnedCenter = new System.Windows.Point(
                _settingsService.Current.PinnedCenterX,
                _settingsService.Current.PinnedCenterY);
            var workArea = Win32Helper.GetWorkAreaForDipPoint(pinnedCenter);

            var targetLeft = Math.Clamp(pinnedCenter.X - Center, workArea.Left, workArea.Right - CanvasSize);
            var targetTop = Math.Clamp(pinnedCenter.Y - Center, workArea.Top, workArea.Bottom - CanvasSize);

            Left = targetLeft;
            Top = targetTop;
        }
        else
        {
            MoveWindowToCursor();
        }

        _mode = MenuViewMode.MainMenu;
        _selectedIndex = -1;
        _activeApp = null;
        _pageDirection = PageScrollDirection.None;
        StopPinFollowTimer();
        DisarmBackConfirmation();

        RenderCurrentView();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    public void CloseMenu()
    {
        StopPinFollowTimer();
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

        if (_mode == MenuViewMode.VolumeStepAdjust)
        {
            _pendingVolumeStep = Math.Clamp(_pendingVolumeStep + delta, 1, 100);
            RenderCurrentView();
            return;
        }

        if (_mode == MenuViewMode.PinPositionPicker)
        {
            if (!_isPlacingPinned)
            {
                // Toggle cleanly between Confirm (0) and Cancel (1)
                _selectedIndex = _selectedIndex == 0 ? 1 : 0;
                RenderCurrentView();
            }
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
                else if (_selectedIndex == SettingsPetalIndex)
                {
                    EnterSettingsMenu();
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

            case MenuViewMode.SettingsMenu:
                HandleSettingsMenuConfirm();
                break;

            case MenuViewMode.PositionSettings:
                HandlePositionSettingsConfirm();
                break;

            case MenuViewMode.PinPositionPicker:
                HandlePinPickerConfirm();
                break;

            case MenuViewMode.AutostartSettings:
                HandleAutostartSettingsConfirm();
                break;

            case MenuViewMode.VolumeStepAdjust:
                _settingsService.Current.VolumeStepPercent = Math.Clamp(_pendingVolumeStep, 1, 100);
                _settingsService.Save();
                EnterSettingsMenu(selectedIndex: 2);
                break;
        }
    }

    public void HandleEscape()
    {
        if (!IsVisible)
        {
            return;
        }

        switch (_mode)
        {
            case MenuViewMode.AppVolumeAdjust:
                ReturnToMixerAppsFromDial();
                break;

            case MenuViewMode.PinPositionPicker:
                CancelPinPicker();
                break;

            case MenuViewMode.PositionSettings:
                EnterSettingsMenu(selectedIndex: 0);
                break;

            case MenuViewMode.AutostartSettings:
                EnterSettingsMenu(selectedIndex: 1);
                break;

            case MenuViewMode.VolumeStepAdjust:
                EnterSettingsMenu(selectedIndex: 2);
                break;

            case MenuViewMode.SettingsMenu:
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = SettingsPetalIndex;
                RenderCurrentView();
                break;

            default:
                CloseMenu();
                break;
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

        var stepPercent = Math.Clamp(_settingsService.Current.VolumeStepPercent, 1, 100);
        var currentPercent = (int)Math.Round(_activeApp.Volume * 100f);
        var nextPercent = Math.Clamp(currentPercent + (delta * stepPercent), 0, 100);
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

    private void MoveWindowToCursor()
    {
        var (cursorDip, workArea) = Win32Helper.GetCursorAndWorkAreaInDips();
        var targetLeft = Math.Clamp(cursorDip.X - Center, workArea.Left, workArea.Right - CanvasSize);
        var targetTop = Math.Clamp(cursorDip.Y - Center, workArea.Top, workArea.Bottom - CanvasSize);
        Left = targetLeft;
        Top = targetTop;
    }

    private void EnterSettingsMenu(int selectedIndex = 0)
    {
        StopPinFollowTimer();
        _mode = MenuViewMode.SettingsMenu;
        _selectedIndex = selectedIndex;
        RenderCurrentView();
    }

    private void HandleSettingsMenuConfirm()
    {
        if (_selectedIndex == 0)
        {
            _mode = MenuViewMode.PositionSettings;
            _selectedIndex = _settingsService.Current.PositionMode == MenuPositionMode.Pinned ? 0 : 1;
            RenderCurrentView();
        }
        else if (_selectedIndex == 1)
        {
            _mode = MenuViewMode.AutostartSettings;
            _selectedIndex = 0;
            RenderCurrentView();
        }
        else if (_selectedIndex == 2)
        {
            _pendingVolumeStep = Math.Clamp(_settingsService.Current.VolumeStepPercent, 1, 100);
            _mode = MenuViewMode.VolumeStepAdjust;
            RenderCurrentView();
        }
        else if (_selectedIndex == BackPetalIndex)
        {
            _mode = MenuViewMode.MainMenu;
            _selectedIndex = SettingsPetalIndex;
            RenderCurrentView();
        }
    }

    private void HandleAutostartSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu();
            return;
        }

        if (_isUpdatingAutostart)
        {
            return;
        }

        if (_selectedIndex == 0)
        {
            var nextEnabled = !_settingsService.Current.AutostartEnabled;
            var asAdmin = _settingsService.Current.AutostartAsAdmin;
            ApplyAutostartAsync(nextEnabled, asAdmin);
        }
        else if (_selectedIndex == 1)
        {
            var nextAsAdmin = !_settingsService.Current.AutostartAsAdmin;
            var enabled = _settingsService.Current.AutostartEnabled;

            if (enabled)
            {
                ApplyAutostartAsync(enabled, nextAsAdmin);
            }
            else
            {
                _settingsService.Current.AutostartAsAdmin = nextAsAdmin;
                _settingsService.Save();
                RenderCurrentView();
            }
        }
    }

    private void ApplyAutostartAsync(bool nextEnabled, bool nextAsAdmin)
    {
        _isUpdatingAutostart = true;
        RenderCurrentView();

        _ = Task.Run(() => _autostartService.Apply(nextEnabled, nextAsAdmin)).ContinueWith(t =>
        {
            var success = !t.IsFaulted && !t.IsCanceled && t.Result;
            Dispatcher.BeginInvoke(() =>
            {
                _isUpdatingAutostart = false;
                if (success)
                {
                    _settingsService.Current.AutostartEnabled = nextEnabled;
                    _settingsService.Current.AutostartAsAdmin = nextAsAdmin;
                    _settingsService.Save();
                }

                if (IsVisible)
                {
                    RenderCurrentView();
                }
            });
        });
    }

    private void HandlePositionSettingsConfirm()
    {
        if (_selectedIndex == 0)
        {
            StartPinPositionPicker();
        }
        else if (_selectedIndex == 1)
        {
            _settingsService.Current.PositionMode = MenuPositionMode.FollowCursor;
            _settingsService.Save();
            MoveWindowToCursor();
            EnterSettingsMenu();
        }
        else if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu();
        }
    }

    private void StartPinPositionPicker()
    {
        _restoreLeft = Left;
        _restoreTop = Top;
        _mode = MenuViewMode.PinPositionPicker;
        _isPlacingPinned = true;
        _selectedIndex = 0;
        UpdatePinnedPreviewPosition();
        _pinFollowTimer.Start();
        RenderCurrentView();
    }

    private void UpdatePinnedPreviewPosition()
    {
        if (!_isPlacingPinned || !IsVisible)
        {
            return;
        }

        var (cursorDip, workArea) = Win32Helper.GetCursorAndWorkAreaInDips();
        var targetLeft = Math.Clamp(cursorDip.X - Center, workArea.Left, workArea.Right - CanvasSize);
        var targetTop = Math.Clamp(cursorDip.Y - Center, workArea.Top, workArea.Bottom - CanvasSize);

        Left = targetLeft;
        Top = targetTop;
        _pendingPinCenterX = targetLeft + Center;
        _pendingPinCenterY = targetTop + Center;
    }

    private void LockPendingPinPosition()
    {
        if (!_isPlacingPinned)
        {
            return;
        }

        UpdatePinnedPreviewPosition();
        StopPinFollowTimer();
        _selectedIndex = 0; // Default to Confirm (✓)
        RenderCurrentView();
    }

    private void HandlePinPickerConfirm()
    {
        if (_isPlacingPinned)
        {
            LockPendingPinPosition();
            return;
        }

        if (_selectedIndex == 0)
        {
            // Save pinned position
            _settingsService.Current.PositionMode = MenuPositionMode.Pinned;
            _settingsService.Current.PinnedCenterX = _pendingPinCenterX;
            _settingsService.Current.PinnedCenterY = _pendingPinCenterY;
            _settingsService.Save();
            EnterSettingsMenu();
        }
        else
        {
            CancelPinPicker();
        }
    }

    private void CancelPinPicker()
    {
        StopPinFollowTimer();
        Left = _restoreLeft;
        Top = _restoreTop;
        _mode = MenuViewMode.PositionSettings;
        _selectedIndex = 0;
        RenderCurrentView();
    }

    private void StopPinFollowTimer()
    {
        _isPlacingPinned = false;
        _pinFollowTimer.Stop();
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

            case MenuViewMode.SettingsMenu:
                RenderSettingsMenu();
                break;

            case MenuViewMode.PositionSettings:
                RenderPositionSettings();
                break;

            case MenuViewMode.PinPositionPicker:
                RenderPinPositionPicker();
                break;

            case MenuViewMode.AutostartSettings:
                RenderAutostartSettings();
                break;

            case MenuViewMode.VolumeStepAdjust:
                RenderVolumeStepDial();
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
            else if (i == SettingsPetalIndex)
            {
                // Petal 8: Gear icon (Settings)
                var gearIcon = CreateGearIcon(fg, size: 22.0);
                PlaceCentered(gearIcon, contentCenter, 22.0, 22.0);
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
            SettingsPetalIndex => "Настройки",
            _ => string.Empty
        };
        RenderCenterCircle(centerTitle, null);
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

        RenderCenterCircle(centerTop, centerSub);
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
            IsHitTestVisible = false
        };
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

    private void RenderSettingsMenu()
    {
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - PetalGapDegrees;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isSelected = index == _selectedIndex;
            var isPositionPetal = index == 0;
            var isAutostartPetal = index == 1;
            var isVolumeStepPetal = index == 2;
            var isBackPetal = index == BackPetalIndex;
            var isEmpty = !isPositionPetal && !isAutostartPetal && !isVolumeStepPetal && !isBackPetal;

            var midAngle = -90.0 + (i * sectorAngle);
            var startAngle = midAngle - (sweepAngle / 2.0);
            var endAngle = midAngle + (sweepAngle / 2.0);

            var fill = isSelected ? ActiveSurfaceBrush : (isEmpty ? DimSurfaceBrush : SurfaceBrush);
            var stroke = isSelected ? ActiveBorderBrush : (isEmpty ? DimBorderBrush : BorderBrushColor);
            var fg = isSelected ? ActiveTextBrush : (isEmpty ? MutedTextBrush : TextBrush);
            var thickness = isSelected ? 2.0 : (isEmpty ? 1.25 : 1.5);

            var petalPath = CreatePetalPath(startAngle, endAngle, fill, stroke, thickness);
            MenuCanvas.Children.Add(petalPath);

            var contentCenter = PolarToCartesian((PetalInnerRadius + PetalOuterRadius) / 2.0, midAngle);
            if (isPositionPetal)
            {
                var icon = CreatePinIcon(fg, 22.0);
                PlaceCentered(icon, contentCenter, 22.0, 22.0);
            }
            else if (isAutostartPetal)
            {
                var icon = CreatePowerIcon(fg, 22.0);
                PlaceCentered(icon, contentCenter, 22.0, 22.0);
            }
            else if (isVolumeStepPetal)
            {
                var icon = CreateStepDialIcon(fg, 22.0);
                PlaceCentered(icon, contentCenter, 22.0, 22.0);
            }
            else if (isBackPetal)
            {
                var backLabel = CreateCenteredText("↩", fg, 17, FontWeights.Bold, 28);
                backLabel.FontFamily = new System.Windows.Media.FontFamily("Segoe UI Symbol");
                PlaceCentered(backLabel, contentCenter, 28, 22);
            }
            else
            {
                var dot = new Ellipse { Width = 5, Height = 5, Fill = DimBorderBrush, IsHitTestVisible = false };
                PlaceCentered(dot, contentCenter, 5, 5);
            }
        }

        var modeText = _settingsService.Current.PositionMode == MenuPositionMode.Pinned ? "Закреп." : "Курсор";
        var autostartSub = !_settingsService.Current.AutostartEnabled
            ? "Выкл"
            : _settingsService.Current.AutostartAsAdmin
                ? "Вкл (Адм)"
                : "Вкл";
        var stepSub = $"±{_settingsService.Current.VolumeStepPercent}%";
        var (title, sub) = _selectedIndex switch
        {
            0 => ("Позиция", modeText),
            1 => ("Автозапуск", autostartSub),
            2 => ("Шаг звука", stepSub),
            BackPetalIndex => ("Назад", (string?)null),
            _ => ("Настройки", (string?)null)
        };
        RenderCenterCircle(title, sub);
    }

    private void RenderPositionSettings()
    {
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - PetalGapDegrees;
        var isPinned = _settingsService.Current.PositionMode == MenuPositionMode.Pinned;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isSelected = index == _selectedIndex;
            var isPinPetal = index == 0;
            var isCursorPetal = index == 1;
            var isBackPetal = index == BackPetalIndex;
            var isEmpty = !isPinPetal && !isCursorPetal && !isBackPetal;

            var midAngle = -90.0 + (i * sectorAngle);
            var startAngle = midAngle - (sweepAngle / 2.0);
            var endAngle = midAngle + (sweepAngle / 2.0);

            var fill = isSelected ? ActiveSurfaceBrush : (isEmpty ? DimSurfaceBrush : SurfaceBrush);
            var stroke = isSelected ? ActiveBorderBrush : (isEmpty ? DimBorderBrush : BorderBrushColor);
            var fg = isSelected ? ActiveTextBrush : (isEmpty ? MutedTextBrush : TextBrush);
            var thickness = isSelected ? 2.0 : (isEmpty ? 1.25 : 1.5);

            var petalPath = CreatePetalPath(startAngle, endAngle, fill, stroke, thickness);
            MenuCanvas.Children.Add(petalPath);

            var contentCenter = PolarToCartesian((PetalInnerRadius + PetalOuterRadius) / 2.0, midAngle);
            if (isPinPetal)
            {
                var icon = CreatePinIcon(fg, 22.0);
                PlaceCentered(icon, contentCenter, 22.0, 22.0);
            }
            else if (isCursorPetal)
            {
                var icon = CreateCursorIcon(fg, 22.0);
                PlaceCentered(icon, contentCenter, 22.0, 22.0);
            }
            else if (isBackPetal)
            {
                var backLabel = CreateCenteredText("↩", fg, 17, FontWeights.Bold, 28);
                backLabel.FontFamily = new System.Windows.Media.FontFamily("Segoe UI Symbol");
                PlaceCentered(backLabel, contentCenter, 28, 22);
            }
            else
            {
                var dot = new Ellipse { Width = 5, Height = 5, Fill = DimBorderBrush, IsHitTestVisible = false };
                PlaceCentered(dot, contentCenter, 5, 5);
            }
        }

        var (title, sub) = _selectedIndex switch
        {
            0 => ("Закрепить", isPinned ? "активно" : "выбрать"),
            1 => ("К курсору", !isPinned ? "активно" : "включить"),
            BackPetalIndex => ("Назад", (string?)null),
            _ => ("Позиция", (string?)null)
        };
        RenderCenterCircle(title, sub);
    }

    private void RenderPinPositionPicker()
    {
        if (_isPlacingPinned)
        {
            // Full wheel footprint outline so the user sees exact placement
            var footprint = new Ellipse
            {
                Width = PetalOuterRadius * 2.0,
                Height = PetalOuterRadius * 2.0,
                Fill = DimSurfaceBrush,
                Stroke = ActiveSurfaceBrush,
                StrokeThickness = 2.0,
                StrokeDashArray = new DoubleCollection { 5, 4 },
                IsHitTestVisible = false
            };
            Canvas.SetLeft(footprint, Center - PetalOuterRadius);
            Canvas.SetTop(footprint, Center - PetalOuterRadius);
            MenuCanvas.Children.Add(footprint);

            // Center instruction badge
            var innerDisc = new Ellipse
            {
                Width = 148,
                Height = 148,
                Fill = SurfaceBrush,
                Stroke = BorderBrushColor,
                StrokeThickness = 2.0,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(innerDisc, Center - 74);
            Canvas.SetTop(innerDisc, Center - 74);
            MenuCanvas.Children.Add(innerDisc);

            var stack = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Vertical,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = System.Windows.VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            var pinIcon = CreatePinIcon(ActiveSurfaceBrush, 22.0);
            pinIcon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            pinIcon.Margin = new Thickness(0, 0, 0, 6);
            stack.Children.Add(pinIcon);

            stack.Children.Add(new TextBlock
            {
                Text = "Двигай мышкой",
                Foreground = TextBrush,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center
            });

            stack.Children.Add(new TextBlock
            {
                Text = "Панель следует\nза курсором",
                Foreground = MutedTextBrush,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 10.5,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 3, 0, 6)
            });

            stack.Children.Add(new TextBlock
            {
                Text = "Нажми крутилку",
                Foreground = ActiveSurfaceBrush,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center
            });

            PlaceCentered(stack, new System.Windows.Point(Center, Center), 132, 112);
            return;
        }

        // Phase 2: Frozen at chosen spot — confirm (✓) or cancel (✕)
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - PetalGapDegrees;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isConfirm = index == 0;
            var isCancel = index == 1;
            var isSelected = index == _selectedIndex;
            var isEmpty = !isConfirm && !isCancel;

            var midAngle = -90.0 + (i * sectorAngle);
            var startAngle = midAngle - (sweepAngle / 2.0);
            var endAngle = midAngle + (sweepAngle / 2.0);

            SolidColorBrush fill;
            SolidColorBrush stroke;
            SolidColorBrush fg;
            double thickness;

            if (isConfirm && isSelected)
            {
                fill = ConfirmGreenBrush;
                stroke = ActiveBorderBrush;
                fg = ActiveTextBrush;
                thickness = 2.0;
            }
            else if (isCancel && isSelected)
            {
                fill = ArmedBackBrush;
                stroke = ActiveBorderBrush;
                fg = TextBrush;
                thickness = 2.0;
            }
            else if (isEmpty)
            {
                fill = DimSurfaceBrush;
                stroke = DimBorderBrush;
                fg = MutedTextBrush;
                thickness = 1.25;
            }
            else
            {
                fill = SurfaceBrush;
                stroke = BorderBrushColor;
                fg = TextBrush;
                thickness = 1.5;
            }

            var petalPath = CreatePetalPath(startAngle, endAngle, fill, stroke, thickness);
            MenuCanvas.Children.Add(petalPath);

            var contentCenter = PolarToCartesian((PetalInnerRadius + PetalOuterRadius) / 2.0, midAngle);
            if (isConfirm)
            {
                var checkIcon = CreateCheckIcon(fg, 22.0);
                PlaceCentered(checkIcon, contentCenter, 22.0, 22.0);
            }
            else if (isCancel)
            {
                var crossIcon = CreateCrossIcon(fg, 20.0);
                PlaceCentered(crossIcon, contentCenter, 20.0, 20.0);
            }
        }

        var (title, sub) = _selectedIndex == 0
            ? ("Сохранить", "закрепить")
            : ("Отмена", "вернуть");

        RenderCenterCircle(title, sub);
    }

    private void RenderAutostartSettings()
    {
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - PetalGapDegrees;
        var enabled = _settingsService.Current.AutostartEnabled;
        var asAdmin = _settingsService.Current.AutostartAsAdmin;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isSelected = index == _selectedIndex;
            var isTogglePetal = index == 0;
            var isAdminPetal = index == 1;
            var isBackPetal = index == BackPetalIndex;
            var isEmpty = !isTogglePetal && !isAdminPetal && !isBackPetal;

            var midAngle = -90.0 + (i * sectorAngle);
            var startAngle = midAngle - (sweepAngle / 2.0);
            var endAngle = midAngle + (sweepAngle / 2.0);

            SolidColorBrush fill;
            SolidColorBrush stroke;
            SolidColorBrush fg;
            double thickness;

            if (isSelected)
            {
                fill = ActiveSurfaceBrush;
                stroke = ActiveBorderBrush;
                fg = ActiveTextBrush;
                thickness = 2.0;
            }
            else if (isEmpty)
            {
                fill = DimSurfaceBrush;
                stroke = DimBorderBrush;
                fg = MutedTextBrush;
                thickness = 1.25;
            }
            else
            {
                fill = SurfaceBrush;
                stroke = BorderBrushColor;
                fg = TextBrush;
                thickness = 1.5;
            }

            var petalPath = CreatePetalPath(startAngle, endAngle, fill, stroke, thickness);
            MenuCanvas.Children.Add(petalPath);

            var contentCenter = PolarToCartesian((PetalInnerRadius + PetalOuterRadius) / 2.0, midAngle);
            if (isTogglePetal)
            {
                var icon = CreatePowerIcon(fg, 22.0);
                PlaceCentered(icon, contentCenter, 22.0, 22.0);
            }
            else if (isAdminPetal)
            {
                var icon = CreateShieldIcon(fg, 22.0);
                PlaceCentered(icon, contentCenter, 22.0, 22.0);
            }
            else if (isBackPetal)
            {
                var backLabel = CreateCenteredText("↩", fg, 17, FontWeights.Bold, 28);
                backLabel.FontFamily = new System.Windows.Media.FontFamily("Segoe UI Symbol");
                PlaceCentered(backLabel, contentCenter, 28, 22);
            }
            else
            {
                var dot = new Ellipse { Width = 5, Height = 5, Fill = DimBorderBrush, IsHitTestVisible = false };
                PlaceCentered(dot, contentCenter, 5, 5);
            }
        }

        string title;
        string? sub;
        if (_isUpdatingAutostart)
        {
            title = "Автозапуск";
            sub = "...";
        }
        else
        {
            (title, sub) = _selectedIndex switch
            {
                0 => ("Автозапуск", enabled ? "Включён" : "Выключен"),
                1 => ("От админа", asAdmin ? "Да" : "Нет"),
                BackPetalIndex => ("Назад", (string?)null),
                _ => ("Автозапуск", enabled ? (asAdmin ? "Вкл (Адм)" : "Вкл") : "Выкл")
            };
        }

        RenderCenterCircle(title, sub);
    }

    private void RenderVolumeStepDial()
    {
        var step = Math.Clamp(_pendingVolumeStep, 1, 100);

        // Flat solid background disc with high-contrast outline
        var outerDisc = new Ellipse
        {
            Width = DialOuterRadius * 2.0,
            Height = DialOuterRadius * 2.0,
            Fill = SurfaceBrush,
            Stroke = BorderBrushColor,
            StrokeThickness = 2.0,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(outerDisc, Center - DialOuterRadius);
        Canvas.SetTop(outerDisc, Center - DialOuterRadius);
        MenuCanvas.Children.Add(outerDisc);

        var ringEllipseSize = (DialRingRadius * 2.0) + DialRingThickness;
        var ringEllipseOffset = Center - (ringEllipseSize / 2.0);

        // Background track ring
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

        // Filled progress arc (1..100)
        if (step >= 100)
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
        else
        {
            var sweepDegrees = (step / 100.0) * 360.0;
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

        // Center content: icon, big step value, label
        var centerStack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        var icon = CreateStepDialIcon(TextBrush, 22.0);
        icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 0, 4);
        centerStack.Children.Add(icon);

        centerStack.Children.Add(new TextBlock
        {
            Text = $"±{step}%",
            Foreground = TextBrush,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 24,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            LineHeight = 26
        });

        centerStack.Children.Add(new TextBlock
        {
            Text = "Шаг звука",
            Foreground = MutedTextBrush,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0)
        });

        PlaceCentered(centerStack, new System.Windows.Point(Center, Center), 124, 92);
    }

    private void RenderCenterCircle(string title, string? subtitle)
    {
        var centerCircle = new Ellipse
        {
            Width = CenterCircleRadius * 2.0,
            Height = CenterCircleRadius * 2.0,
            Fill = SurfaceBrush,
            Stroke = BorderBrushColor,
            StrokeThickness = 2.0,
            IsHitTestVisible = false
        };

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
            IsHitTestVisible = false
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

    private static Viewbox CreateGearIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // 8 symmetric flat gear teeth rotating around exact canvas center (12, 12)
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
            // Default RenderTransformOrigin is (0,0), so center (toothW/2, 12 - toothTop) == canvas (12, 12).
            tooth.RenderTransform = new RotateTransform(angle, toothW / 2.0, 12.0 - toothTop);
            canvas.Children.Add(tooth);
        }

        // Main gear ring (outer radius 7.2, cleanly overlapping tooth base at 6.2)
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

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreatePinIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Minimalist map/anchor pin shape
        var pin = new Path
        {
            Data = Geometry.Parse("M 12,3 C 8.1,3 5,6.1 5,10 C 5,15.2 12,21 12,21 C 12,21 19,15.2 19,10 C 19,6.1 15.9,3 12,3 Z"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = System.Windows.Media.Brushes.Transparent
        };
        canvas.Children.Add(pin);

        var dot = new Ellipse
        {
            Width = 5.0,
            Height = 5.0,
            Fill = brush
        };
        Canvas.SetLeft(dot, 9.5);
        Canvas.SetTop(dot, 7.5);
        canvas.Children.Add(dot);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreateCursorIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var arrow = new Path
        {
            Data = Geometry.Parse("M 6,4 L 6,19 L 10.5,14.8 L 13.8,20.5 L 16.2,19.2 L 13,13.6 L 18.5,13.2 Z"),
            Fill = brush
        };
        canvas.Children.Add(arrow);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreateCheckIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var check = new Path
        {
            Data = Geometry.Parse("M 4.5,12.5 L 9.5,17.5 L 19.5,6.5"),
            Stroke = brush,
            StrokeThickness = 2.8,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        canvas.Children.Add(check);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreateCrossIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var cross = new Path
        {
            Data = Geometry.Parse("M 6,6 L 18,18 M 18,6 L 6,18"),
            Stroke = brush,
            StrokeThickness = 2.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(cross);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreatePowerIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Top vertical bar
        var bar = new Path
        {
            Data = Geometry.Parse("M 12,3.5 L 12,11.5"),
            Stroke = brush,
            StrokeThickness = 2.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(bar);

        // Open circle arc from ~-50 deg to ~230 deg
        var arc = new Path
        {
            Data = Geometry.Parse("M 16.6,6.4 A 7.2,7.2 0 1 1 7.4,6.4"),
            Stroke = brush,
            StrokeThickness = 2.3,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(arc);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreateShieldIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var shield = new Path
        {
            Data = Geometry.Parse("M 12,3 L 19,6 L 19,12.2 C 19,16.4 15.9,19.6 12,21 C 8.1,19.6 5,16.4 5,12.2 L 5,6 Z"),
            Stroke = brush,
            StrokeThickness = 2.1,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = System.Windows.Media.Brushes.Transparent
        };
        canvas.Children.Add(shield);

        // Small check/star bar inside shield
        var inner = new Path
        {
            Data = Geometry.Parse("M 9,12 L 11.2,14.2 L 15.5,9.8"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        canvas.Children.Add(inner);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            IsHitTestVisible = false
        };
    }

    private static Viewbox CreateStepDialIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        // Three stepped vertical equalizer/step bars (increasing height)
        var bar1 = new System.Windows.Shapes.Rectangle
        {
            Width = 3.6,
            Height = 6.0,
            RadiusX = 1.0,
            RadiusY = 1.0,
            Fill = brush
        };
        Canvas.SetLeft(bar1, 4.0);
        Canvas.SetTop(bar1, 14.0);
        canvas.Children.Add(bar1);

        var bar2 = new System.Windows.Shapes.Rectangle
        {
            Width = 3.6,
            Height = 10.5,
            RadiusX = 1.0,
            RadiusY = 1.0,
            Fill = brush
        };
        Canvas.SetLeft(bar2, 10.2);
        Canvas.SetTop(bar2, 9.5);
        canvas.Children.Add(bar2);

        var bar3 = new System.Windows.Shapes.Rectangle
        {
            Width = 3.6,
            Height = 15.0,
            RadiusX = 1.0,
            RadiusY = 1.0,
            Fill = brush
        };
        Canvas.SetLeft(bar3, 16.4);
        Canvas.SetTop(bar3, 5.0);
        canvas.Children.Add(bar3);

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

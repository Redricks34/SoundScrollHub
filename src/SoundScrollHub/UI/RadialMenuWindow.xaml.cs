using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

    private sealed class PetalVisualSlot
    {
        public Canvas Container { get; init; } = null!;
        public TranslateTransform Transform { get; init; } = null!;
        public Path SectorPath { get; init; } = null!;
        public double UnitX { get; init; }
        public double UnitY { get; init; }
        public bool IsEmpty { get; init; }
        public Action<bool, SolidColorBrush>? ApplyStyle { get; init; }
    }

    private const int PetalCount = 8;
    private const int ExitDoorPetalIndex = 4;   // Cell 5 (1-based) in MainMenu
    private const int SettingsPetalIndex = 7;   // Cell 8 (1-based) in MainMenu
    private const int PageScrollPetalIndex = 4; // Cell 5 (1-based) in MixerApps
    private const int BackPetalIndex = 5;       // Cell 6 (1-based) in submenus
    private static readonly int[] AppSlotPetalIndices = { 0, 1, 2, 3, 6, 7 }; // Cells 1,2,3,4,7,8

    private const double CanvasSize = 280.0;
    private const double Center = CanvasSize / 2.0;

    // Tighter radial proportions: petals sit close to center circle with room for smooth outward pop.
    private const double CenterCircleRadius = 40.0;
    private const double PetalInnerRadius = 45.0;
    private const double PetalOuterRadius = 122.0;
    private const double PetalGapDegrees = 3.6;
    private const double SelectedPopOutDistance = 8.0;
    private const double PetalTuckDistance = 38.0;

    private const double DialOuterRadius = 96.0;
    private const double DialRingRadius = 80.0;
    private const double DialRingThickness = 14.0;

    private static readonly Duration PetalSlideDuration = new(TimeSpan.FromMilliseconds(135));
    private static readonly IEasingFunction PetalSlideEase = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction PetalTuckEase = new CubicEase { EasingMode = EasingMode.EaseIn };

    // Modern crisp sans-serif stack with Windows 11 Segoe UI Variable optical display font.
    private static readonly System.Windows.Media.FontFamily UiFont =
        new("Segoe UI Variable Display, Bahnschrift, Segoe UI");
    private static readonly System.Windows.Media.FontFamily SymbolFont =
        new("Segoe UI Symbol");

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

    // Persistent petal slots for retargetable slide-out transitions within the current view
    private PetalVisualSlot?[] _petalSlots = new PetalVisualSlot?[PetalCount];
    private Canvas? _centerContainer;
    private ScaleTransform? _centerScale;
    private TextBlock? _centerTitleBlock;
    private TextBlock? _centerSubtitleBlock;
    private bool _isClosing;
    private bool _isSwitchingMenu;
    private int _transitionGeneration;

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

    public bool IsMenuOpen => IsVisible && !_isClosing;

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
                UpdatePetalSelectionVisuals(animate: false);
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
        _isClosing = false;
        _isSwitchingMenu = false;
        _transitionGeneration++;
        StopPinFollowTimer();
        DisarmBackConfirmation();

        MenuCanvas.BeginAnimation(OpacityProperty, null);
        MenuCanvas.Opacity = 1.0;

        RenderCurrentView();
        PrepareOpenInitialState();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
        PlayOpenAnimation();
    }

    public void CloseMenu()
    {
        StopPinFollowTimer();
        DisarmBackConfirmation();
        _isSwitchingMenu = false;

        if (!IsVisible || _isClosing)
        {
            return;
        }

        if (!SystemParameters.ClientAreaAnimation)
        {
            Hide();
            return;
        }

        _isClosing = true;
        var gen = ++_transitionGeneration;
        PlayCloseAnimation(gen);
    }

    /// <summary>
    /// Keeps the center circle anchored while tucking current petals inward,
    /// swaps to the next menu state, and fans out the new petals 1 -> 8.
    /// </summary>
    private void TransitionToView(Action applyNextState, bool fanOutNewPetals = true)
    {
        var hasCurrentPetals = _petalSlots.Any(s => s != null);
        if (!SystemParameters.ClientAreaAnimation || !IsVisible)
        {
            applyNextState();
            RenderCurrentView();
            return;
        }

        var gen = ++_transitionGeneration;

        if (!hasCurrentPetals)
        {
            // Coming from a circular dial (no petals to tuck): swap immediately and fan out new petals.
            _isSwitchingMenu = false;
            applyNextState();
            RenderCurrentView();
            if (fanOutNewPetals)
            {
                PlayPetalsFanOutOnly();
            }
            return;
        }

        _isSwitchingMenu = true;
        var tuckDuration = new Duration(TimeSpan.FromMilliseconds(75));
        var fadeDuration = new Duration(TimeSpan.FromMilliseconds(65));

        for (var i = 0; i < PetalCount; i++)
        {
            var slot = _petalSlots[i];
            if (slot == null)
            {
                continue;
            }

            var toX = -slot.UnitX * PetalTuckDistance;
            var toY = -slot.UnitY * PetalTuckDistance;

            slot.Transform.BeginAnimation(
                TranslateTransform.XProperty,
                new DoubleAnimation(toX, tuckDuration) { EasingFunction = PetalTuckEase });
            slot.Transform.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(toY, tuckDuration) { EasingFunction = PetalTuckEase });
            slot.Container.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0.0, fadeDuration) { EasingFunction = PetalTuckEase });
        }

        // Single-shot timer fires reliably after the 75ms tuck finishes (immune to WPF clock freezing).
        var swapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        swapTimer.Tick += (_, _) =>
        {
            swapTimer.Stop();
            if (gen != _transitionGeneration || _isClosing || !IsVisible)
            {
                return;
            }

            _isSwitchingMenu = false;
            applyNextState();
            RenderCurrentView();
            if (fanOutNewPetals)
            {
                PlayPetalsFanOutOnly();
            }
        };
        swapTimer.Start();
    }

    private void PrepareOpenInitialState()
    {
        if (!SystemParameters.ClientAreaAnimation || _centerContainer == null || _centerScale == null)
        {
            return;
        }

        _centerContainer.Opacity = 0.0;
        _centerScale.ScaleX = 0.88;
        _centerScale.ScaleY = 0.88;

        for (var i = 0; i < PetalCount; i++)
        {
            var slot = _petalSlots[i];
            if (slot == null)
            {
                continue;
            }

            slot.Container.Opacity = 0.0;
            slot.Transform.X = -slot.UnitX * PetalTuckDistance;
            slot.Transform.Y = -slot.UnitY * PetalTuckDistance;
        }
    }

    private void PlayPetalsFanOutOnly()
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        const double staggerMs = 14.0;
        var slideDuration = new Duration(TimeSpan.FromMilliseconds(85));
        var fadeDuration = new Duration(TimeSpan.FromMilliseconds(55));

        for (var i = 0; i < PetalCount; i++)
        {
            var slot = _petalSlots[i];
            if (slot == null)
            {
                continue;
            }

            var delay = TimeSpan.FromMilliseconds(i * staggerMs);
            var fromX = -slot.UnitX * PetalTuckDistance;
            var fromY = -slot.UnitY * PetalTuckDistance;
            var toOffset = i == _selectedIndex ? SelectedPopOutDistance : 0.0;
            var toX = slot.UnitX * toOffset;
            var toY = slot.UnitY * toOffset;

            slot.Container.Opacity = 0.0;
            slot.Transform.X = fromX;
            slot.Transform.Y = fromY;

            slot.Container.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0.0, 1.0, fadeDuration) { BeginTime = delay, EasingFunction = PetalSlideEase });
            slot.Transform.BeginAnimation(
                TranslateTransform.XProperty,
                new DoubleAnimation(fromX, toX, slideDuration) { BeginTime = delay, EasingFunction = PetalSlideEase });
            slot.Transform.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(fromY, toY, slideDuration) { BeginTime = delay, EasingFunction = PetalSlideEase });
        }
    }

    private void PlayOpenAnimation()
    {
        if (!SystemParameters.ClientAreaAnimation || _centerContainer == null || _centerScale == null)
        {
            return;
        }

        // 1. Center circle fades and scales in smoothly first (85ms)
        _centerContainer.Opacity = 0.0;
        _centerScale.ScaleX = 0.88;
        _centerScale.ScaleY = 0.88;

        var centerDuration = new Duration(TimeSpan.FromMilliseconds(85));
        _centerContainer.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0.0, 1.0, centerDuration) { EasingFunction = PetalSlideEase });
        _centerScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.88, 1.0, centerDuration) { EasingFunction = PetalSlideEase });
        _centerScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.88, 1.0, centerDuration) { EasingFunction = PetalSlideEase });

        // 2. Petals 1 -> 8 emerge in quick clockwise succession from tucked inward positions
        const double baseDelayMs = 32.0;
        const double staggerMs = 16.0;
        var slideDuration = new Duration(TimeSpan.FromMilliseconds(95));
        var fadeDuration = new Duration(TimeSpan.FromMilliseconds(65));

        for (var i = 0; i < PetalCount; i++)
        {
            var slot = _petalSlots[i];
            if (slot == null)
            {
                continue;
            }

            var delay = TimeSpan.FromMilliseconds(baseDelayMs + (i * staggerMs));
            var fromX = -slot.UnitX * PetalTuckDistance;
            var fromY = -slot.UnitY * PetalTuckDistance;
            var toOffset = i == _selectedIndex ? SelectedPopOutDistance : 0.0;
            var toX = slot.UnitX * toOffset;
            var toY = slot.UnitY * toOffset;

            slot.Container.Opacity = 0.0;
            slot.Transform.X = fromX;
            slot.Transform.Y = fromY;

            slot.Container.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0.0, 1.0, fadeDuration) { BeginTime = delay, EasingFunction = PetalSlideEase });
            slot.Transform.BeginAnimation(
                TranslateTransform.XProperty,
                new DoubleAnimation(fromX, toX, slideDuration) { BeginTime = delay, EasingFunction = PetalSlideEase });
            slot.Transform.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(fromY, toY, slideDuration) { BeginTime = delay, EasingFunction = PetalSlideEase });
        }
    }

    private void PlayCloseAnimation(int generation)
    {
        var hasPetals = _centerContainer != null && _centerScale != null && _petalSlots.Any(s => s != null);
        if (!hasPetals)
        {
            // Dial or placing overlay: crisp 100ms fade out
            var fade = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(100)))
            {
                EasingFunction = PetalTuckEase
            };
            fade.Completed += (_, _) => FinishCloseIfCurrent(generation);
            MenuCanvas.BeginAnimation(OpacityProperty, fade);
            return;
        }

        // 1. Petals 8 -> 1 tuck back inward in reverse order
        const double staggerMs = 14.0;
        var tuckDuration = new Duration(TimeSpan.FromMilliseconds(80));
        var fadeDuration = new Duration(TimeSpan.FromMilliseconds(70));

        for (var i = PetalCount - 1; i >= 0; i--)
        {
            var slot = _petalSlots[i];
            if (slot == null)
            {
                continue;
            }

            var reverseOrder = (PetalCount - 1) - i;
            var delay = TimeSpan.FromMilliseconds(reverseOrder * staggerMs);
            var toX = -slot.UnitX * PetalTuckDistance;
            var toY = -slot.UnitY * PetalTuckDistance;

            slot.Transform.BeginAnimation(
                TranslateTransform.XProperty,
                new DoubleAnimation(toX, tuckDuration) { BeginTime = delay, EasingFunction = PetalTuckEase });
            slot.Transform.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(toY, tuckDuration) { BeginTime = delay, EasingFunction = PetalTuckEase });
            slot.Container.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0.0, fadeDuration) { BeginTime = delay, EasingFunction = PetalTuckEase });
        }

        // 2. Center circle fades & shrinks gently right as the last petals tuck in
        var centerDelay = TimeSpan.FromMilliseconds(110);
        var centerDuration = new Duration(TimeSpan.FromMilliseconds(75));

        var centerFade = new DoubleAnimation(0.0, centerDuration)
        {
            BeginTime = centerDelay,
            EasingFunction = PetalTuckEase
        };
        centerFade.Completed += (_, _) => FinishCloseIfCurrent(generation);

        _centerContainer!.BeginAnimation(OpacityProperty, centerFade);
        _centerScale!.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.88, centerDuration) { BeginTime = centerDelay, EasingFunction = PetalTuckEase });
        _centerScale!.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.88, centerDuration) { BeginTime = centerDelay, EasingFunction = PetalTuckEase });
    }

    private void FinishCloseIfCurrent(int generation)
    {
        if (generation != _transitionGeneration)
        {
            return;
        }

        _isClosing = false;
        Hide();
        MenuCanvas.BeginAnimation(OpacityProperty, null);
        MenuCanvas.Opacity = 1.0;
    }

    public void HandleRotate(int delta)
    {
        if (!IsVisible || _isClosing || _isSwitchingMenu)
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
                _selectedIndex = _selectedIndex == 0 ? 1 : 0;
                UpdatePetalSelectionVisuals(animate: true);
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

        var pageFlipped = false;
        if (_mode == MenuViewMode.MixerApps)
        {
            var totalPages = GetTotalPages();
            if (nextIndex == PageScrollPetalIndex && totalPages > 1)
            {
                if (prevIndex == 3 || delta > 0)
                {
                    _pageDirection = PageScrollDirection.Forward;
                    _currentPage = (_currentPage + 1) % totalPages;
                    pageFlipped = true;
                }
                else if (prevIndex == 5 || delta < 0)
                {
                    _pageDirection = PageScrollDirection.Backward;
                    _currentPage = (_currentPage - 1 + totalPages) % totalPages;
                    pageFlipped = true;
                }
            }
            else
            {
                _pageDirection = PageScrollDirection.None;
            }
        }

        _selectedIndex = nextIndex;

        if (pageFlipped)
        {
            // Page content changed: rebuild petals for the new page and pop out the selected petal.
            RenderCurrentView(animateSelection: true);
        }
        else
        {
            // Same view: animate selection smoothly without rebuilding the visual tree.
            UpdatePetalSelectionVisuals(animate: true);
        }
    }

    public void HandleConfirmPress()
    {
        if (!IsVisible || _isClosing || _isSwitchingMenu)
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
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = SettingsPetalIndex;
                });
                break;

            default:
                CloseMenu();
                break;
        }
    }

    private void EnterMixerAppsMode()
    {
        TransitionToView(() =>
        {
            _currentPage = 0;
            _pageDirection = PageScrollDirection.None;
            _activeApp = null;
            DisarmBackConfirmation();

            _mode = MenuViewMode.MixerApps;
            _isLoadingApps = true;
            _selectedIndex = _audioApps.Count > 0 ? 0 : BackPetalIndex;
        });

        RefreshAudioAppsAsync(keepKey: null);
    }

    private void ReturnToMixerAppsFromDial()
    {
        var previousKey = _activeApp?.Key;
        TransitionToView(() =>
        {
            _activeApp = null;
            _mode = MenuViewMode.MixerApps;
            DisarmBackConfirmation();
        });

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

                if (IsVisible && !_isClosing && !_isSwitchingMenu)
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
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = 0;
                    _pageDirection = PageScrollDirection.None;
                });
            }
            else
            {
                _backArmed = true;
                _backConfirmTimer.Stop();
                _backConfirmTimer.Start();
                UpdatePetalSelectionVisuals(animate: false);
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
            TransitionToView(() =>
            {
                _activeApp = app;
                _mode = MenuViewMode.AppVolumeAdjust;
            }, fanOutNewPetals: false);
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
        TransitionToView(() =>
        {
            _mode = MenuViewMode.SettingsMenu;
            _selectedIndex = selectedIndex;
        });
    }

    private void HandleSettingsMenuConfirm()
    {
        if (_selectedIndex == 0)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.PositionSettings;
                _selectedIndex = _settingsService.Current.PositionMode == MenuPositionMode.Pinned ? 0 : 1;
            });
        }
        else if (_selectedIndex == 1)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.AutostartSettings;
                _selectedIndex = 0;
            });
        }
        else if (_selectedIndex == 2)
        {
            TransitionToView(() =>
            {
                _pendingVolumeStep = Math.Clamp(_settingsService.Current.VolumeStepPercent, 1, 100);
                _mode = MenuViewMode.VolumeStepAdjust;
            }, fanOutNewPetals: false);
        }
        else if (_selectedIndex == BackPetalIndex)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = SettingsPetalIndex;
            });
        }
    }

    private void HandleAutostartSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu(selectedIndex: 1);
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
                UpdateCenterText();
            }
        }
    }

    private void ApplyAutostartAsync(bool nextEnabled, bool nextAsAdmin)
    {
        _isUpdatingAutostart = true;
        UpdateCenterText();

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
                    UpdateCenterText();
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
            EnterSettingsMenu(selectedIndex: 0);
        }
        else if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu(selectedIndex: 0);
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
        _selectedIndex = 0;
        RenderCurrentView();
        PlayPetalsFanOutOnly();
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
            _settingsService.Current.PositionMode = MenuPositionMode.Pinned;
            _settingsService.Current.PinnedCenterX = _pendingPinCenterX;
            _settingsService.Current.PinnedCenterY = _pendingPinCenterY;
            _settingsService.Save();
            EnterSettingsMenu(selectedIndex: 0);
        }
        else
        {
            CancelPinPicker();
        }
    }

    private void CancelPinPicker()
    {
        StopPinFollowTimer();
        TransitionToView(() =>
        {
            Left = _restoreLeft;
            Top = _restoreTop;
            _mode = MenuViewMode.PositionSettings;
            _selectedIndex = 0;
        });
    }

    private void StopPinFollowTimer()
    {
        _isPlacingPinned = false;
        _pinFollowTimer.Stop();
    }

    private void RenderCurrentView(bool animateSelection = false)
    {
        MenuCanvas.Children.Clear();
        _petalSlots = new PetalVisualSlot?[PetalCount];
        _centerContainer = null;
        _centerScale = null;
        _centerTitleBlock = null;
        _centerSubtitleBlock = null;

        switch (_mode)
        {
            case MenuViewMode.MainMenu:
                BuildMainMenu();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.MixerApps:
                BuildMixerApps();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.AppVolumeAdjust:
                RenderAppVolumeDial();
                break;

            case MenuViewMode.SettingsMenu:
                BuildSettingsMenu();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.PositionSettings:
                BuildPositionSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.PinPositionPicker:
                if (_isPlacingPinned)
                {
                    RenderPinPlacingOverlay();
                }
                else
                {
                    BuildPinConfirmOverlay();
                    UpdatePetalSelectionVisuals(animate: animateSelection);
                }
                break;

            case MenuViewMode.AutostartSettings:
                BuildAutostartSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.VolumeStepAdjust:
                RenderVolumeStepDial();
                break;
        }
    }

    private void UpdatePetalSelectionVisuals(bool animate)
    {
        var allowMotion = animate && SystemParameters.ClientAreaAnimation;

        for (var i = 0; i < PetalCount; i++)
        {
            var slot = _petalSlots[i];
            if (slot == null)
            {
                continue;
            }

            var isSelected = i == _selectedIndex;
            var (fill, stroke, fg, thickness) = ResolvePetalPalette(i, isSelected, slot.IsEmpty);

            slot.SectorPath.Fill = fill;
            slot.SectorPath.Stroke = stroke;
            slot.SectorPath.StrokeThickness = thickness;
            System.Windows.Controls.Panel.SetZIndex(slot.Container, isSelected ? 2 : 0);

            slot.ApplyStyle?.Invoke(isSelected, fg);

            // Only pop out interactive/active petals (or any selected petal smoothly).
            var targetOffset = isSelected ? SelectedPopOutDistance : 0.0;
            var targetX = slot.UnitX * targetOffset;
            var targetY = slot.UnitY * targetOffset;

            if (allowMotion)
            {
                slot.Container.BeginAnimation(OpacityProperty, null);
                slot.Container.Opacity = 1.0;
                slot.Transform.BeginAnimation(
                    TranslateTransform.XProperty,
                    new DoubleAnimation(targetX, PetalSlideDuration) { EasingFunction = PetalSlideEase });
                slot.Transform.BeginAnimation(
                    TranslateTransform.YProperty,
                    new DoubleAnimation(targetY, PetalSlideDuration) { EasingFunction = PetalSlideEase });
            }
            else
            {
                slot.Transform.BeginAnimation(TranslateTransform.XProperty, null);
                slot.Transform.BeginAnimation(TranslateTransform.YProperty, null);
                slot.Transform.X = targetX;
                slot.Transform.Y = targetY;
            }
        }

        UpdateCenterText();
    }

    private (SolidColorBrush Fill, SolidColorBrush Stroke, SolidColorBrush Foreground, double Thickness)
        ResolvePetalPalette(int index, bool isSelected, bool isEmpty)
    {
        if (_mode == MenuViewMode.MixerApps && index == BackPetalIndex && _backArmed)
        {
            return (ArmedBackBrush, ActiveBorderBrush, TextBrush, 2.0);
        }

        if (_mode == MenuViewMode.PinPositionPicker && !_isPlacingPinned && isSelected)
        {
            if (index == 0)
            {
                return (ConfirmGreenBrush, ActiveBorderBrush, ActiveTextBrush, 2.0);
            }
            if (index == 1)
            {
                return (ArmedBackBrush, ActiveBorderBrush, TextBrush, 2.0);
            }
        }

        if (isSelected)
        {
            return (ActiveSurfaceBrush, ActiveBorderBrush, ActiveTextBrush, 2.0);
        }

        if (isEmpty)
        {
            return (DimSurfaceBrush, DimBorderBrush, MutedTextBrush, 1.25);
        }

        return (SurfaceBrush, BorderBrushColor, TextBrush, 1.5);
    }

    private void UpdateCenterText()
    {
        if (_centerTitleBlock == null || _centerSubtitleBlock == null)
        {
            return;
        }

        var (title, subtitle) = GetCurrentCenterReadout();

        _centerTitleBlock.Text = title;
        _centerTitleBlock.Visibility = string.IsNullOrWhiteSpace(title)
            ? Visibility.Collapsed
            : Visibility.Visible;

        _centerSubtitleBlock.Text = subtitle ?? string.Empty;
        _centerSubtitleBlock.Visibility = string.IsNullOrWhiteSpace(subtitle)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private (string Title, string? Subtitle) GetCurrentCenterReadout()
    {
        switch (_mode)
        {
            case MenuViewMode.MainMenu:
                return _selectedIndex switch
                {
                    0 => ("Микшер", null),
                    ExitDoorPetalIndex => ("Закрыть", null),
                    SettingsPetalIndex => ("Настройки", null),
                    _ => (string.Empty, null)
                };

            case MenuViewMode.MixerApps:
            {
                var totalPages = GetTotalPages();
                if (_selectedIndex == BackPetalIndex)
                {
                    return _backArmed ? ("Ещё раз", "нажми") : ("Назад", "×2");
                }

                if (_selectedIndex == PageScrollPetalIndex)
                {
                    if (totalPages > 1)
                    {
                        var dirLabel = _pageDirection == PageScrollDirection.Backward ? "← Назад" : "Вперёд →";
                        return (dirLabel, $"{_currentPage + 1}/{totalPages}");
                    }
                    return ("Микшер", "1/1");
                }

                var selectedApp = GetAppAtPetalIndex(_selectedIndex);
                if (selectedApp != null)
                {
                    var vol = selectedApp.IsMuted ? "MUTE" : $"{(int)Math.Round(selectedApp.Volume * 100)}%";
                    return (Truncate(selectedApp.Name, 18), vol);
                }

                var sub = _isLoadingApps
                    ? "..."
                    : _audioApps.Count == 0
                        ? "пусто"
                        : $"{_currentPage + 1}/{totalPages}";
                return ("Микшер", sub);
            }

            case MenuViewMode.SettingsMenu:
            {
                var modeText = _settingsService.Current.PositionMode == MenuPositionMode.Pinned ? "Закреп." : "Курсор";
                var autostartSub = !_settingsService.Current.AutostartEnabled
                    ? "Выкл"
                    : _settingsService.Current.AutostartAsAdmin
                        ? "Вкл (Адм)"
                        : "Вкл";
                var stepSub = $"±{_settingsService.Current.VolumeStepPercent}%";
                return _selectedIndex switch
                {
                    0 => ("Позиция", modeText),
                    1 => ("Автозапуск", autostartSub),
                    2 => ("Шаг звука", stepSub),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Настройки", null)
                };
            }

            case MenuViewMode.PositionSettings:
            {
                var isPinned = _settingsService.Current.PositionMode == MenuPositionMode.Pinned;
                return _selectedIndex switch
                {
                    0 => ("Закрепить", isPinned ? "активно" : "выбрать"),
                    1 => ("К курсору", !isPinned ? "активно" : "включить"),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Позиция", null)
                };
            }

            case MenuViewMode.PinPositionPicker:
                return _selectedIndex == 0
                    ? ("Сохранить", "закрепить")
                    : ("Отмена", "вернуть");

            case MenuViewMode.AutostartSettings:
            {
                if (_isUpdatingAutostart)
                {
                    return ("Автозапуск", "...");
                }

                var enabled = _settingsService.Current.AutostartEnabled;
                var asAdmin = _settingsService.Current.AutostartAsAdmin;
                return _selectedIndex switch
                {
                    0 => ("Автозапуск", enabled ? "Включён" : "Выключен"),
                    1 => ("От админа", asAdmin ? "Да" : "Нет"),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Автозапуск", enabled ? (asAdmin ? "Вкл (Адм)" : "Вкл") : "Выкл")
                };
            }

            default:
                return (string.Empty, null);
        }
    }

    private PetalVisualSlot CreateAndAddPetalSlot(
        int index,
        bool isEmpty,
        out System.Windows.Point contentCenter)
    {
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - PetalGapDegrees;
        var midAngle = -90.0 + (index * sectorAngle);
        var startAngle = midAngle - (sweepAngle / 2.0);
        var endAngle = midAngle + (sweepAngle / 2.0);

        var rad = midAngle * Math.PI / 180.0;
        var unitX = Math.Cos(rad);
        var unitY = Math.Sin(rad);

        var transform = new TranslateTransform(0, 0);
        var container = new Canvas
        {
            Width = CanvasSize,
            Height = CanvasSize,
            Background = System.Windows.Media.Brushes.Transparent,
            RenderTransform = transform,
            IsHitTestVisible = false
        };

        var sectorPath = CreatePetalPath(startAngle, endAngle, SurfaceBrush, BorderBrushColor, 1.5);
        container.Children.Add(sectorPath);
        MenuCanvas.Children.Add(container);

        contentCenter = PolarToCartesian((PetalInnerRadius + PetalOuterRadius) / 2.0, midAngle);

        var slot = new PetalVisualSlot
        {
            Container = container,
            Transform = transform,
            SectorPath = sectorPath,
            UnitX = unitX,
            UnitY = unitY,
            IsEmpty = isEmpty
        };

        _petalSlots[index] = slot;
        return slot;
    }

    private void AttachPetalSlotContent(
        int index,
        bool isEmpty,
        Action<Canvas, System.Windows.Point, Action<Action<bool, SolidColorBrush>>> buildContent)
    {
        var slot = CreateAndAddPetalSlot(index, isEmpty, out var contentCenter);
        Action<bool, SolidColorBrush>? styleUpdater = null;
        buildContent(slot.Container, contentCenter, updater => styleUpdater = updater);

        _petalSlots[index] = new PetalVisualSlot
        {
            Container = slot.Container,
            Transform = slot.Transform,
            SectorPath = slot.SectorPath,
            UnitX = slot.UnitX,
            UnitY = slot.UnitY,
            IsEmpty = slot.IsEmpty,
            ApplyStyle = styleUpdater
        };
    }

    private void BuildMainMenu()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            AttachPetalSlotContent(index, isEmpty: false, (container, center, registerStyle) =>
            {
                if (index == 0)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 24.0, 24.0);
                    registerStyle((_, fg) => host.Content = CreateSpeakerIcon(fg, 24.0));
                }
                else if (index == ExitDoorPetalIndex)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 22.0, 22.0);
                    registerStyle((_, fg) => host.Content = CreateExitDoorIcon(fg, 22.0));
                }
                else if (index == SettingsPetalIndex)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 22.0, 22.0);
                    registerStyle((_, fg) => host.Content = CreateGearIcon(fg, 22.0));
                }
                else
                {
                    var label = CreateCenteredText((index + 1).ToString(), TextBrush, 14, FontWeights.SemiBold, 28);
                    PlaceCenteredIn(container, label, center, 28, 20);
                    registerStyle((isSelected, fg) =>
                    {
                        label.Foreground = fg;
                        label.FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold;
                    });
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildMixerApps()
    {
        var totalPages = GetTotalPages();

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var app = (!isPagePetal && !isBackPetal) ? GetAppAtPetalIndex(index) : null;
            var isEmpty = (!isPagePetal && !isBackPetal && app == null) || (isPagePetal && totalPages <= 1);

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    var arrowBlock = new TextBlock
                    {
                        FontFamily = UiFont,
                        FontSize = 15,
                        FontWeight = FontWeights.Bold,
                        TextAlignment = TextAlignment.Center,
                        LineHeight = 16
                    };
                    var pageBlock = new TextBlock
                    {
                        Text = $"{_currentPage + 1}/{totalPages}",
                        FontFamily = UiFont,
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        TextAlignment = TextAlignment.Center
                    };
                    Typography.SetNumeralAlignment(pageBlock, FontNumeralAlignment.Tabular);

                    var panel = CreateCenteredStack(arrowBlock, pageBlock);
                    PlaceCenteredIn(container, panel, center, 44, 34);

                    registerStyle((isSelected, fg) =>
                    {
                        arrowBlock.Text = totalPages <= 1
                            ? "—"
                            : isSelected && _pageDirection == PageScrollDirection.Forward
                                ? "»"
                                : isSelected && _pageDirection == PageScrollDirection.Backward
                                    ? "«"
                                    : "« »";
                        arrowBlock.Foreground = fg;
                        pageBlock.Foreground = fg;
                    });
                }
                else if (isBackPetal)
                {
                    var arrowBlock = new TextBlock
                    {
                        Text = "↩",
                        FontFamily = SymbolFont,
                        FontSize = 16,
                        FontWeight = FontWeights.Bold,
                        TextAlignment = TextAlignment.Center,
                        LineHeight = 17
                    };
                    var hintBlock = new TextBlock
                    {
                        FontFamily = UiFont,
                        FontSize = 10,
                        FontWeight = FontWeights.Bold,
                        TextAlignment = TextAlignment.Center
                    };

                    var panel = CreateCenteredStack(arrowBlock, hintBlock);
                    PlaceCenteredIn(container, panel, center, 40, 34);

                    registerStyle((_, fg) =>
                    {
                        arrowBlock.Foreground = fg;
                        hintBlock.Text = _backArmed ? "×2!" : "×2";
                        hintBlock.Foreground = fg;
                    });
                }
                else if (app != null)
                {
                    var iconHost = new ContentControl
                    {
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        Margin = new Thickness(0, 0, 0, 2),
                        IsHitTestVisible = false
                    };
                    var volBlock = new TextBlock
                    {
                        Text = app.IsMuted ? "MUTE" : $"{(int)Math.Round(app.Volume * 100)}%",
                        FontFamily = UiFont,
                        FontSize = 10,
                        TextAlignment = TextAlignment.Center
                    };
                    Typography.SetNumeralAlignment(volBlock, FontNumeralAlignment.Tabular);

                    if (app.Icon != null)
                    {
                        iconHost.Content = new System.Windows.Controls.Image
                        {
                            Source = app.Icon,
                            Width = 22,
                            Height = 22
                        };
                    }

                    var panel = CreateCenteredStack(iconHost, volBlock);
                    PlaceCenteredIn(container, panel, center, 44, 38);

                    registerStyle((isSelected, fg) =>
                    {
                        if (app.Icon == null)
                        {
                            if (app.IsSystemSounds)
                            {
                                iconHost.Content = CreateSpeakerIcon(fg, 20.0);
                            }
                            else
                            {
                                var initials = string.IsNullOrWhiteSpace(app.Name)
                                    ? "?"
                                    : app.Name.Substring(0, Math.Min(2, app.Name.Length)).ToUpperInvariant();
                                iconHost.Content = new TextBlock
                                {
                                    Text = initials,
                                    Foreground = fg,
                                    FontFamily = UiFont,
                                    FontSize = 13,
                                    FontWeight = FontWeights.Bold,
                                    TextAlignment = TextAlignment.Center
                                };
                            }
                        }

                        volBlock.Foreground = fg;
                        volBlock.FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold;
                    });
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
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildSettingsMenu()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPosition = index == 0;
            var isAutostart = index == 1;
            var isVolumeStep = index == 2;
            var isBack = index == BackPetalIndex;
            var isEmpty = !isPosition && !isAutostart && !isVolumeStep && !isBack;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPosition || isAutostart || isVolumeStep)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 22.0, 22.0);
                    registerStyle((_, fg) =>
                    {
                        host.Content = isPosition
                            ? CreatePinIcon(fg, 22.0)
                            : isAutostart
                                ? CreatePowerIcon(fg, 22.0)
                                : CreateStepDialIcon(fg, 22.0);
                    });
                }
                else if (isBack)
                {
                    var backLabel = CreateCenteredText("↩", TextBrush, 17, FontWeights.Bold, 28);
                    backLabel.FontFamily = SymbolFont;
                    PlaceCenteredIn(container, backLabel, center, 28, 22);
                    registerStyle((_, fg) => backLabel.Foreground = fg);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildPositionSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPin = index == 0;
            var isCursor = index == 1;
            var isBack = index == BackPetalIndex;
            var isEmpty = !isPin && !isCursor && !isBack;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPin || isCursor)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 22.0, 22.0);
                    registerStyle((_, fg) =>
                    {
                        host.Content = isPin ? CreatePinIcon(fg, 22.0) : CreateCursorIcon(fg, 22.0);
                    });
                }
                else if (isBack)
                {
                    var backLabel = CreateCenteredText("↩", TextBrush, 17, FontWeights.Bold, 28);
                    backLabel.FontFamily = SymbolFont;
                    PlaceCenteredIn(container, backLabel, center, 28, 22);
                    registerStyle((_, fg) => backLabel.Foreground = fg);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildAutostartSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isToggle = index == 0;
            var isAdmin = index == 1;
            var isBack = index == BackPetalIndex;
            var isEmpty = !isToggle && !isAdmin && !isBack;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isToggle || isAdmin)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 22.0, 22.0);
                    registerStyle((_, fg) =>
                    {
                        host.Content = isToggle ? CreatePowerIcon(fg, 22.0) : CreateShieldIcon(fg, 22.0);
                    });
                }
                else if (isBack)
                {
                    var backLabel = CreateCenteredText("↩", TextBrush, 17, FontWeights.Bold, 28);
                    backLabel.FontFamily = SymbolFont;
                    PlaceCenteredIn(container, backLabel, center, 28, 22);
                    registerStyle((_, fg) => backLabel.Foreground = fg);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void RenderPinPlacingOverlay()
    {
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

        var innerDisc = new Ellipse
        {
            Width = 152,
            Height = 152,
            Fill = SurfaceBrush,
            Stroke = BorderBrushColor,
            StrokeThickness = 2.0,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(innerDisc, Center - 76);
        Canvas.SetTop(innerDisc, Center - 76);
        MenuCanvas.Children.Add(innerDisc);

        var centerGrid = new Grid
        {
            Width = 136,
            Height = 136,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(centerGrid, Center - 68);
        Canvas.SetTop(centerGrid, Center - 68);

        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };

        var pinIcon = CreatePinIcon(ActiveSurfaceBrush, 22.0);
        pinIcon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        pinIcon.Margin = new Thickness(0, 0, 0, 6);
        stack.Children.Add(pinIcon);

        stack.Children.Add(new TextBlock
        {
            Text = "Двигай мышкой",
            Foreground = TextBrush,
            FontFamily = UiFont,
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });

        stack.Children.Add(new TextBlock
        {
            Text = "Панель следует\nза курсором",
            Foreground = MutedTextBrush,
            FontFamily = UiFont,
            FontSize = 10.5,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 3, 0, 6)
        });

        stack.Children.Add(new TextBlock
        {
            Text = "Нажми крутилку",
            Foreground = ActiveSurfaceBrush,
            FontFamily = UiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center
        });

        centerGrid.Children.Add(stack);
        MenuCanvas.Children.Add(centerGrid);
    }

    private void BuildPinConfirmOverlay()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isConfirm = index == 0;
            var isCancel = index == 1;
            var isEmpty = !isConfirm && !isCancel;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isConfirm || isCancel)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    var iconSize = isConfirm ? 22.0 : 20.0;
                    PlaceCenteredIn(container, host, center, iconSize, iconSize);
                    registerStyle((_, fg) =>
                    {
                        host.Content = isConfirm ? CreateCheckIcon(fg, iconSize) : CreateCrossIcon(fg, iconSize);
                    });
                }
            });
        }

        BuildCenterCircle();
    }

    private void RenderAppVolumeDial()
    {
        if (_activeApp == null)
        {
            return;
        }

        var volume = Math.Clamp(_activeApp.Volume, 0f, 1f);
        var percent = (int)Math.Round(volume * 100f);

        RenderCircularDialFrame(percent);

        FrameworkElement topIcon = _activeApp.Icon != null
            ? new System.Windows.Controls.Image
            {
                Source = _activeApp.Icon,
                Width = 24,
                Height = 24,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            }
            : CreateSpeakerIcon(TextBrush, 22.0);

        RenderDialCenteredContent(
            topIcon,
            _activeApp.IsMuted ? "MUTE" : $"{percent}%",
            Truncate(_activeApp.Name, 22));
    }

    private void RenderVolumeStepDial()
    {
        var step = Math.Clamp(_pendingVolumeStep, 1, 100);
        RenderCircularDialFrame(step);

        RenderDialCenteredContent(
            CreateStepDialIcon(TextBrush, 22.0),
            $"±{step}%",
            "Шаг звука");
    }

    private void RenderCircularDialFrame(int percent)
    {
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
    }

    private void RenderDialCenteredContent(FrameworkElement icon, string primaryValue, string label)
    {
        var innerBoxSize = (DialRingRadius - DialRingThickness) * 1.85;
        var grid = new Grid
        {
            Width = innerBoxSize,
            Height = innerBoxSize,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(grid, Center - (innerBoxSize / 2.0));
        Canvas.SetTop(grid, Center - (innerBoxSize / 2.0));

        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };

        icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 0, 4);
        stack.Children.Add(icon);

        var valueBlock = new TextBlock
        {
            Text = primaryValue,
            Foreground = TextBrush,
            FontFamily = UiFont,
            FontSize = 25,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            LineHeight = 27
        };
        Typography.SetNumeralAlignment(valueBlock, FontNumeralAlignment.Tabular);
        stack.Children.Add(valueBlock);

        stack.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = MutedTextBrush,
            FontFamily = UiFont,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = innerBoxSize - 8,
            Margin = new Thickness(0, 3, 0, 0)
        });

        grid.Children.Add(stack);
        MenuCanvas.Children.Add(grid);
    }

    private void BuildCenterCircle()
    {
        var diameter = CenterCircleRadius * 2.0;

        _centerScale = new ScaleTransform(1.0, 1.0, Center, Center);
        _centerContainer = new Canvas
        {
            Width = CanvasSize,
            Height = CanvasSize,
            Background = System.Windows.Media.Brushes.Transparent,
            RenderTransform = _centerScale,
            IsHitTestVisible = false
        };
        System.Windows.Controls.Panel.SetZIndex(_centerContainer, 5);

        var centerCircle = new Ellipse
        {
            Width = diameter,
            Height = diameter,
            Fill = SurfaceBrush,
            Stroke = BorderBrushColor,
            StrokeThickness = 2.0,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(centerCircle, Center - CenterCircleRadius);
        Canvas.SetTop(centerCircle, Center - CenterCircleRadius);
        _centerContainer.Children.Add(centerCircle);

        // True horizontal & vertical centering inside the center circle, even when text wraps.
        var centerGrid = new Grid
        {
            Width = diameter,
            Height = diameter,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(centerGrid, Center - CenterCircleRadius);
        Canvas.SetTop(centerGrid, Center - CenterCircleRadius);

        var textMaxWidth = diameter - 14.0;
        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            MaxWidth = textMaxWidth
        };

        _centerTitleBlock = new TextBlock
        {
            Foreground = TextBrush,
            FontFamily = UiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 12.5,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            MaxWidth = textMaxWidth
        };

        _centerSubtitleBlock = new TextBlock
        {
            Foreground = ActiveSurfaceBrush,
            FontFamily = UiFont,
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
            MaxWidth = textMaxWidth
        };
        Typography.SetNumeralAlignment(_centerSubtitleBlock, FontNumeralAlignment.Tabular);

        stack.Children.Add(_centerTitleBlock);
        stack.Children.Add(_centerSubtitleBlock);
        centerGrid.Children.Add(stack);
        _centerContainer.Children.Add(centerGrid);
        MenuCanvas.Children.Add(_centerContainer);
    }

    private static StackPanel CreateCenteredStack(params UIElement[] children)
    {
        var panel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }
        return panel;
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

        var body = new Path
        {
            Data = Geometry.Parse("M 3,9 L 7.5,9 L 13,4.5 L 13,19.5 L 7.5,15 L 3,15 Z"),
            Fill = brush
        };
        canvas.Children.Add(body);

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

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateExitDoorIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var frame = new Path
        {
            Data = Geometry.Parse("M 13,4 L 5,4 L 5,20 L 13,20"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        canvas.Children.Add(frame);

        var arrowShaft = new Path
        {
            Data = Geometry.Parse("M 10,12 L 20,12"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(arrowShaft);

        var arrowHead = new Path
        {
            Data = Geometry.Parse("M 16.5,8.5 L 20.2,12 L 16.5,15.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        canvas.Children.Add(arrowHead);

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

        var pin = new Path
        {
            Data = Geometry.Parse("M 12,3 C 8.1,3 5,6.1 5,10 C 5,15.2 12,21 12,21 C 12,21 19,15.2 19,10 C 19,6.1 15.9,3 12,3 Z"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = System.Windows.Media.Brushes.Transparent
        };
        canvas.Children.Add(pin);

        var dot = new Ellipse { Width = 5.0, Height = 5.0, Fill = brush };
        Canvas.SetLeft(dot, 9.5);
        Canvas.SetTop(dot, 7.5);
        canvas.Children.Add(dot);

        return WrapIcon(canvas, size);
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

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateCheckIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var check = new Path
        {
            Data = Geometry.Parse("M 4.5,12.5 L 9.5,17.5 L 19.5,6.5"),
            Stroke = brush,
            StrokeThickness = 2.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        canvas.Children.Add(check);

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateCrossIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var cross = new Path
        {
            Data = Geometry.Parse("M 6,6 L 18,18 M 18,6 L 6,18"),
            Stroke = brush,
            StrokeThickness = 2.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(cross);

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreatePowerIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var bar = new Path
        {
            Data = Geometry.Parse("M 12,3.5 L 12,11.5"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(bar);

        var arc = new Path
        {
            Data = Geometry.Parse("M 16.6,6.4 A 7.2,7.2 0 1 1 7.4,6.4"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        canvas.Children.Add(arc);

        return WrapIcon(canvas, size);
    }

    private static Viewbox CreateShieldIcon(SolidColorBrush brush, double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };

        var shield = new Path
        {
            Data = Geometry.Parse("M 12,3 L 19,6 L 19,12.2 C 19,16.4 15.9,19.6 12,21 C 8.1,19.6 5,16.4 5,12.2 L 5,6 Z"),
            Stroke = brush,
            StrokeThickness = 2.0,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = System.Windows.Media.Brushes.Transparent
        };
        canvas.Children.Add(shield);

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
            FontFamily = UiFont,
            FontSize = fontSize,
            FontWeight = weight,
            IsHitTestVisible = false,
            TextAlignment = TextAlignment.Center,
            Width = width,
            Height = 20
        };
    }

    private static void PlaceCenteredIn(
        Canvas parent,
        FrameworkElement element,
        System.Windows.Point center,
        double width,
        double height)
    {
        element.Width = width;
        element.Height = height;
        Canvas.SetLeft(element, center.X - (width / 2.0));
        Canvas.SetTop(element, center.Y - (height / 2.0));
        parent.Children.Add(element);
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

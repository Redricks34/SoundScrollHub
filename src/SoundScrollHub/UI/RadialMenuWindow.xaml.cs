using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using SoundScrollHub.Audio;
using SoundScrollHub.Launch;
using SoundScrollHub.Native;
using SoundScrollHub.Settings;
using SoundScrollHub.Updates;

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
        VolumeStepAdjust,
        ThemeSettings,
        AnimationSettings,
        TriggerModeSettings,
        UpdateSettings,
        LayoutMenuPicker,
        LayoutEditor,
        AppsLauncher,
        AppsConfigMenu,
        AppEntrySettings,
        FoldersLauncher,
        FoldersConfigMenu,
        FolderEntrySettings
    }

    private enum EditableMenuTarget
    {
        MainMenu,
        SettingsMenu,
        AppsLauncher,
        FoldersLauncher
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
        public System.Windows.Controls.Image CustomPetalImage { get; init; } = null!;
        public RotateTransform CustomPetalRotate { get; init; } = null!;
        public double MidAngleDegrees { get; init; }
        public double UnitX { get; init; }
        public double UnitY { get; init; }
        public bool IsEmpty { get; init; }
        public Action<bool, SolidColorBrush>? ApplyStyle { get; init; }
    }

    private const int PetalCount = 8; // Standard 8-petal radial layout
    private const int PageScrollPetalIndex = 4; // Cell 5 (1-based) when paging is active (>7 items)
    private const int BackPetalIndex = 5;       // Cell 6 (1-based) in submenus

    // Smart paging layouts:
    // - <= 7 items (+ Back = <= 8 total): all 7 non-Back slots hold items (Cell 5 is a regular item).
    // - > 7 items (+ Back = > 8 total): Cell 5 becomes Page Scroll, 6 items per page.
    private static readonly int[] SinglePageSlotIndices = { 0, 1, 2, 3, 4, 6, 7 };
    private static readonly int[] MultiPageSlotIndices = { 0, 1, 2, 3, 6, 7 };

    private sealed record SettingsEntry(string Id, string IconName, string Title);
    private static readonly Dictionary<string, SettingsEntry> SettingsCatalog =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["position"] = new("position", "pin", "Позиция"),
            ["autostart"] = new("autostart", "power", "Автозапуск"),
            ["step"] = new("step", "step", "Шаг звука"),
            ["themes"] = new("themes", "theme", "Темы"),
            ["animations"] = new("animations", "animation", "Анимации"),
            ["trigger"] = new("trigger", "trigger", "Открытие"),
            ["update"] = new("update", "update", "Обновление"),
            ["layout"] = new("layout", "layout", "Раскладка"),
            ["apps_config"] = new("apps_config", "apps", "Приложения"),
            ["folder_config"] = new("folder_config", "folder", "Папки"),
            ["input"] = new("input", "input", "Управление")
        };

    private const double CanvasSize = 280.0;
    private const double Center = CanvasSize / 2.0;

    private const double DialOuterRadius = 96.0;
    private const double DialRingRadius = 76.0;
    private const double DialRingThickness = 10.0;

    private static readonly IEasingFunction PetalSlideEase = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction PetalTuckEase = new CubicEase { EasingMode = EasingMode.EaseIn };
    private static readonly SolidColorBrush HitTestCaptureBrush = CreateFrozenBrush(0x01, 0x00, 0x00, 0x00);
    private static readonly SolidColorBrush DialMinorTickBrush = CreateFrozenBrush(0x28, 0xED, 0xED, 0xED);
    private static readonly SolidColorBrush DialMajorTickBrush = CreateFrozenBrush(0x66, 0xED, 0xED, 0xED);

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly SettingsService _settingsService = new();
    private readonly ThemeManager _theme;
    private readonly IconProvider _icons;
    private readonly UpdateService _updateService;
    private readonly Action _requestAppShutdown;
    private readonly WindowsAudioMixerService _mixerService = new();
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
    private Path? _dialArcPath;
    private Ellipse? _dialFullRing;
    private TextBlock? _dialValueBlock;
    private bool? _lastMouseInteractive;
    private Typeface? _cachedTitleTypeface;
    private readonly Dictionary<(string Title, int MaxWidthPx), double> _centerTitleSizeCache = new();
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

    // Theme pack picker state
    private List<ThemePackInfo> _themePacks = new();
    private int _themePage;
    private int _settingsPage;

    // Apps launcher & config state
    private int _appsLauncherPage;
    private int _appsConfigPage;
    private string? _editingAppId;

    // Folders launcher & config state
    private int _foldersLauncherPage;
    private int _foldersConfigPage;
    private string? _editingFolderId;

    // In-wheel Layout Editor state (mouse unlocked while editing)
    private EditableMenuTarget _editorTarget = EditableMenuTarget.MainMenu;
    private List<string> _editorDraftSlots = new();
    private int _editorPage;
    private int _editorPickedGlobalIndex = -1;
    private bool _editorIsDragging;
    private System.Windows.Point _editorDragStart;
    private System.Windows.Point _editorLastMousePos;
    private int _editorDragHoverPetal = -1;
    private Path? _editorDropHighlightPath;
    private FrameworkElement? _editorDragGhost;

    public ThemeManager Theme => _theme;
    public OpenTriggerMode CurrentOpenTriggerMode => _settingsService.Current.OpenTriggerMode;
    public InputControlMode CurrentInputControlMode => _settingsService.Current.InputControlMode;
    public bool IsMouseControlEnabled => _settingsService.Current.MouseControlEnabled;
    public KeyboardControlBindings CurrentKeyboardBindings => _settingsService.Current.KeyboardBindings;
    public bool HasCompletedInputSetup => _settingsService.Current.HasCompletedInputSetup;
    public bool IsAutoUpdateEnabled => _settingsService.Current.AutoUpdateEnabled;
    public bool IsMenuOpen => IsVisible && !_isClosing;

    private bool IsMouseWheelNavigationActive =>
        _settingsService.Current.InputControlMode == InputControlMode.Keyboard &&
        _settingsService.Current.MouseControlEnabled;

    public event Action? InputSettingsChanged;
    public event Action<bool>? InputHookSuspendRequested;

    private bool CanAnimateOpenClose =>
        _settingsService.Current.OpenCloseAnimationEnabled && SystemParameters.ClientAreaAnimation;

    private bool CanAnimatePetalPop =>
        _settingsService.Current.PetalHoverPopAnimationEnabled && SystemParameters.ClientAreaAnimation;

    public RadialMenuWindow(UpdateService updateService, Action requestAppShutdown)
    {
        _updateService = updateService;
        _requestAppShutdown = requestAppShutdown;
        _theme = new ThemeManager(_settingsService.Current.ActiveTheme);
        _icons = new IconProvider(_theme);
        _theme.ThemeReloaded += () =>
        {
            _cachedTitleTypeface = null;
            _centerTitleSizeCache.Clear();
        };

        _updateService.StateChanged += () =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (IsVisible && (_mode == MenuViewMode.UpdateSettings || _mode == MenuViewMode.SettingsMenu))
                {
                    UpdateCenterText();
                }
            });
        };

        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            Win32Helper.ApplyOverlayWindowStyles(this);
            _lastMouseInteractive = false;
            SyncMouseInteractiveState();
        };

        MenuCanvas.MouseLeftButtonDown += MenuCanvas_EditorMouseDown;
        MenuCanvas.MouseMove += MenuCanvas_EditorMouseMove;
        MenuCanvas.MouseLeftButtonUp += MenuCanvas_EditorMouseUp;
        MenuCanvas.MouseRightButtonDown += MenuCanvas_WheelMouseRightDown;
        MenuCanvas.MouseWheel += MenuCanvas_WheelMouseWheel;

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

    public void ReloadTheme()
    {
        _theme.Reload();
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
        SyncMouseInteractiveState();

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
        SyncMouseInteractiveState();
        _isSwitchingMenu = false;

        if (!IsVisible || _isClosing)
        {
            return;
        }

        if (!CanAnimateOpenClose)
        {
            Hide();
            return;
        }

        _isClosing = true;
        var gen = ++_transitionGeneration;
        PlayCloseAnimation(gen);
    }

    private void TransitionToView(Action applyNextState, bool fanOutNewPetals = true)
    {
        var hasCurrentPetals = _petalSlots.Any(s => s != null);
        if (!CanAnimateOpenClose || !IsVisible)
        {
            applyNextState();
            RenderCurrentView();
            return;
        }

        var gen = ++_transitionGeneration;

        if (!hasCurrentPetals)
        {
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
        var tuckDist = _theme.Config.PetalTuckDistance;
        var tuckDuration = new Duration(TimeSpan.FromMilliseconds(75));
        var fadeDuration = new Duration(TimeSpan.FromMilliseconds(65));

        for (var i = 0; i < PetalCount; i++)
        {
            var slot = _petalSlots[i];
            if (slot == null)
            {
                continue;
            }

            var toX = -slot.UnitX * tuckDist;
            var toY = -slot.UnitY * tuckDist;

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
        if (!CanAnimateOpenClose || _centerContainer == null || _centerScale == null)
        {
            return;
        }

        var tuckDist = _theme.Config.PetalTuckDistance;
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
            slot.Transform.X = -slot.UnitX * tuckDist;
            slot.Transform.Y = -slot.UnitY * tuckDist;
        }
    }

    private void PlayPetalsFanOutOnly()
    {
        if (!CanAnimateOpenClose)
        {
            return;
        }

        var tuckDist = _theme.Config.PetalTuckDistance;
        var popDist = _settingsService.Current.PetalHoverPopAnimationEnabled
            ? _theme.Config.SelectedPopOutDistance
            : 0.0;
        var staggerMs = Math.Max(0.0, _theme.Config.OpenStaggerMs - 2.0);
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
            var fromX = -slot.UnitX * tuckDist;
            var fromY = -slot.UnitY * tuckDist;
            var toOffset = i == _selectedIndex ? popDist : 0.0;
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
        if (!CanAnimateOpenClose || _centerContainer == null || _centerScale == null)
        {
            return;
        }

        var tuckDist = _theme.Config.PetalTuckDistance;
        var popDist = _settingsService.Current.PetalHoverPopAnimationEnabled
            ? _theme.Config.SelectedPopOutDistance
            : 0.0;
        var staggerMs = _theme.Config.OpenStaggerMs;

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

        const double baseDelayMs = 32.0;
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
            var fromX = -slot.UnitX * tuckDist;
            var fromY = -slot.UnitY * tuckDist;
            var toOffset = i == _selectedIndex ? popDist : 0.0;
            var toX = slot.UnitX * toOffset;
            var toY = slot.UnitY * toOffset;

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
            var fade = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(100)))
            {
                EasingFunction = PetalTuckEase
            };
            fade.Completed += (_, _) => FinishCloseIfCurrent(generation);
            MenuCanvas.BeginAnimation(OpacityProperty, fade);
            return;
        }

        var tuckDist = _theme.Config.PetalTuckDistance;
        var staggerMs = _theme.Config.CloseStaggerMs;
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
            var toX = -slot.UnitX * tuckDist;
            var toY = -slot.UnitY * tuckDist;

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

        var centerDelay = TimeSpan.FromMilliseconds(Math.Max(60.0, (PetalCount - 1) * staggerMs + 12.0));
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
        _isSwitchingMenu = false;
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
            UpdateCircularDialInPlace(_pendingVolumeStep, $"±{_pendingVolumeStep}%");
            return;
        }

        if (_mode == MenuViewMode.LayoutEditor)
        {
            var totalPages = GetEditorPageCount();
            if (totalPages > 1)
            {
                _editorPage = (_editorPage + delta) % totalPages;
                if (_editorPage < 0)
                {
                    _editorPage += totalPages;
                }
                RenderCurrentView();
            }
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
            pageFlipped = TryHandleSmartPaging(_audioApps.Count, ref _currentPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.SettingsMenu)
        {
            pageFlipped = TryHandleSmartPaging(_settingsService.Current.SettingsSlots.Count, ref _settingsPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.ThemeSettings)
        {
            pageFlipped = TryHandleSmartPaging(_themePacks.Count, ref _themePage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.AppsLauncher)
        {
            pageFlipped = TryHandleSmartPaging(_settingsService.Current.LauncherAppSlots.Count, ref _appsLauncherPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.AppsConfigMenu)
        {
            var totalConfigItems = 1 + _settingsService.Current.LauncherApps.Count;
            pageFlipped = TryHandleSmartPaging(totalConfigItems, ref _appsConfigPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.FoldersLauncher)
        {
            pageFlipped = TryHandleSmartPaging(_settingsService.Current.QuickFolderSlots.Count, ref _foldersLauncherPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.FoldersConfigMenu)
        {
            var totalFolderItems = 1 + _settingsService.Current.QuickFolders.Count;
            pageFlipped = TryHandleSmartPaging(totalFolderItems, ref _foldersConfigPage, prevIndex, nextIndex, delta);
        }

        _selectedIndex = nextIndex;

        if (pageFlipped)
        {
            RenderCurrentView(animateSelection: true);
        }
        else
        {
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
                if (_selectedIndex < 0)
                {
                    CloseMenu();
                    break;
                }

                switch (GetMainMenuSlotAction(_selectedIndex))
                {
                    case "mixer":
                        EnterMixerAppsMode();
                        break;

                    case "apps":
                        EnterAppsLauncherMode();
                        break;

                    case "folder":
                        EnterFoldersLauncherMode();
                        break;

                    case "settings":
                        EnterSettingsMenu();
                        break;

                    case "exit":
                        CloseMenu();
                        break;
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
                EnterSettingsMenu("step");
                break;

            case MenuViewMode.ThemeSettings:
                HandleThemeSettingsConfirm();
                break;

            case MenuViewMode.AnimationSettings:
                HandleAnimationSettingsConfirm();
                break;

            case MenuViewMode.TriggerModeSettings:
                HandleTriggerModeSettingsConfirm();
                break;

            case MenuViewMode.UpdateSettings:
                HandleUpdateSettingsConfirm();
                break;

            case MenuViewMode.LayoutMenuPicker:
                HandleLayoutMenuPickerConfirm();
                break;

            case MenuViewMode.LayoutEditor:
                SaveAndExitLayoutEditor();
                break;

            case MenuViewMode.AppsLauncher:
                HandleAppsLauncherConfirm();
                break;

            case MenuViewMode.AppsConfigMenu:
                HandleAppsConfigConfirm();
                break;

            case MenuViewMode.AppEntrySettings:
                HandleAppEntrySettingsConfirm();
                break;

            case MenuViewMode.FoldersLauncher:
                HandleFoldersLauncherConfirm();
                break;

            case MenuViewMode.FoldersConfigMenu:
                HandleFoldersConfigConfirm();
                break;

            case MenuViewMode.FolderEntrySettings:
                HandleFolderEntrySettingsConfirm();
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
                EnterSettingsMenu("position");
                break;

            case MenuViewMode.AutostartSettings:
                EnterSettingsMenu("autostart");
                break;

            case MenuViewMode.VolumeStepAdjust:
                EnterSettingsMenu("step");
                break;

            case MenuViewMode.ThemeSettings:
                EnterSettingsMenu("themes");
                break;

            case MenuViewMode.AnimationSettings:
                EnterSettingsMenu("animations");
                break;

            case MenuViewMode.TriggerModeSettings:
                EnterSettingsMenu("trigger");
                break;

            case MenuViewMode.UpdateSettings:
                EnterSettingsMenu("update");
                break;

            case MenuViewMode.LayoutMenuPicker:
                EnterSettingsMenu("layout");
                break;

            case MenuViewMode.LayoutEditor:
                CancelLayoutEditor();
                break;

            case MenuViewMode.AppsConfigMenu:
                EnterSettingsMenu("apps_config");
                break;

            case MenuViewMode.AppEntrySettings:
                EnterAppsConfigMenu(_editingAppId);
                break;

            case MenuViewMode.AppsLauncher:
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = FindMainMenuSlotIndex("apps");
                });
                break;

            case MenuViewMode.FoldersConfigMenu:
                EnterSettingsMenu("folder_config");
                break;

            case MenuViewMode.FolderEntrySettings:
                EnterFoldersConfigMenu(_editingFolderId);
                break;

            case MenuViewMode.FoldersLauncher:
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = FindMainMenuSlotIndex("folder");
                });
                break;

            case MenuViewMode.SettingsMenu:
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = FindMainMenuSlotIndex("settings");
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

                var totalPages = GetPageCount(_audioApps.Count);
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
                        (_currentPage, _selectedIndex) = GetItemLocation(_audioApps.Count, idxInList);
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
                    _selectedIndex = FindMainMenuSlotIndex("mixer");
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

        if (NeedsPaging(_audioApps.Count) && _selectedIndex == PageScrollPetalIndex)
        {
            var totalPages = GetPageCount(_audioApps.Count);
            if (totalPages > 1)
            {
                if (_pageDirection == PageScrollDirection.Backward && _currentPage > 0)
                {
                    _currentPage--;
                    RenderCurrentView();
                }
                else if (_pageDirection == PageScrollDirection.Forward && _currentPage < totalPages - 1)
                {
                    _currentPage++;
                    RenderCurrentView();
                }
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
        UpdateCircularDialInPlace(nextPercent, _activeApp.IsMuted ? "MUTE" : $"{nextPercent}%");
    }

    private void DisarmBackConfirmation()
    {
        _backArmed = false;
        _backConfirmTimer.Stop();
    }

    private static bool NeedsPaging(int totalItems) => totalItems > SinglePageSlotIndices.Length;

    private static int[] GetSlotLayout(int totalItems) =>
        NeedsPaging(totalItems) ? MultiPageSlotIndices : SinglePageSlotIndices;

    private static int GetPageCount(int totalItems) =>
        NeedsPaging(totalItems)
            ? Math.Max(1, (int)Math.Ceiling(totalItems / (double)MultiPageSlotIndices.Length))
            : 1;

    private static (int Page, int PetalIndex) GetItemLocation(int totalItems, int itemIndex)
    {
        var layout = GetSlotLayout(totalItems);
        var page = itemIndex / layout.Length;
        var slot = itemIndex % layout.Length;
        return (page, layout[slot]);
    }

    private static int GetItemIndexForPetal(int totalItems, int currentPage, int petalIndex)
    {
        var layout = GetSlotLayout(totalItems);
        var slotPos = Array.IndexOf(layout, petalIndex);
        if (slotPos < 0)
        {
            return -1;
        }

        var idx = (currentPage * layout.Length) + slotPos;
        return idx >= 0 && idx < totalItems ? idx : -1;
    }

    private bool TryHandleSmartPaging(int totalItems, ref int currentPage, int prevIndex, int nextIndex, int delta)
    {
        if (!NeedsPaging(totalItems))
        {
            _pageDirection = PageScrollDirection.None;
            return false;
        }

        var totalPages = GetPageCount(totalItems);
        if (nextIndex == PageScrollPetalIndex && totalPages > 1)
        {
            // Clockwise (right -> bottom): strictly forward, no wrap past last page
            if (prevIndex == 3 || delta > 0)
            {
                if (currentPage < totalPages - 1)
                {
                    _pageDirection = PageScrollDirection.Forward;
                    currentPage++;
                    return true;
                }

                _pageDirection = PageScrollDirection.None;
                return false;
            }

            // Counter-clockwise (left -> bottom): strictly backward, no wrap before first page
            if (prevIndex == 5 || delta < 0)
            {
                if (currentPage > 0)
                {
                    _pageDirection = PageScrollDirection.Backward;
                    currentPage--;
                    return true;
                }

                _pageDirection = PageScrollDirection.None;
                return false;
            }
        }

        _pageDirection = PageScrollDirection.None;
        return false;
    }

    private string FormatPageCenterLabel()
    {
        return _pageDirection switch
        {
            PageScrollDirection.Forward => "Вперёд →",
            PageScrollDirection.Backward => "← Назад",
            _ => "Страница"
        };
    }

    private string FormatPageArrowGlyph(bool isSelected, int currentPage, int totalPages)
    {
        if (totalPages <= 1)
        {
            return "—";
        }

        if (isSelected && _pageDirection == PageScrollDirection.Forward)
        {
            return "»";
        }

        if (isSelected && _pageDirection == PageScrollDirection.Backward)
        {
            return "«";
        }

        if (currentPage <= 0)
        {
            return "»";
        }

        if (currentPage >= totalPages - 1)
        {
            return "«";
        }

        return "« »";
    }

    private AudioAppEntry? GetAppAtPetalIndex(int petalIndex)
    {
        var idx = GetItemIndexForPetal(_audioApps.Count, _currentPage, petalIndex);
        return idx >= 0 ? _audioApps[idx] : null;
    }

    private void MoveWindowToCursor()
    {
        var (cursorDip, workArea) = Win32Helper.GetCursorAndWorkAreaInDips();
        var targetLeft = Math.Clamp(cursorDip.X - Center, workArea.Left, workArea.Right - CanvasSize);
        var targetTop = Math.Clamp(cursorDip.Y - Center, workArea.Top, workArea.Bottom - CanvasSize);
        Left = targetLeft;
        Top = targetTop;
    }

    private string GetMainMenuSlotAction(int index)
    {
        var slots = _settingsService.Current.MainMenuSlots;
        if (slots == null || index < 0 || index >= slots.Length)
        {
            return string.Empty;
        }
        return slots[index] ?? string.Empty;
    }

    private int FindMainMenuSlotIndex(string actionId)
    {
        var slots = _settingsService.Current.MainMenuSlots;
        if (slots == null)
        {
            return 0;
        }

        for (var i = 0; i < slots.Length; i++)
        {
            if (string.Equals(slots[i], actionId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return 0;
    }

    private (int Page, int PetalIndex) FindSettingsLocation(string? settingId)
    {
        var slots = _settingsService.Current.SettingsSlots;
        if (!string.IsNullOrEmpty(settingId))
        {
            var idx = slots.FindIndex(s => string.Equals(s, settingId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                return GetItemLocation(slots.Count, idx);
            }
        }

        var firstNonEmpty = slots.FindIndex(s => !string.IsNullOrEmpty(s));
        return GetItemLocation(slots.Count, firstNonEmpty >= 0 ? firstNonEmpty : 0);
    }

    private void EnterSettingsMenu(string? focusSettingId = null)
    {
        StopPinFollowTimer();
        SetMouseInteractive(false);
        TransitionToView(() =>
        {
            _mode = MenuViewMode.SettingsMenu;
            _pageDirection = PageScrollDirection.None;
            (_settingsPage, _selectedIndex) = FindSettingsLocation(focusSettingId);
        });
    }

    private void HandleSettingsMenuConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = FindMainMenuSlotIndex("settings");
            });
            return;
        }

        var slots = _settingsService.Current.SettingsSlots;
        var itemIdx = GetItemIndexForPetal(slots.Count, _settingsPage, _selectedIndex);
        if (itemIdx < 0 || string.IsNullOrEmpty(slots[itemIdx]))
        {
            return;
        }

        switch (slots[itemIdx])
        {
            case "position":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.PositionSettings;
                    _selectedIndex = _settingsService.Current.PositionMode == MenuPositionMode.Pinned ? 0 : 1;
                });
                break;

            case "autostart":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.AutostartSettings;
                    _selectedIndex = 0;
                });
                break;

            case "step":
                TransitionToView(() =>
                {
                    _pendingVolumeStep = Math.Clamp(_settingsService.Current.VolumeStepPercent, 1, 100);
                    _mode = MenuViewMode.VolumeStepAdjust;
                }, fanOutNewPetals: false);
                break;

            case "themes":
                EnterThemeSettings();
                break;

            case "animations":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.AnimationSettings;
                    _selectedIndex = 0;
                });
                break;

            case "trigger":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.TriggerModeSettings;
                    _selectedIndex = _settingsService.Current.OpenTriggerMode switch
                    {
                        OpenTriggerMode.SinglePress => 0,
                        OpenTriggerMode.DoublePress => 1,
                        OpenTriggerMode.Hold => 2,
                        _ => 0
                    };
                });
                break;

            case "update":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.UpdateSettings;
                    _selectedIndex = 0;
                });
                break;

            case "layout":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.LayoutMenuPicker;
                    _selectedIndex = 0;
                });
                break;

            case "apps_config":
                EnterAppsConfigMenu();
                break;

            case "folder_config":
                EnterFoldersConfigMenu();
                break;

            case "input":
                OpenInputSettingsDialog(isFirstRun: false, reopenWheelInSettings: true);
                break;
        }
    }

    public void OpenInputSettingsDialog(bool isFirstRun, bool reopenWheelInSettings = false)
    {
        if (IsVisible)
        {
            Hide();
        }

        InputHookSuspendRequested?.Invoke(true);
        try
        {
            var dlg = new InputSettingsWindow(
                _settingsService.Current.InputControlMode,
                _settingsService.Current.KeyboardBindings,
                _settingsService.Current.MouseControlEnabled,
                isFirstRun);

            var accepted = dlg.ShowDialog() == true;
            if (accepted || isFirstRun)
            {
                if (accepted)
                {
                    _settingsService.Current.InputControlMode = dlg.SelectedMode;
                    _settingsService.Current.MouseControlEnabled = dlg.SelectedMouseControlEnabled;
                    _settingsService.Current.KeyboardBindings = dlg.SelectedBindings;
                }
                _settingsService.Current.HasCompletedInputSetup = true;
                _settingsService.Save();
                InputSettingsChanged?.Invoke();
            }
        }
        finally
        {
            InputHookSuspendRequested?.Invoke(false);
        }

        if (reopenWheelInSettings)
        {
            _isClosing = false;
            _isSwitchingMenu = false;
            _mode = MenuViewMode.SettingsMenu;
            _pageDirection = PageScrollDirection.None;
            var slots = _settingsService.Current.SettingsSlots;
            var idx = slots.FindIndex(s => string.Equals(s, "input", StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                (_settingsPage, _selectedIndex) = GetItemLocation(slots.Count, idx);
            }
            else
            {
                _settingsPage = 0;
                _selectedIndex = 0;
            }
            RenderCurrentView();
            SyncMouseInteractiveState();
            Show();
            Win32Helper.BringToTopMostNoActivate(this);
        }
    }

    private QuickFolderEntry? FindQuickFolderById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return _settingsService.Current.QuickFolders.FirstOrDefault(f =>
            string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private void EnterFoldersLauncherMode()
    {
        TransitionToView(() =>
        {
            _foldersLauncherPage = 0;
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.FoldersLauncher;
            var slots = _settingsService.Current.QuickFolderSlots;
            var firstNonEmpty = slots.FindIndex(s => !string.IsNullOrEmpty(s));
            if (firstNonEmpty >= 0)
            {
                (_foldersLauncherPage, _selectedIndex) = GetItemLocation(slots.Count, firstNonEmpty);
            }
            else
            {
                _selectedIndex = BackPetalIndex;
            }
        });
    }

    private void HandleFoldersLauncherConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = FindMainMenuSlotIndex("folder");
            });
            return;
        }

        var slots = _settingsService.Current.QuickFolderSlots;
        if (NeedsPaging(slots.Count) && _selectedIndex == PageScrollPetalIndex)
        {
            return;
        }

        var slotIdx = GetItemIndexForPetal(slots.Count, _foldersLauncherPage, _selectedIndex);
        if (slotIdx >= 0)
        {
            var folder = FindQuickFolderById(slots[slotIdx]);
            if (folder != null)
            {
                CloseMenu();
                LaunchFolderInExplorer(folder.FolderPath);
            }
        }
    }

    private void EnterFoldersConfigMenu(string? focusFolderId = null)
    {
        TransitionToView(() =>
        {
            _foldersConfigPage = 0;
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.FoldersConfigMenu;
            _editingFolderId = null;

            var folders = _settingsService.Current.QuickFolders;
            var totalItems = 1 + folders.Count;
            if (!string.IsNullOrWhiteSpace(focusFolderId))
            {
                var folderIdx = folders.FindIndex(f => string.Equals(f.Id, focusFolderId, StringComparison.OrdinalIgnoreCase));
                if (folderIdx >= 0)
                {
                    (_foldersConfigPage, _selectedIndex) = GetItemLocation(totalItems, folderIdx + 1);
                    return;
                }
            }

            _selectedIndex = 0;
        });
    }

    private void HandleFoldersConfigConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("folder_config");
            return;
        }

        var folders = _settingsService.Current.QuickFolders;
        var totalItems = 1 + folders.Count;
        if (NeedsPaging(totalItems) && _selectedIndex == PageScrollPetalIndex)
        {
            return;
        }

        var itemIdx = GetItemIndexForPetal(totalItems, _foldersConfigPage, _selectedIndex);
        if (itemIdx == 0)
        {
            var selectedPath = ShowFolderBrowserDialog("Добавить папку в колесо");
            string? addedId = null;
            if (!string.IsNullOrWhiteSpace(selectedPath))
            {
                var entry = new QuickFolderEntry
                {
                    Name = SettingsService.ExtractFolderName(selectedPath),
                    FolderPath = selectedPath
                };
                _settingsService.Current.QuickFolders.Add(entry);
                _settingsService.Save();
                addedId = entry.Id;
            }
            ReopenWheelIntoFoldersConfig(addedId);
            return;
        }

        if (itemIdx > 0 && itemIdx - 1 < folders.Count)
        {
            var target = folders[itemIdx - 1];
            TransitionToView(() =>
            {
                _editingFolderId = target.Id;
                _mode = MenuViewMode.FolderEntrySettings;
                _selectedIndex = 0;
            });
        }
    }

    private void HandleFolderEntrySettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterFoldersConfigMenu(_editingFolderId);
            return;
        }

        var folder = FindQuickFolderById(_editingFolderId);
        if (folder == null)
        {
            EnterFoldersConfigMenu();
            return;
        }

        if (_selectedIndex == 0)
        {
            var selectedPath = ShowFolderBrowserDialog("Заменить папку", folder.FolderPath);
            if (!string.IsNullOrWhiteSpace(selectedPath))
            {
                folder.FolderPath = selectedPath;
                folder.Name = SettingsService.ExtractFolderName(selectedPath);
                _settingsService.Save();
            }

            _isClosing = false;
            _isSwitchingMenu = false;
            _mode = MenuViewMode.FolderEntrySettings;
            _editingFolderId = folder.Id;
            _selectedIndex = 0;
            RenderCurrentView();
            SyncMouseInteractiveState();
            Show();
            Win32Helper.BringToTopMostNoActivate(this);
        }
        else if (_selectedIndex == 1)
        {
            _settingsService.Current.QuickFolders.Remove(folder);
            _settingsService.Save();
            EnterFoldersConfigMenu();
        }
    }

    private void ReopenWheelIntoFoldersConfig(string? focusFolderId)
    {
        _isClosing = false;
        _isSwitchingMenu = false;
        _mode = MenuViewMode.FoldersConfigMenu;
        _pageDirection = PageScrollDirection.None;
        var totalItems = 1 + _settingsService.Current.QuickFolders.Count;

        if (!string.IsNullOrEmpty(focusFolderId))
        {
            var idx = _settingsService.Current.QuickFolders.FindIndex(f =>
                string.Equals(f.Id, focusFolderId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                (_foldersConfigPage, _selectedIndex) = GetItemLocation(totalItems, idx + 1);
            }
            else
            {
                _foldersConfigPage = 0;
                _selectedIndex = 0;
            }
        }
        else
        {
            _foldersConfigPage = 0;
            _selectedIndex = 0;
        }

        RenderCurrentView();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    private string? ShowFolderBrowserDialog(string title, string? initialPath = null)
    {
        Hide();

        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = title,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };

        if (!string.IsNullOrWhiteSpace(initialPath) && System.IO.Directory.Exists(initialPath))
        {
            dialog.SelectedPath = initialPath;
        }

        return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK &&
               !string.IsNullOrWhiteSpace(dialog.SelectedPath)
            ? dialog.SelectedPath
            : null;
    }

    private static void LaunchFolderInExplorer(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore explorer launch errors gracefully.
        }
    }

    private LauncherAppEntry? FindLauncherAppById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return _settingsService.Current.LauncherApps.FirstOrDefault(a =>
            string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private void EnterAppsLauncherMode()
    {
        TransitionToView(() =>
        {
            _appsLauncherPage = 0;
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.AppsLauncher;
            var slots = _settingsService.Current.LauncherAppSlots;
            var firstNonEmpty = slots.FindIndex(s => !string.IsNullOrEmpty(s));
            if (firstNonEmpty >= 0)
            {
                (_appsLauncherPage, _selectedIndex) = GetItemLocation(slots.Count, firstNonEmpty);
            }
            else
            {
                _selectedIndex = BackPetalIndex;
            }
        });
    }

    private void HandleAppsLauncherConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = FindMainMenuSlotIndex("apps");
            });
            return;
        }

        var slots = _settingsService.Current.LauncherAppSlots;
        var slotIdx = GetItemIndexForPetal(slots.Count, _appsLauncherPage, _selectedIndex);
        if (slotIdx < 0)
        {
            return;
        }

        var app = FindLauncherAppById(slots[slotIdx]);
        if (app != null)
        {
            CloseMenu();
            AppLauncherService.Launch(app);
        }
    }

    private void EnterAppsConfigMenu(string? focusAppId = null)
    {
        TransitionToView(() =>
        {
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.AppsConfigMenu;
            var totalItems = 1 + _settingsService.Current.LauncherApps.Count;

            if (!string.IsNullOrEmpty(focusAppId))
            {
                var appIdx = _settingsService.Current.LauncherApps.FindIndex(a =>
                    string.Equals(a.Id, focusAppId, StringComparison.OrdinalIgnoreCase));
                if (appIdx >= 0)
                {
                    (_appsConfigPage, _selectedIndex) = GetItemLocation(totalItems, appIdx + 1);
                    return;
                }
            }

            _appsConfigPage = 0;
            _selectedIndex = 0;
        });
    }

    private void HandleAppsConfigConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("apps_config");
            return;
        }

        var totalItems = 1 + _settingsService.Current.LauncherApps.Count;
        var itemIdx = GetItemIndexForPetal(totalItems, _appsConfigPage, _selectedIndex);
        if (itemIdx < 0)
        {
            return;
        }

        if (itemIdx == 0)
        {
            OpenAppPickerToAdd();
            return;
        }

        var appIndex = itemIdx - 1;
        if (appIndex >= 0 && appIndex < _settingsService.Current.LauncherApps.Count)
        {
            var app = _settingsService.Current.LauncherApps[appIndex];
            TransitionToView(() =>
            {
                _editingAppId = app.Id;
                _mode = MenuViewMode.AppEntrySettings;
                _selectedIndex = 0;
            });
        }
    }

    private void OpenAppPickerToAdd()
    {
        Hide();
        var picker = new AppPickerWindow("Добавить приложение в колесо");
        var picked = picker.ShowDialog() == true && !string.IsNullOrWhiteSpace(picker.SelectedTargetPath);

        string? addedId = null;
        if (picked)
        {
            var entry = new LauncherAppEntry
            {
                Name = picker.SelectedName ?? System.IO.Path.GetFileNameWithoutExtension(picker.SelectedTargetPath!),
                TargetPath = picker.SelectedTargetPath!,
                IconPath = picker.SelectedIconPath,
                RunAsAdmin = false
            };
            _settingsService.Current.LauncherApps.Add(entry);
            _settingsService.Save();
            addedId = entry.Id;
        }

        ReopenWheelIntoAppsConfig(addedId);
    }

    private void OpenAppPickerToReplace(LauncherAppEntry target)
    {
        Hide();
        var picker = new AppPickerWindow($"Заменить «{target.Name}»");
        if (picker.ShowDialog() == true && !string.IsNullOrWhiteSpace(picker.SelectedTargetPath))
        {
            target.Name = picker.SelectedName ?? System.IO.Path.GetFileNameWithoutExtension(picker.SelectedTargetPath);
            target.TargetPath = picker.SelectedTargetPath;
            target.IconPath = picker.SelectedIconPath;
            _settingsService.Save();
        }

        _isClosing = false;
        _isSwitchingMenu = false;
        _mode = MenuViewMode.AppEntrySettings;
        _editingAppId = target.Id;
        _selectedIndex = 0;
        RenderCurrentView();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    private void ReopenWheelIntoAppsConfig(string? focusAppId)
    {
        _isClosing = false;
        _isSwitchingMenu = false;
        _mode = MenuViewMode.AppsConfigMenu;
        _pageDirection = PageScrollDirection.None;
        var totalItems = 1 + _settingsService.Current.LauncherApps.Count;

        if (!string.IsNullOrEmpty(focusAppId))
        {
            var idx = _settingsService.Current.LauncherApps.FindIndex(a =>
                string.Equals(a.Id, focusAppId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                (_appsConfigPage, _selectedIndex) = GetItemLocation(totalItems, idx + 1);
            }
            else
            {
                _appsConfigPage = 0;
                _selectedIndex = 0;
            }
        }
        else
        {
            _appsConfigPage = 0;
            _selectedIndex = 0;
        }

        RenderCurrentView();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    private void HandleAppEntrySettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterAppsConfigMenu(_editingAppId);
            return;
        }

        var app = FindLauncherAppById(_editingAppId);
        if (app == null)
        {
            EnterAppsConfigMenu();
            return;
        }

        if (_selectedIndex == 0)
        {
            app.RunAsAdmin = !app.RunAsAdmin;
            _settingsService.Save();
            UpdateCenterText();
        }
        else if (_selectedIndex == 1)
        {
            OpenAppPickerToReplace(app);
        }
        else if (_selectedIndex == 2)
        {
            _settingsService.Current.LauncherApps.RemoveAll(a =>
                string.Equals(a.Id, app.Id, StringComparison.OrdinalIgnoreCase));
            _settingsService.Save();
            _editingAppId = null;
            EnterAppsConfigMenu();
        }
    }

    private void HandleLayoutMenuPickerConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("layout");
            return;
        }

        if (_selectedIndex == 0)
        {
            EnterLayoutEditor(EditableMenuTarget.MainMenu);
        }
        else if (_selectedIndex == 1)
        {
            EnterLayoutEditor(EditableMenuTarget.SettingsMenu);
        }
        else if (_selectedIndex == 2 && _settingsService.Current.LauncherApps.Count > 0)
        {
            EnterLayoutEditor(EditableMenuTarget.AppsLauncher);
        }
        else if (_selectedIndex == 3 && _settingsService.Current.QuickFolders.Count > 0)
        {
            EnterLayoutEditor(EditableMenuTarget.FoldersLauncher);
        }
    }

    private void EnterLayoutEditor(EditableMenuTarget target)
    {
        TransitionToView(() =>
        {
            _editorTarget = target;
            _editorDraftSlots = target switch
            {
                EditableMenuTarget.MainMenu => new List<string>(_settingsService.Current.MainMenuSlots),
                EditableMenuTarget.SettingsMenu => new List<string>(_settingsService.Current.SettingsSlots),
                EditableMenuTarget.AppsLauncher => new List<string>(_settingsService.Current.LauncherAppSlots),
                EditableMenuTarget.FoldersLauncher => new List<string>(_settingsService.Current.QuickFolderSlots),
                _ => new List<string>()
            };
            _editorPage = 0;
            _editorPickedGlobalIndex = -1;
            _editorIsDragging = false;
            _editorDragHoverPetal = -1;
            _selectedIndex = -1;
            _mode = MenuViewMode.LayoutEditor;
            SetMouseInteractive(true);
        });
    }

    private void SaveAndExitLayoutEditor()
    {
        if (_editorTarget == EditableMenuTarget.MainMenu)
        {
            _settingsService.Current.MainMenuSlots = _editorDraftSlots.Take(8).ToArray();
        }
        else if (_editorTarget == EditableMenuTarget.SettingsMenu)
        {
            _settingsService.Current.SettingsSlots = new List<string>(_editorDraftSlots);
        }
        else if (_editorTarget == EditableMenuTarget.AppsLauncher)
        {
            _settingsService.Current.LauncherAppSlots = new List<string>(_editorDraftSlots);
        }
        else if (_editorTarget == EditableMenuTarget.FoldersLauncher)
        {
            _settingsService.Current.QuickFolderSlots = new List<string>(_editorDraftSlots);
        }

        _settingsService.Save();
        ExitLayoutEditorToPicker();
    }

    private void CancelLayoutEditor()
    {
        ExitLayoutEditorToPicker();
    }

    private void ExitLayoutEditorToPicker()
    {
        SetMouseInteractive(false);
        _editorPickedGlobalIndex = -1;
        _editorIsDragging = false;
        _editorDragHoverPetal = -1;

        var focusIdx = _editorTarget switch
        {
            EditableMenuTarget.MainMenu => 0,
            EditableMenuTarget.SettingsMenu => 1,
            EditableMenuTarget.AppsLauncher => 2,
            EditableMenuTarget.FoldersLauncher => 3,
            _ => 0
        };
        TransitionToView(() =>
        {
            _mode = MenuViewMode.LayoutMenuPicker;
            _selectedIndex = focusIdx;
            SyncMouseInteractiveState();
        });
    }

    private void SyncMouseInteractiveState()
    {
        var shouldBeInteractive =
            _mode == MenuViewMode.LayoutEditor ||
            (IsMouseWheelNavigationActive && !(_mode == MenuViewMode.PinPositionPicker && _isPlacingPinned));
        SetMouseInteractive(shouldBeInteractive);
    }

    private void SetMouseInteractive(bool enabled)
    {
        if (!enabled && MenuCanvas.IsMouseCaptured)
        {
            MenuCanvas.ReleaseMouseCapture();
        }

        if (_lastMouseInteractive == enabled)
        {
            return;
        }

        _lastMouseInteractive = enabled;
        MenuCanvas.Background = enabled
            ? HitTestCaptureBrush
            : System.Windows.Media.Brushes.Transparent;
        Win32Helper.SetOverlayClickThrough(this, clickThrough: !enabled);
    }

    private int GetEditorPageCount()
    {
        if (_editorTarget == EditableMenuTarget.MainMenu)
        {
            return 1;
        }

        return GetPageCount(_editorDraftSlots.Count);
    }

    private int MapEditorPetalToGlobalSlot(int petalIndex)
    {
        if (petalIndex < 0 || petalIndex >= PetalCount)
        {
            return -1;
        }

        if (_editorTarget == EditableMenuTarget.MainMenu)
        {
            return petalIndex;
        }

        if (petalIndex == BackPetalIndex || (NeedsPaging(_editorDraftSlots.Count) && petalIndex == PageScrollPetalIndex))
        {
            return -1;
        }

        return GetItemIndexForPetal(_editorDraftSlots.Count, _editorPage, petalIndex);
    }

    private int HitTestEditorPetal(System.Windows.Point pos)
    {
        var dx = pos.X - Center;
        var dy = pos.Y - Center;
        var dist = Math.Sqrt((dx * dx) + (dy * dy));
        var cfg = _theme.Config;
        if (dist < cfg.CenterCircleRadius * 0.75 || dist > cfg.PetalOuterRadius + 24.0)
        {
            return -1;
        }

        var angle = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        var shifted = ((angle + 90.0 + 22.5) % 360.0 + 360.0) % 360.0;
        return (int)(shifted / 45.0) % 8;
    }

    private void MenuCanvas_EditorMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_isClosing || _isSwitchingMenu)
        {
            return;
        }

        if (_mode != MenuViewMode.LayoutEditor)
        {
            if (!IsMouseWheelNavigationActive)
            {
                return;
            }

            if (_mode is MenuViewMode.AppVolumeAdjust or MenuViewMode.VolumeStepAdjust)
            {
                HandleConfirmPress();
                return;
            }

            var wheelPos = e.GetPosition(MenuCanvas);
            var wheelPetal = HitTestEditorPetal(wheelPos);
            if (wheelPetal < 0)
            {
                return;
            }

            if (_mode == MenuViewMode.PinPositionPicker && !_isPlacingPinned && wheelPetal != 0 && wheelPetal != 1)
            {
                return;
            }

            if (wheelPetal == PageScrollPetalIndex && TryClickPageScrollPetal())
            {
                return;
            }

            _selectedIndex = wheelPetal;
            HandleConfirmPress();
            return;
        }

        var pos = e.GetPosition(MenuCanvas);
        var petal = HitTestEditorPetal(pos);
        var globalIdx = MapEditorPetalToGlobalSlot(petal);
        if (globalIdx < 0)
        {
            return;
        }

        // If an item was already picked up by click (e.g. from another page), drop/swap it here!
        if (_editorPickedGlobalIndex >= 0 && !_editorIsDragging)
        {
            if (_editorPickedGlobalIndex != globalIdx)
            {
                SwapEditorSlots(_editorPickedGlobalIndex, globalIdx);
            }
            _editorPickedGlobalIndex = -1;
            RenderCurrentView();
            return;
        }

        // Only start dragging / picking up if the clicked slot actually has an item.
        if (string.IsNullOrEmpty(_editorDraftSlots[globalIdx]))
        {
            return;
        }

        _editorPickedGlobalIndex = globalIdx;
        _editorDragStart = pos;
        _editorLastMousePos = pos;
        _editorIsDragging = false;
        _editorDragHoverPetal = petal;
        MenuCanvas.CaptureMouse();
        RenderCurrentView();
    }

    private void MenuCanvas_EditorMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_mode != MenuViewMode.LayoutEditor)
        {
            if (!IsMouseWheelNavigationActive || _isClosing || _isSwitchingMenu)
            {
                return;
            }

            if (_mode is MenuViewMode.AppVolumeAdjust or MenuViewMode.VolumeStepAdjust ||
                (_mode == MenuViewMode.PinPositionPicker && _isPlacingPinned))
            {
                return;
            }

            var wheelPos = e.GetPosition(MenuCanvas);
            var hoveredPetal = HitTestEditorPetal(wheelPos);
            if (hoveredPetal < 0 || hoveredPetal == _selectedIndex)
            {
                return;
            }

            if (_mode == MenuViewMode.PinPositionPicker && !_isPlacingPinned && hoveredPetal != 0 && hoveredPetal != 1)
            {
                return;
            }

            if (hoveredPetal != BackPetalIndex)
            {
                DisarmBackConfirmation();
            }

            _selectedIndex = hoveredPetal;
            UpdatePetalSelectionVisuals(animate: true);
            return;
        }

        if (_editorPickedGlobalIndex < 0 || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var pos = e.GetPosition(MenuCanvas);
        _editorLastMousePos = pos;
        if (!_editorIsDragging &&
            (Math.Abs(pos.X - _editorDragStart.X) > 4 || Math.Abs(pos.Y - _editorDragStart.Y) > 4))
        {
            _editorIsDragging = true;
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], pos);
        }

        if (_editorIsDragging)
        {
            UpdateEditorDragGhost(pos);
            var hovered = HitTestEditorPetal(pos);
            var validTarget = MapEditorPetalToGlobalSlot(hovered) >= 0 ? hovered : -1;
            if (validTarget != _editorDragHoverPetal)
            {
                _editorDragHoverPetal = validTarget;
                UpdateEditorDropHighlight();
            }
        }
    }

    private void MenuCanvas_EditorMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_mode != MenuViewMode.LayoutEditor)
        {
            return;
        }

        if (MenuCanvas.IsMouseCaptured)
        {
            MenuCanvas.ReleaseMouseCapture();
        }

        if (_editorIsDragging && _editorPickedGlobalIndex >= 0)
        {
            var pos = e.GetPosition(MenuCanvas);
            var targetPetal = HitTestEditorPetal(pos);
            var targetGlobal = MapEditorPetalToGlobalSlot(targetPetal);
            if (targetGlobal >= 0 && targetGlobal != _editorPickedGlobalIndex)
            {
                SwapEditorSlots(_editorPickedGlobalIndex, targetGlobal);
            }

            _editorIsDragging = false;
            _editorPickedGlobalIndex = -1;
            _editorDragHoverPetal = -1;
            RemoveEditorDragGhost();
            RenderCurrentView();
        }
    }

    private void MenuCanvas_WheelMouseRightDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsMouseWheelNavigationActive || _isClosing || _isSwitchingMenu || _mode == MenuViewMode.LayoutEditor)
        {
            return;
        }

        HandleEscape();
    }

    private void MenuCanvas_WheelMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!IsMouseWheelNavigationActive || _isClosing || _isSwitchingMenu || e.Delta == 0)
        {
            return;
        }

        if (_mode is MenuViewMode.AppVolumeAdjust or MenuViewMode.VolumeStepAdjust)
        {
            HandleRotate(e.Delta > 0 ? 1 : -1);
            return;
        }

        if (_mode == MenuViewMode.LayoutEditor)
        {
            HandleRotate(e.Delta < 0 ? 1 : -1);
            return;
        }

        if (TryStepPageByWheel(e.Delta < 0 ? 1 : -1))
        {
            return;
        }

        HandleRotate(e.Delta < 0 ? 1 : -1);
    }

    private bool TryClickPageScrollPetal()
    {
        return _mode switch
        {
            MenuViewMode.MixerApps => StepPageForClick(_audioApps.Count, ref _currentPage),
            MenuViewMode.SettingsMenu => StepPageForClick(_settingsService.Current.SettingsSlots.Count, ref _settingsPage),
            MenuViewMode.ThemeSettings => StepPageForClick(_themePacks.Count, ref _themePage),
            MenuViewMode.AppsLauncher => StepPageForClick(_settingsService.Current.LauncherAppSlots.Count, ref _appsLauncherPage),
            MenuViewMode.AppsConfigMenu => StepPageForClick(1 + _settingsService.Current.LauncherApps.Count, ref _appsConfigPage),
            MenuViewMode.FoldersLauncher => StepPageForClick(_settingsService.Current.QuickFolderSlots.Count, ref _foldersLauncherPage),
            MenuViewMode.FoldersConfigMenu => StepPageForClick(1 + _settingsService.Current.QuickFolders.Count, ref _foldersConfigPage),
            _ => false
        };
    }

    private bool StepPageForClick(int totalItems, ref int currentPage)
    {
        if (!NeedsPaging(totalItems))
        {
            return false;
        }

        var totalPages = GetPageCount(totalItems);
        if (totalPages <= 1)
        {
            return false;
        }

        // Advance forward until last page, then step backward when clicking the « indicator.
        if (currentPage < totalPages - 1)
        {
            currentPage++;
            _pageDirection = PageScrollDirection.Forward;
        }
        else
        {
            currentPage--;
            _pageDirection = PageScrollDirection.Backward;
        }

        _selectedIndex = PageScrollPetalIndex;
        RenderCurrentView(animateSelection: false);
        return true;
    }

    private bool TryStepPageByWheel(int step)
    {
        return _mode switch
        {
            MenuViewMode.MixerApps => StepPageClamped(_audioApps.Count, ref _currentPage, step),
            MenuViewMode.SettingsMenu => StepPageClamped(_settingsService.Current.SettingsSlots.Count, ref _settingsPage, step),
            MenuViewMode.ThemeSettings => StepPageClamped(_themePacks.Count, ref _themePage, step),
            MenuViewMode.AppsLauncher => StepPageClamped(_settingsService.Current.LauncherAppSlots.Count, ref _appsLauncherPage, step),
            MenuViewMode.AppsConfigMenu => StepPageClamped(1 + _settingsService.Current.LauncherApps.Count, ref _appsConfigPage, step),
            MenuViewMode.FoldersLauncher => StepPageClamped(_settingsService.Current.QuickFolderSlots.Count, ref _foldersLauncherPage, step),
            MenuViewMode.FoldersConfigMenu => StepPageClamped(1 + _settingsService.Current.QuickFolders.Count, ref _foldersConfigPage, step),
            _ => false
        };
    }

    private bool StepPageClamped(int totalItems, ref int currentPage, int step)
    {
        if (!NeedsPaging(totalItems))
        {
            return false;
        }

        var totalPages = GetPageCount(totalItems);
        if (totalPages <= 1)
        {
            return false;
        }

        var next = Math.Clamp(currentPage + step, 0, totalPages - 1);
        if (next != currentPage)
        {
            currentPage = next;
            _pageDirection = step > 0 ? PageScrollDirection.Forward : PageScrollDirection.Backward;
            RenderCurrentView(animateSelection: false);
        }
        return true;
    }

    private void SwapEditorSlots(int idxA, int idxB)
    {
        if (idxA < 0 || idxA >= _editorDraftSlots.Count || idxB < 0 || idxB >= _editorDraftSlots.Count)
        {
            return;
        }

        (_editorDraftSlots[idxA], _editorDraftSlots[idxB]) = (_editorDraftSlots[idxB], _editorDraftSlots[idxA]);
    }

    private void CreateEditorDragGhost(string itemId, System.Windows.Point pos)
    {
        RemoveEditorDragGhost();

        FrameworkElement ghostVisual;
        if (_editorTarget == EditableMenuTarget.AppsLauncher)
        {
            var app = FindLauncherAppById(itemId);
            ghostVisual = CreateLauncherAppVisual(app, _theme.ActiveTextBrush, 20.0);
        }
        else if (_editorTarget == EditableMenuTarget.FoldersLauncher)
        {
            ghostVisual = _icons.GetIcon("folder", _theme.ActiveTextBrush, 18.0);
        }
        else
        {
            var iconName = ResolveEditorItemIconName(itemId);
            ghostVisual = _icons.GetIcon(iconName, _theme.ActiveTextBrush, 18.0);
        }

        var ghost = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = _theme.ActiveSurfaceBrush,
            BorderBrush = _theme.ActiveBorderBrush,
            BorderThickness = new Thickness(2),
            IsHitTestVisible = false,
            Child = ghostVisual
        };
        System.Windows.Controls.Panel.SetZIndex(ghost, 20);
        Canvas.SetLeft(ghost, pos.X - 17);
        Canvas.SetTop(ghost, pos.Y - 17);
        MenuCanvas.Children.Add(ghost);
        _editorDragGhost = ghost;
    }

    private void UpdateEditorDragGhost(System.Windows.Point pos)
    {
        if (_editorDragGhost == null)
        {
            return;
        }

        Canvas.SetLeft(_editorDragGhost, pos.X - 17);
        Canvas.SetTop(_editorDragGhost, pos.Y - 17);
    }

    private void RemoveEditorDragGhost()
    {
        if (_editorDragGhost != null)
        {
            MenuCanvas.Children.Remove(_editorDragGhost);
            _editorDragGhost = null;
        }
    }

    private void UpdateEditorDropHighlight()
    {
        if (_editorDropHighlightPath == null)
        {
            return;
        }

        if (_editorDragHoverPetal < 0)
        {
            _editorDropHighlightPath.Visibility = Visibility.Collapsed;
            return;
        }

        var cfg = _theme.Config;
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - cfg.PetalGapDegrees;
        var midAngle = -90.0 + (_editorDragHoverPetal * sectorAngle);
        var startAngle = midAngle - (sweepAngle / 2.0);
        var endAngle = midAngle + (sweepAngle / 2.0);

        _editorDropHighlightPath.Data = RadialGeometry.CreateAnnularSector(
            Center,
            cfg.PetalInnerRadius,
            cfg.PetalOuterRadius,
            startAngle,
            endAngle,
            cfg.PetalCornerRadius);
        _editorDropHighlightPath.Visibility = Visibility.Visible;
    }

    private static string ResolveEditorItemIconName(string itemId)
    {
        if (SettingsCatalog.TryGetValue(itemId, out var entry))
        {
            return entry.IconName;
        }

        return itemId;
    }

    private void HandleUpdateSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("update");
            return;
        }

        if (_selectedIndex == 0)
        {
            if (_updateService.Status == UpdateStatus.UpdateAvailable)
            {
                _ = _updateService.DownloadAndInstallAsync(() => Dispatcher.BeginInvoke(_requestAppShutdown));
            }
            else if (_updateService.Status != UpdateStatus.Checking &&
                     _updateService.Status != UpdateStatus.Downloading &&
                     _updateService.Status != UpdateStatus.Installing)
            {
                _ = _updateService.CheckForUpdatesAsync();
            }
        }
        else if (_selectedIndex == 1)
        {
            _settingsService.Current.AutoUpdateEnabled = !_settingsService.Current.AutoUpdateEnabled;
            _settingsService.Save();
            UpdateCenterText();
        }
    }

    private void HandleTriggerModeSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("trigger");
            return;
        }

        var nextMode = _selectedIndex switch
        {
            0 => (OpenTriggerMode?)OpenTriggerMode.SinglePress,
            1 => OpenTriggerMode.DoublePress,
            2 => OpenTriggerMode.Hold,
            _ => null
        };

        if (nextMode.HasValue)
        {
            _settingsService.Current.OpenTriggerMode = nextMode.Value;
            _settingsService.Save();
            UpdateCenterText();
        }
    }

    private void HandleAnimationSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("animations");
            return;
        }

        if (_selectedIndex == 0)
        {
            _settingsService.Current.OpenCloseAnimationEnabled = !_settingsService.Current.OpenCloseAnimationEnabled;
            _settingsService.Save();
            UpdateCenterText();
        }
        else if (_selectedIndex == 1)
        {
            _settingsService.Current.PetalHoverPopAnimationEnabled = !_settingsService.Current.PetalHoverPopAnimationEnabled;
            _settingsService.Save();
            UpdatePetalSelectionVisuals(animate: CanAnimatePetalPop);
        }
    }

    private void EnterThemeSettings()
    {
        TransitionToView(() =>
        {
            _themePacks = _theme.GetAvailableThemePacks();
            _pageDirection = PageScrollDirection.None;
            var activeIdx = _themePacks.FindIndex(p =>
                string.Equals(p.Name, _theme.ActiveThemeName, StringComparison.OrdinalIgnoreCase));
            if (activeIdx >= 0)
            {
                (_themePage, _selectedIndex) = GetItemLocation(_themePacks.Count, activeIdx);
            }
            else
            {
                _themePage = 0;
                _selectedIndex = 0;
            }

            _mode = MenuViewMode.ThemeSettings;
        });
    }

    private void HandleThemeSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("themes");
            return;
        }

        var pack = GetThemePackAtPetalIndex(_selectedIndex);
        if (pack == null)
        {
            return;
        }

        _theme.ApplyTheme(pack.Name);
        _settingsService.Current.ActiveTheme = _theme.ActiveThemeName;
        _settingsService.Save();
        RenderCurrentView();
    }

    private ThemePackInfo? GetThemePackAtPetalIndex(int petalIndex)
    {
        var idx = GetItemIndexForPetal(_themePacks.Count, _themePage, petalIndex);
        return idx >= 0 ? _themePacks[idx] : null;
    }

    private void HandleAutostartSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("autostart");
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
            EnterSettingsMenu("position");
        }
        else if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("position");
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
            EnterSettingsMenu("position");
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
        if (!_isClosing)
        {
            SyncMouseInteractiveState();
        }

        _dialArcPath = null;
        _dialFullRing = null;
        _dialValueBlock = null;
        MenuCanvas.Children.Clear();
        _petalSlots = new PetalVisualSlot?[PetalCount];
        _centerContainer = null;
        _centerScale = null;
        _centerTitleBlock = null;
        _centerSubtitleBlock = null;
        _editorDropHighlightPath = null;
        _editorDragGhost = null;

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

            case MenuViewMode.ThemeSettings:
                BuildThemeSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.AnimationSettings:
                BuildAnimationSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.TriggerModeSettings:
                BuildTriggerModeSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.UpdateSettings:
                BuildUpdateSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.LayoutMenuPicker:
                BuildLayoutMenuPicker();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.LayoutEditor:
                BuildLayoutEditor();
                UpdatePetalSelectionVisuals(animate: false);
                break;

            case MenuViewMode.AppsLauncher:
                BuildAppsLauncher();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.AppsConfigMenu:
                BuildAppsConfigMenu();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.AppEntrySettings:
                BuildAppEntrySettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.FoldersLauncher:
                BuildFoldersLauncher();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.FoldersConfigMenu:
                BuildFoldersConfigMenu();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.FolderEntrySettings:
                BuildFolderEntrySettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;
        }
    }

    private void UpdatePetalSelectionVisuals(bool animate)
    {
        var allowMotion = animate && CanAnimatePetalPop;
        var popDist = _settingsService.Current.PetalHoverPopAnimationEnabled
            ? _theme.Config.SelectedPopOutDistance
            : 0.0;
        var slideDuration = new Duration(TimeSpan.FromMilliseconds(_theme.Config.SlideDurationMs));

        for (var i = 0; i < PetalCount; i++)
        {
            var slot = _petalSlots[i];
            if (slot == null)
            {
                continue;
            }

            var isSelected = i == _selectedIndex;
            var (fill, stroke, fg, thickness) = ResolvePetalPalette(i, isSelected, slot.IsEmpty);
            var isArmedBack = _mode == MenuViewMode.MixerApps && i == BackPetalIndex && _backArmed;
            var isPinConfirmHighlight = _mode == MenuViewMode.PinPositionPicker && !_isPlacingPinned && isSelected && (i == 0 || i == 1);

            var customPetal = _theme.GetCustomPetalImage(i, isSelected, out var shouldRotate);
            if (customPetal != null)
            {
                slot.CustomPetalImage.Source = customPetal;
                slot.CustomPetalImage.Opacity = slot.IsEmpty && !isSelected ? 0.45 : 1.0;
                slot.CustomPetalImage.Visibility = Visibility.Visible;
                slot.CustomPetalRotate.Angle = shouldRotate ? (slot.MidAngleDegrees + 90.0) : 0.0;

                if (isArmedBack || isPinConfirmHighlight)
                {
                    // Show a crisp translucent semantic color tint (red/green) over the custom petal
                    // so double-press back warning and confirm/cancel cues are unmistakable in any theme.
                    var tintColor = fill.Color;
                    var overlayBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xA6, tintColor.R, tintColor.G, tintColor.B));
                    overlayBrush.Freeze();

                    slot.SectorPath.Fill = overlayBrush;
                    slot.SectorPath.Stroke = fill;
                    slot.SectorPath.StrokeThickness = 2.5;
                    slot.SectorPath.Visibility = Visibility.Visible;
                }
                else
                {
                    slot.SectorPath.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                slot.CustomPetalImage.Visibility = Visibility.Collapsed;
                slot.SectorPath.Visibility = Visibility.Visible;
                slot.SectorPath.Fill = fill;
                slot.SectorPath.Stroke = stroke;
                slot.SectorPath.StrokeThickness = thickness;
            }

            System.Windows.Controls.Panel.SetZIndex(slot.Container, isSelected ? 2 : 0);
            slot.ApplyStyle?.Invoke(isSelected, fg);

            var targetOffset = isSelected ? popDist : 0.0;
            var targetX = slot.UnitX * targetOffset;
            var targetY = slot.UnitY * targetOffset;

            if (allowMotion)
            {
                slot.Container.BeginAnimation(OpacityProperty, null);
                slot.Container.Opacity = 1.0;
                slot.Transform.BeginAnimation(
                    TranslateTransform.XProperty,
                    new DoubleAnimation(targetX, slideDuration) { EasingFunction = PetalSlideEase });
                slot.Transform.BeginAnimation(
                    TranslateTransform.YProperty,
                    new DoubleAnimation(targetY, slideDuration) { EasingFunction = PetalSlideEase });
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
        var activeThickness = _theme.Config.ActiveBorderThickness;
        var normalThickness = _theme.Config.BorderThickness;

        if (_mode == MenuViewMode.MixerApps && index == BackPetalIndex && _backArmed)
        {
            return (_theme.DangerBrush, _theme.ActiveBorderBrush, _theme.TextBrush, activeThickness);
        }

        if (_mode == MenuViewMode.PinPositionPicker && !_isPlacingPinned && isSelected)
        {
            if (index == 0)
            {
                return (_theme.ConfirmBrush, _theme.ActiveBorderBrush, _theme.ActiveTextBrush, activeThickness);
            }
            if (index == 1)
            {
                return (_theme.DangerBrush, _theme.ActiveBorderBrush, _theme.TextBrush, activeThickness);
            }
        }

        if (isSelected)
        {
            return (_theme.ActiveSurfaceBrush, _theme.ActiveBorderBrush, _theme.ActiveTextBrush, activeThickness);
        }

        if (isEmpty)
        {
            return (_theme.DimSurfaceBrush, _theme.DimBorderBrush, _theme.MutedTextBrush, Math.Max(0.75, normalThickness - 0.25));
        }

        return (_theme.SurfaceBrush, _theme.BorderBrush, _theme.TextBrush, normalThickness);
    }

    private void UpdateCenterText()
    {
        if (_centerTitleBlock == null || _centerSubtitleBlock == null)
        {
            return;
        }

        var (title, subtitle) = GetCurrentCenterReadout();

        ApplyFittedCenterTitle(title);
        _centerTitleBlock.Visibility = string.IsNullOrWhiteSpace(title)
            ? Visibility.Collapsed
            : Visibility.Visible;

        _centerSubtitleBlock.Text = subtitle ?? string.Empty;
        _centerSubtitleBlock.Visibility = string.IsNullOrWhiteSpace(subtitle)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ApplyFittedCenterTitle(string title)
    {
        if (_centerTitleBlock == null)
        {
            return;
        }

        var maxWidth = (_theme.Config.CenterCircleRadius * 2.0) - 10.0;
        var baseSize = _theme.Config.CenterTitleFontSize;
        var hasSpaces = title.Contains(' ');
        var longestWord = hasSpaces
            ? title.Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderByDescending(w => w.Length).FirstOrDefault() ?? title
            : title;

        var chosenSize = baseSize;
        if (!string.IsNullOrWhiteSpace(longestWord))
        {
            var cacheKey = (longestWord, (int)Math.Round(maxWidth));
            if (_centerTitleSizeCache.TryGetValue(cacheKey, out var cachedSize))
            {
                chosenSize = cachedSize;
            }
            else
            {
                _cachedTitleTypeface ??= new Typeface(_theme.UiFont, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
                var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

                while (chosenSize > 8.5)
                {
                    var ft = new FormattedText(
                        longestWord,
                        System.Globalization.CultureInfo.CurrentUICulture,
                        System.Windows.FlowDirection.LeftToRight,
                        _cachedTitleTypeface,
                        chosenSize,
                        _theme.TextBrush,
                        new NumberSubstitution(),
                        TextFormattingMode.Display,
                        dpi);

                    if (ft.WidthIncludingTrailingWhitespace <= maxWidth)
                    {
                        break;
                    }

                    chosenSize -= 0.5;
                }

                if (_centerTitleSizeCache.Count > 256)
                {
                    _centerTitleSizeCache.Clear();
                }
                _centerTitleSizeCache[cacheKey] = chosenSize;
            }
        }

        _centerTitleBlock.FontSize = chosenSize;
        _centerTitleBlock.LineHeight = chosenSize + 2.5;
        _centerTitleBlock.TextWrapping = hasSpaces ? TextWrapping.Wrap : TextWrapping.NoWrap;
        _centerTitleBlock.TextTrimming = hasSpaces ? TextTrimming.None : TextTrimming.CharacterEllipsis;
        _centerTitleBlock.Text = title;
    }

    private (string Title, string? Subtitle) GetCurrentCenterReadout()
    {
        switch (_mode)
        {
            case MenuViewMode.MainMenu:
                return GetMainMenuSlotAction(_selectedIndex) switch
                {
                    "mixer" => ("Микшер", null),
                    "apps" => ("Приложения", _settingsService.Current.LauncherApps.Count > 0 ? $"{_settingsService.Current.LauncherApps.Count}" : null),
                    "folder" => ("Папки", _settingsService.Current.QuickFolders.Count > 0 ? $"{_settingsService.Current.QuickFolders.Count}" : null),
                    "exit" => ("Закрыть", null),
                    "settings" => ("Настройки", null),
                    _ => (string.Empty, null)
                };

            case MenuViewMode.MixerApps:
            {
                var totalPages = GetPageCount(_audioApps.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return _backArmed ? ("Ещё раз", "нажми") : ("Назад", "×2");
                }

                if (NeedsPaging(_audioApps.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_currentPage + 1}/{totalPages}");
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
                        : totalPages > 1
                            ? $"{_currentPage + 1}/{totalPages}"
                            : null;
                return ("Микшер", sub);
            }

            case MenuViewMode.SettingsMenu:
            {
                var slots = _settingsService.Current.SettingsSlots;
                var totalPages = GetPageCount(slots.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(slots.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_settingsPage + 1}/{totalPages}");
                }

                var itemIdx = GetItemIndexForPetal(slots.Count, _settingsPage, _selectedIndex);
                if (itemIdx >= 0 && SettingsCatalog.TryGetValue(slots[itemIdx], out var entry))
                {
                    var sub = entry.Id switch
                    {
                        "position" => _settingsService.Current.PositionMode == MenuPositionMode.Pinned ? "Закреп." : "Курсор",
                        "autostart" => !_settingsService.Current.AutostartEnabled
                            ? "Выкл"
                            : _settingsService.Current.AutostartAsAdmin
                                ? "Вкл (Адм)"
                                : "Вкл",
                        "step" => $"±{_settingsService.Current.VolumeStepPercent}%",
                        "themes" => Truncate(_theme.ActiveThemeName, 12),
                        "animations" => (_settingsService.Current.OpenCloseAnimationEnabled, _settingsService.Current.PetalHoverPopAnimationEnabled) switch
                        {
                            (true, true) => "Вкл",
                            (false, false) => "Выкл",
                            _ => "Частично"
                        },
                        "trigger" => _settingsService.Current.OpenTriggerMode switch
                        {
                            OpenTriggerMode.SinglePress => "1 клик",
                            OpenTriggerMode.DoublePress => "2 клика",
                            OpenTriggerMode.Hold => "Зажатие",
                            _ => "1 клик"
                        },
                        "update" => _updateService.Status switch
                        {
                            UpdateStatus.UpdateAvailable => _updateService.LatestRelease?.TagName ?? "Есть!",
                            UpdateStatus.Downloading => $"{_updateService.DownloadProgressPercent}%",
                            UpdateStatus.Checking => "...",
                            _ => _updateService.CurrentVersionTag
                        },
                        "layout" => "мышкой",
                        "apps_config" => $"{_settingsService.Current.LauncherApps.Count}",
                        "folder_config" => $"{_settingsService.Current.QuickFolders.Count}",
                        "input" => _settingsService.Current.InputControlMode == InputControlMode.Keyboard ? "Клавиатура" : "Энкодер",
                        _ => null
                    };
                    return (entry.Title, sub);
                }

                return ("Настройки", totalPages > 1 ? $"{_settingsPage + 1}/{totalPages}" : null);
            }

            case MenuViewMode.ThemeSettings:
            {
                var totalPages = GetPageCount(_themePacks.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(_themePacks.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_themePage + 1}/{totalPages}");
                }

                var pack = GetThemePackAtPetalIndex(_selectedIndex);
                if (pack != null)
                {
                    var isActive = string.Equals(pack.Name, _theme.ActiveThemeName, StringComparison.OrdinalIgnoreCase);
                    return (Truncate(pack.Name, 16), isActive ? "активна" : "выбрать");
                }

                return ("Темы", Truncate(_theme.ActiveThemeName, 12));
            }

            case MenuViewMode.AnimationSettings:
            {
                var openOn = _settingsService.Current.OpenCloseAnimationEnabled;
                var popOn = _settingsService.Current.PetalHoverPopAnimationEnabled;
                return _selectedIndex switch
                {
                    0 => ("Появление", openOn ? "Вкл" : "Выкл"),
                    1 => ("Выдвижение", popOn ? "Вкл" : "Выкл"),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Анимации", null)
                };
            }

            case MenuViewMode.TriggerModeSettings:
            {
                var cur = _settingsService.Current.OpenTriggerMode;
                return _selectedIndex switch
                {
                    0 => ("1 клик", cur == OpenTriggerMode.SinglePress ? "активно" : "сразу"),
                    1 => ("2 клика", cur == OpenTriggerMode.DoublePress ? "активно" : "1 = Mute"),
                    2 => ("Зажатие", cur == OpenTriggerMode.Hold ? "активно" : "клик = Mute"),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Открытие", null)
                };
            }

            case MenuViewMode.UpdateSettings:
            {
                var autoOn = _settingsService.Current.AutoUpdateEnabled;
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (_selectedIndex == 1)
                {
                    return ("Автообновл.", autoOn ? "Вкл" : "Выкл");
                }

                return _updateService.Status switch
                {
                    UpdateStatus.Checking => ("Проверка", "..."),
                    UpdateStatus.UpToDate => ("Актуально", _updateService.CurrentVersionTag),
                    UpdateStatus.UpdateAvailable => ("Обновить", _updateService.LatestRelease?.TagName ?? "новая"),
                    UpdateStatus.Downloading => ("Загрузка", $"{_updateService.DownloadProgressPercent}%"),
                    UpdateStatus.Installing => ("Установка", "перезапуск"),
                    UpdateStatus.DevBuildSkipped => ("Dev-билд", _updateService.LatestRelease?.TagName ?? "релиз"),
                    UpdateStatus.Error => ("Ошибка", "повторить"),
                    _ => ("Проверить", _updateService.CurrentVersionTag)
                };
            }

            case MenuViewMode.LayoutMenuPicker:
            {
                var appsCount = _settingsService.Current.LauncherApps.Count;
                var foldersCount = _settingsService.Current.QuickFolders.Count;
                return _selectedIndex switch
                {
                    0 => ("Главная", "8 слотов"),
                    1 => ("Настройки", "по стр."),
                    2 when appsCount > 0 => ("Приложения", $"{appsCount} шт."),
                    3 when foldersCount > 0 => ("Папки", $"{foldersCount} шт."),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Раскладка", null)
                };
            }

            case MenuViewMode.LayoutEditor:
            {
                var totalPages = GetEditorPageCount();
                if (_editorPickedGlobalIndex >= 0)
                {
                    return ("Выбери", "куда →");
                }

                var title = _editorTarget switch
                {
                    EditableMenuTarget.MainMenu => "Главная",
                    EditableMenuTarget.AppsLauncher => totalPages > 1 ? $"Стр. {_editorPage + 1}/{totalPages}" : "Приложения",
                    EditableMenuTarget.FoldersLauncher => totalPages > 1 ? $"Стр. {_editorPage + 1}/{totalPages}" : "Папки",
                    _ => $"Стр. {_editorPage + 1}/{totalPages}"
                };
                return (title, "клик = ОК");
            }

            case MenuViewMode.AppsLauncher:
            {
                var slots = _settingsService.Current.LauncherAppSlots;
                var totalPages = GetPageCount(slots.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(slots.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_appsLauncherPage + 1}/{totalPages}");
                }

                var slotIdx = GetItemIndexForPetal(slots.Count, _appsLauncherPage, _selectedIndex);
                if (slotIdx >= 0)
                {
                    var app = FindLauncherAppById(slots[slotIdx]);
                    if (app != null)
                    {
                        return (Truncate(app.Name, 16), app.RunAsAdmin ? "Адм" : "запуск");
                    }
                }

                return ("Приложения", _settingsService.Current.LauncherApps.Count == 0 ? "пусто" : null);
            }

            case MenuViewMode.AppsConfigMenu:
            {
                var apps = _settingsService.Current.LauncherApps;
                var totalItems = 1 + apps.Count;
                var totalPages = GetPageCount(totalItems);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(totalItems) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_appsConfigPage + 1}/{totalPages}");
                }

                var itemIdx = GetItemIndexForPetal(totalItems, _appsConfigPage, _selectedIndex);
                if (itemIdx == 0)
                {
                    return ("Добавить", "окно");
                }

                if (itemIdx > 0 && itemIdx - 1 < apps.Count)
                {
                    var app = apps[itemIdx - 1];
                    return (Truncate(app.Name, 16), app.RunAsAdmin ? "Адм" : "настр.");
                }

                return ("Приложения", $"{apps.Count} шт.");
            }

            case MenuViewMode.AppEntrySettings:
            {
                var app = FindLauncherAppById(_editingAppId);
                return _selectedIndex switch
                {
                    0 => ("От админа", app?.RunAsAdmin == true ? "Да" : "Нет"),
                    1 => ("Заменить", "выбрать"),
                    2 => ("Удалить", "из колеса"),
                    BackPetalIndex => ("Назад", null),
                    _ => (Truncate(app?.Name ?? "Приложение", 14), null)
                };
            }

            case MenuViewMode.FoldersLauncher:
            {
                var slots = _settingsService.Current.QuickFolderSlots;
                var totalPages = GetPageCount(slots.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(slots.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_foldersLauncherPage + 1}/{totalPages}");
                }

                var slotIdx = GetItemIndexForPetal(slots.Count, _foldersLauncherPage, _selectedIndex);
                if (slotIdx >= 0)
                {
                    var folder = FindQuickFolderById(slots[slotIdx]);
                    if (folder != null)
                    {
                        return (Truncate(folder.Name, 16), "открыть");
                    }
                }

                return ("Папки", _settingsService.Current.QuickFolders.Count == 0 ? "пусто" : null);
            }

            case MenuViewMode.FoldersConfigMenu:
            {
                var folders = _settingsService.Current.QuickFolders;
                var totalItems = 1 + folders.Count;
                var totalPages = GetPageCount(totalItems);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(totalItems) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_foldersConfigPage + 1}/{totalPages}");
                }

                var itemIdx = GetItemIndexForPetal(totalItems, _foldersConfigPage, _selectedIndex);
                if (itemIdx == 0)
                {
                    return ("Добавить", "папку");
                }

                if (itemIdx > 0 && itemIdx - 1 < folders.Count)
                {
                    return (Truncate(folders[itemIdx - 1].Name, 16), "настр.");
                }

                return ("Папки", $"{folders.Count}");
            }

            case MenuViewMode.FolderEntrySettings:
            {
                var folder = FindQuickFolderById(_editingFolderId);
                return _selectedIndex switch
                {
                    0 => ("Заменить", "выбрать"),
                    1 => ("Удалить", "из колеса"),
                    BackPetalIndex => ("Назад", null),
                    _ => (Truncate(folder?.Name ?? "Папка", 14), null)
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
        var cfg = _theme.Config;
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - cfg.PetalGapDegrees;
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

        // Optional custom drawn petal artwork layer (placed beneath SectorPath so semantic
        // red/green state overlays stay visible on top of custom petal art when needed).
        var customRotate = new RotateTransform(0.0, Center, Center);
        var customImage = new System.Windows.Controls.Image
        {
            Width = CanvasSize,
            Height = CanvasSize,
            Stretch = Stretch.Uniform,
            RenderTransform = customRotate,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(customImage, BitmapScalingMode.HighQuality);
        container.Children.Add(customImage);

        var sectorPath = new Path
        {
            Data = RadialGeometry.CreateAnnularSector(
                Center,
                cfg.PetalInnerRadius,
                cfg.PetalOuterRadius,
                startAngle,
                endAngle,
                cfg.PetalCornerRadius),
            Fill = _theme.SurfaceBrush,
            Stroke = _theme.BorderBrush,
            StrokeThickness = cfg.BorderThickness,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false
        };
        container.Children.Add(sectorPath);

        MenuCanvas.Children.Add(container);

        contentCenter = RadialGeometry.PolarToCartesian(
            Center,
            (cfg.PetalInnerRadius + cfg.PetalOuterRadius) / 2.0,
            midAngle);

        var slot = new PetalVisualSlot
        {
            Container = container,
            Transform = transform,
            SectorPath = sectorPath,
            CustomPetalImage = customImage,
            CustomPetalRotate = customRotate,
            MidAngleDegrees = midAngle,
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
            CustomPetalImage = slot.CustomPetalImage,
            CustomPetalRotate = slot.CustomPetalRotate,
            MidAngleDegrees = slot.MidAngleDegrees,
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
            var action = GetMainMenuSlotAction(index);
            var isEmpty = string.IsNullOrEmpty(action);

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (action == "mixer")
                {
                    AttachIconSlot(container, center, "mixer", 24.0, registerStyle);
                }
                else if (action == "apps")
                {
                    AttachIconSlot(container, center, "apps", 22.0, registerStyle);
                }
                else if (action == "folder")
                {
                    AttachIconSlot(container, center, "folder", 22.0, registerStyle);
                }
                else if (action == "exit")
                {
                    AttachIconSlot(container, center, "exit", 22.0, registerStyle);
                }
                else if (action == "settings")
                {
                    AttachIconSlot(container, center, "settings", 22.0, registerStyle);
                }
                else
                {
                    var customSlotKey = $"petal_{index + 1}";
                    if (_icons.HasCustomImage(customSlotKey))
                    {
                        AttachIconSlot(container, center, customSlotKey, 22.0, registerStyle);
                    }
                    else
                    {
                        var label = CreateCenteredText((index + 1).ToString(), _theme.MutedTextBrush, 13, FontWeights.SemiBold, 28);
                        PlaceCenteredIn(container, label, center, 28, 20);
                        registerStyle((isSelected, fg) =>
                        {
                            label.Foreground = fg;
                            label.FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold;
                        });
                    }
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildMixerApps()
    {
        var hasPaging = NeedsPaging(_audioApps.Count);
        var totalPages = GetPageCount(_audioApps.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var app = (!isPagePetal && !isBackPetal) ? GetAppAtPetalIndex(index) : null;
            var isEmpty = !isPagePetal && !isBackPetal && app == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    var arrowBlock = new TextBlock
                    {
                        FontFamily = _theme.UiFont,
                        FontSize = 15,
                        FontWeight = FontWeights.Bold,
                        TextAlignment = TextAlignment.Center,
                        LineHeight = 16
                    };
                    var pageBlock = new TextBlock
                    {
                        Text = $"{_currentPage + 1}/{totalPages}",
                        FontFamily = _theme.UiFont,
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        TextAlignment = TextAlignment.Center
                    };
                    Typography.SetNumeralAlignment(pageBlock, FontNumeralAlignment.Tabular);

                    var panel = CreateCenteredStack(arrowBlock, pageBlock);
                    PlaceCenteredIn(container, panel, center, 44, 34);

                    registerStyle((isSelected, fg) =>
                    {
                        arrowBlock.Text = FormatPageArrowGlyph(isSelected, _currentPage, totalPages);
                        arrowBlock.Foreground = fg;
                        pageBlock.Foreground = fg;
                    });
                }
                else if (isBackPetal)
                {
                    var iconHost = new ContentControl
                    {
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        IsHitTestVisible = false
                    };
                    var hintBlock = new TextBlock
                    {
                        FontFamily = _theme.UiFont,
                        FontSize = 10,
                        FontWeight = FontWeights.Bold,
                        TextAlignment = TextAlignment.Center
                    };

                    var panel = CreateCenteredStack(iconHost, hintBlock);
                    PlaceCenteredIn(container, panel, center, 40, 34);

                    registerStyle((_, fg) =>
                    {
                        iconHost.Content = _icons.GetIcon("back", fg, 18.0);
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
                        FontFamily = _theme.UiFont,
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
                                iconHost.Content = _icons.GetIcon("mixer", fg, 20.0);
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
                                    FontFamily = _theme.UiFont,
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
                        Fill = _theme.DimBorderBrush,
                        IsHitTestVisible = false
                    };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildSettingsMenu()
    {
        var slots = _settingsService.Current.SettingsSlots;
        var hasPaging = NeedsPaging(slots.Count);
        var totalPages = GetPageCount(slots.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var itemIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(slots.Count, _settingsPage, index)
                : -1;
            SettingsEntry? entry = null;
            if (itemIdx >= 0 && SettingsCatalog.TryGetValue(slots[itemIdx], out var found))
            {
                entry = found;
            }
            var isEmpty = !isPagePetal && !isBackPetal && entry == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _settingsPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (entry != null)
                {
                    AttachIconSlot(container, center, entry.IconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildThemeSettings()
    {
        var hasPaging = NeedsPaging(_themePacks.Count);
        var totalPages = GetPageCount(_themePacks.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var pack = (!isPagePetal && !isBackPetal) ? GetThemePackAtPetalIndex(index) : null;
            var isEmpty = !isPagePetal && !isBackPetal && pack == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _themePage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (pack != null)
                {
                    var iconHost = new ContentControl
                    {
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        IsHitTestVisible = false
                    };
                    PlaceCenteredIn(container, iconHost, center, 28, 28);

                    registerStyle((_, fg) =>
                    {
                        if (pack.IsBuiltIn)
                        {
                            // Unreplaceable built-in badge so Default theme is always recognizable.
                            iconHost.Content = IconProvider.CreateDefaultThemeBadge(fg, 22.0);
                        }
                        else if (pack.PackIcon != null)
                        {
                            var img = new System.Windows.Controls.Image
                            {
                                Source = pack.PackIcon,
                                Width = 24,
                                Height = 24,
                                Stretch = Stretch.Uniform
                            };
                            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                            iconHost.Content = img;
                        }
                        else
                        {
                            var initials = pack.Name.Substring(0, Math.Min(2, pack.Name.Length)).ToUpperInvariant();
                            iconHost.Content = new TextBlock
                            {
                                Text = initials,
                                Foreground = fg,
                                FontFamily = _theme.UiFont,
                                FontSize = 13,
                                FontWeight = FontWeights.Bold,
                                TextAlignment = TextAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center
                            };
                        }
                    });
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildAnimationSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "appear",
                1 => "popout",
                BackPetalIndex => "back",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildTriggerModeSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "tap1",
                1 => "tap2",
                2 => "hold",
                BackPetalIndex => "back",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildUpdateSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "update",
                1 => "autoupdate",
                BackPetalIndex => "back",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildLayoutMenuPicker()
    {
        var hasApps = _settingsService.Current.LauncherApps.Count > 0;
        var hasFolders = _settingsService.Current.QuickFolders.Count > 0;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "home",
                1 => "settings",
                2 when hasApps => "apps",
                3 when hasFolders => "folder",
                BackPetalIndex => "back",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildLayoutEditor()
    {
        var isSubmenu = _editorTarget != EditableMenuTarget.MainMenu;
        var hasPaging = isSubmenu && NeedsPaging(_editorDraftSlots.Count);
        var totalPages = GetEditorPageCount();

        // Highlight currently picked-up petal if it lives on the visible page.
        _selectedIndex = -1;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isLockedPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isLockedBackPetal = isSubmenu && index == BackPetalIndex;
            var globalIdx = MapEditorPetalToGlobalSlot(index);
            var itemId = globalIdx >= 0 ? _editorDraftSlots[globalIdx] : string.Empty;

            if (globalIdx >= 0 && globalIdx == _editorPickedGlobalIndex)
            {
                _selectedIndex = index;
            }

            var isEmpty = !isLockedPagePetal && !isLockedBackPetal && string.IsNullOrEmpty(itemId);

            AttachPetalSlotContent(index, isEmpty || isLockedBackPetal || isLockedPagePetal, (container, center, registerStyle) =>
            {
                if (isLockedPagePetal)
                {
                    var pageText = CreateCenteredText($"{_editorPage + 1}/{totalPages}", _theme.MutedTextBrush, 11, FontWeights.Bold, 36);
                    PlaceCenteredIn(container, pageText, center, 36, 18);
                }
                else if (isLockedBackPetal)
                {
                    AttachIconSlot(container, center, "back", 18.0, registerStyle);
                }
                else if (!string.IsNullOrEmpty(itemId))
                {
                    if (_editorTarget == EditableMenuTarget.AppsLauncher)
                    {
                        var app = FindLauncherAppById(itemId);
                        var host = new ContentControl { IsHitTestVisible = false };
                        PlaceCenteredIn(container, host, center, 26.0, 26.0);
                        registerStyle((_, fg) => host.Content = CreateLauncherAppVisual(app, fg, 24.0));
                    }
                    else if (_editorTarget == EditableMenuTarget.FoldersLauncher)
                    {
                        var folder = FindQuickFolderById(itemId);
                        AttachFolderPetalVisual(container, center, folder?.Name ?? "Папка", registerStyle);
                    }
                    else
                    {
                        var iconName = ResolveEditorItemIconName(itemId);
                        AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                    }
                }
                else
                {
                    var slotNum = CreateCenteredText((index + 1).ToString(), _theme.MutedTextBrush, 12, FontWeights.SemiBold, 24);
                    PlaceCenteredIn(container, slotNum, center, 24, 18);
                }
            });
        }

        // Non-destructive green drop highlight overlay (ZIndex = 4)
        var confirmColor = _theme.ConfirmBrush.Color;
        _editorDropHighlightPath = new Path
        {
            Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x88, confirmColor.R, confirmColor.G, confirmColor.B)),
            Stroke = _theme.ConfirmBrush,
            StrokeThickness = 2.5,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        System.Windows.Controls.Panel.SetZIndex(_editorDropHighlightPath, 4);
        MenuCanvas.Children.Add(_editorDropHighlightPath);

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildAppsLauncher()
    {
        var slots = _settingsService.Current.LauncherAppSlots;
        var hasPaging = NeedsPaging(slots.Count);
        var totalPages = GetPageCount(slots.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var slotIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(slots.Count, _appsLauncherPage, index)
                : -1;
            var app = slotIdx >= 0 ? FindLauncherAppById(slots[slotIdx]) : null;
            var isEmpty = !isPagePetal && !isBackPetal && app == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _appsLauncherPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (app != null)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 28.0, 28.0);
                    registerStyle((_, fg) => host.Content = CreateLauncherAppVisual(app, fg, 26.0));
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildAppsConfigMenu()
    {
        var apps = _settingsService.Current.LauncherApps;
        var totalItems = 1 + apps.Count;
        var hasPaging = NeedsPaging(totalItems);
        var totalPages = GetPageCount(totalItems);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var itemIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(totalItems, _appsConfigPage, index)
                : -1;
            var isAdd = itemIdx == 0;
            var app = (itemIdx > 0 && itemIdx - 1 < apps.Count) ? apps[itemIdx - 1] : null;
            var isEmpty = !isPagePetal && !isBackPetal && !isAdd && app == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _appsConfigPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (isAdd)
                {
                    AttachIconSlot(container, center, "add", 22.0, registerStyle);
                }
                else if (app != null)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 28.0, 28.0);
                    registerStyle((_, fg) => host.Content = CreateLauncherAppVisual(app, fg, 24.0));
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildAppEntrySettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "shield",
                1 => "replace",
                2 => "trash",
                BackPetalIndex => "back",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildFoldersLauncher()
    {
        var slots = _settingsService.Current.QuickFolderSlots;
        var hasPaging = NeedsPaging(slots.Count);
        var totalPages = GetPageCount(slots.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var slotIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(slots.Count, _foldersLauncherPage, index)
                : -1;
            var folder = slotIdx >= 0 ? FindQuickFolderById(slots[slotIdx]) : null;
            var isEmpty = !isPagePetal && !isBackPetal && folder == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _foldersLauncherPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (folder != null)
                {
                    AttachFolderPetalVisual(container, center, folder.Name, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildFoldersConfigMenu()
    {
        var folders = _settingsService.Current.QuickFolders;
        var totalItems = 1 + folders.Count;
        var hasPaging = NeedsPaging(totalItems);
        var totalPages = GetPageCount(totalItems);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var itemIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(totalItems, _foldersConfigPage, index)
                : -1;
            var isAdd = itemIdx == 0;
            var folder = (itemIdx > 0 && itemIdx - 1 < folders.Count) ? folders[itemIdx - 1] : null;
            var isEmpty = !isPagePetal && !isBackPetal && !isAdd && folder == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _foldersConfigPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (isAdd)
                {
                    AttachIconSlot(container, center, "add", 22.0, registerStyle);
                }
                else if (folder != null)
                {
                    AttachFolderPetalVisual(container, center, folder.Name, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void BuildFolderEntrySettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "replace",
                1 => "trash",
                BackPetalIndex => "back",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void AttachFolderPetalVisual(
        Canvas container,
        System.Windows.Point center,
        string folderName,
        Action<Action<bool, SolidColorBrush>> registerStyle)
    {
        var iconElement = _icons.GetIcon("folder", _theme.TextBrush, 18.0);
        var iconHost = new ContentControl
        {
            Content = iconElement,
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalContentAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        var nameBlock = new TextBlock
        {
            Text = Truncate(folderName, 8),
            FontFamily = _theme.UiFont,
            FontSize = 9,
            FontWeight = FontWeights.Medium,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 46,
            Margin = new Thickness(0, 1, 0, 0),
            IsHitTestVisible = false
        };

        var stack = CreateCenteredStack(iconHost, nameBlock);
        PlaceCenteredIn(container, stack, center, 48, 32);

        registerStyle((_, fg) =>
        {
            IconProvider.RecolorIcon(iconElement, fg);
            nameBlock.Foreground = fg;
        });
    }

    private FrameworkElement CreateLauncherAppVisual(LauncherAppEntry? app, SolidColorBrush fg, double size)
    {
        if (app != null)
        {
            var icon = AppLauncherService.GetAppIcon(app);
            if (icon != null)
            {
                var img = new System.Windows.Controls.Image
                {
                    Source = icon,
                    Width = size,
                    Height = size,
                    Stretch = Stretch.Uniform,
                    IsHitTestVisible = false
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                return img;
            }
        }

        var name = app?.Name ?? "?";
        var initials = name.Substring(0, Math.Min(2, name.Length)).ToUpperInvariant();
        return new TextBlock
        {
            Text = initials,
            Foreground = fg,
            FontFamily = _theme.UiFont,
            FontSize = Math.Max(12, size * 0.55),
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    private void AttachPageScrollPetal(
        Canvas container,
        System.Windows.Point center,
        int currentPage,
        int totalPages,
        Action<Action<bool, SolidColorBrush>> registerStyle)
    {
        var arrowBlock = new TextBlock
        {
            FontFamily = _theme.UiFont,
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            LineHeight = 16
        };
        var pageBlock = new TextBlock
        {
            Text = $"{currentPage + 1}/{totalPages}",
            FontFamily = _theme.UiFont,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center
        };
        Typography.SetNumeralAlignment(pageBlock, FontNumeralAlignment.Tabular);

        var panel = CreateCenteredStack(arrowBlock, pageBlock);
        PlaceCenteredIn(container, panel, center, 44, 34);

        registerStyle((isSelected, fg) =>
        {
            arrowBlock.Text = FormatPageArrowGlyph(isSelected, currentPage, totalPages);
            arrowBlock.Foreground = fg;
            pageBlock.Foreground = fg;
        });
    }

    private void BuildPositionSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "pin",
                1 => "cursor",
                BackPetalIndex => "back",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildAutostartSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "power",
                1 => "shield",
                BackPetalIndex => "back",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void RenderPinPlacingOverlay()
    {
        var outerR = _theme.Config.PetalOuterRadius;

        var footprint = new Ellipse
        {
            Width = outerR * 2.0,
            Height = outerR * 2.0,
            Fill = _theme.DimSurfaceBrush,
            Stroke = _theme.ActiveSurfaceBrush,
            StrokeThickness = 2.0,
            StrokeDashArray = new DoubleCollection { 5, 4 },
            IsHitTestVisible = false
        };
        Canvas.SetLeft(footprint, Center - outerR);
        Canvas.SetTop(footprint, Center - outerR);
        MenuCanvas.Children.Add(footprint);

        var innerDisc = new Ellipse
        {
            Width = 152,
            Height = 152,
            Fill = _theme.SurfaceBrush,
            Stroke = _theme.BorderBrush,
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

        var pinIcon = _icons.GetIcon("pin", _theme.ActiveSurfaceBrush, 22.0);
        pinIcon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        pinIcon.Margin = new Thickness(0, 0, 0, 6);
        stack.Children.Add(pinIcon);

        stack.Children.Add(new TextBlock
        {
            Text = "Двигай мышкой",
            Foreground = _theme.TextBrush,
            FontFamily = _theme.UiFont,
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });

        stack.Children.Add(new TextBlock
        {
            Text = "Панель следует\nза курсором",
            Foreground = _theme.MutedTextBrush,
            FontFamily = _theme.UiFont,
            FontSize = 10.5,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 3, 0, 6)
        });

        stack.Children.Add(new TextBlock
        {
            Text = "Нажми крутилку",
            Foreground = _theme.ActiveSurfaceBrush,
            FontFamily = _theme.UiFont,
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
            var iconName = index switch
            {
                0 => "check",
                1 => "cross",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, index == 0 ? 22.0 : 20.0, registerStyle);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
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
            : _icons.GetIcon("mixer", _theme.TextBrush, 22.0);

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
            _icons.GetIcon("step", _theme.TextBrush, 22.0),
            $"±{step}%",
            "Шаг звука");
    }

    private void RenderCircularDialFrame(int percent)
    {
        var outerDisc = new Ellipse
        {
            Width = DialOuterRadius * 2.0,
            Height = DialOuterRadius * 2.0,
            Fill = _theme.CenterSurfaceBrush,
            Stroke = _theme.BorderBrush,
            StrokeThickness = _theme.Config.BorderThickness,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(outerDisc, Center - DialOuterRadius);
        Canvas.SetTop(outerDisc, Center - DialOuterRadius);
        MenuCanvas.Children.Add(outerDisc);

        // Subtle hardware encoder tick marks around the perimeter
        const int tickCount = 24;
        for (var t = 0; t < tickCount; t++)
        {
            var angleDeg = -90.0 + (t * (360.0 / tickCount));
            var isMajor = t % 6 == 0;
            var rInner = isMajor ? DialOuterRadius - 9.0 : DialOuterRadius - 6.5;
            var rOuter = DialOuterRadius - 3.5;

            var p1 = RadialGeometry.PolarToCartesian(Center, rInner, angleDeg);
            var p2 = RadialGeometry.PolarToCartesian(Center, rOuter, angleDeg);

            MenuCanvas.Children.Add(new Line
            {
                X1 = p1.X,
                Y1 = p1.Y,
                X2 = p2.X,
                Y2 = p2.Y,
                Stroke = isMajor ? DialMajorTickBrush : DialMinorTickBrush,
                StrokeThickness = isMajor ? 1.5 : 1.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            });
        }

        var ringEllipseSize = (DialRingRadius * 2.0) + DialRingThickness;
        var ringEllipseOffset = Center - (ringEllipseSize / 2.0);

        var trackRing = new Ellipse
        {
            Width = ringEllipseSize,
            Height = ringEllipseSize,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = _theme.DialTrackBrush,
            StrokeThickness = DialRingThickness,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(trackRing, ringEllipseOffset);
        Canvas.SetTop(trackRing, ringEllipseOffset);
        MenuCanvas.Children.Add(trackRing);

        _dialFullRing = new Ellipse
        {
            Width = ringEllipseSize,
            Height = ringEllipseSize,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = _theme.ActiveSurfaceBrush,
            StrokeThickness = DialRingThickness,
            Visibility = percent >= 100 ? Visibility.Visible : Visibility.Collapsed,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(_dialFullRing, ringEllipseOffset);
        Canvas.SetTop(_dialFullRing, ringEllipseOffset);
        MenuCanvas.Children.Add(_dialFullRing);

        _dialArcPath = new Path
        {
            Stroke = _theme.ActiveSurfaceBrush,
            StrokeThickness = DialRingThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Visibility = percent is > 0 and < 100 ? Visibility.Visible : Visibility.Collapsed,
            IsHitTestVisible = false
        };
        if (percent is > 0 and < 100)
        {
            var sweepDegrees = (percent / 100.0) * 360.0;
            _dialArcPath.Data = RadialGeometry.CreateArc(Center, DialRingRadius, -90.0, -90.0 + sweepDegrees);
        }
        MenuCanvas.Children.Add(_dialArcPath);
    }

    private void UpdateCircularDialInPlace(int percent, string primaryValue)
    {
        if (_dialArcPath == null || _dialFullRing == null || _dialValueBlock == null)
        {
            RenderCurrentView();
            return;
        }

        _dialValueBlock.Text = primaryValue;

        if (percent >= 100)
        {
            _dialFullRing.Visibility = Visibility.Visible;
            _dialArcPath.Visibility = Visibility.Collapsed;
        }
        else if (percent > 0)
        {
            _dialFullRing.Visibility = Visibility.Collapsed;
            var sweepDegrees = (percent / 100.0) * 360.0;
            _dialArcPath.Data = RadialGeometry.CreateArc(Center, DialRingRadius, -90.0, -90.0 + sweepDegrees);
            _dialArcPath.Visibility = Visibility.Visible;
        }
        else
        {
            _dialFullRing.Visibility = Visibility.Collapsed;
            _dialArcPath.Visibility = Visibility.Collapsed;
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
            Foreground = _theme.TextBrush,
            FontFamily = _theme.UiFont,
            FontSize = _theme.Config.DialValueFontSize,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            LineHeight = _theme.Config.DialValueFontSize + 2
        };
        Typography.SetNumeralAlignment(valueBlock, FontNumeralAlignment.Tabular);
        _dialValueBlock = valueBlock;
        stack.Children.Add(valueBlock);

        stack.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = _theme.MutedTextBrush,
            FontFamily = _theme.UiFont,
            FontSize = 11.5,
            FontWeight = FontWeights.Normal,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = innerBoxSize - 8,
            Margin = new Thickness(0, 4, 0, 0)
        });

        grid.Children.Add(stack);
        MenuCanvas.Children.Add(grid);
    }

    private void BuildCenterCircle()
    {
        var centerR = _theme.Config.CenterCircleRadius;
        var diameter = centerR * 2.0;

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

        if (_theme.CustomCenterImage != null)
        {
            var customCenter = new System.Windows.Controls.Image
            {
                Source = _theme.CustomCenterImage,
                Width = diameter,
                Height = diameter,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(customCenter, BitmapScalingMode.HighQuality);
            Canvas.SetLeft(customCenter, Center - centerR);
            Canvas.SetTop(customCenter, Center - centerR);
            _centerContainer.Children.Add(customCenter);
        }
        else
        {
            var centerCircle = new Ellipse
            {
                Width = diameter,
                Height = diameter,
                Fill = _theme.CenterSurfaceBrush,
                Stroke = _theme.BorderBrush,
                StrokeThickness = _theme.Config.BorderThickness,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(centerCircle, Center - centerR);
            Canvas.SetTop(centerCircle, Center - centerR);
            _centerContainer.Children.Add(centerCircle);
        }

        var centerGrid = new Grid
        {
            Width = diameter,
            Height = diameter,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(centerGrid, Center - centerR);
        Canvas.SetTop(centerGrid, Center - centerR);

        var textMaxWidth = diameter - 10.0;
        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            MaxWidth = textMaxWidth
        };

        _centerTitleBlock = new TextBlock
        {
            Foreground = _theme.TextBrush,
            FontFamily = _theme.UiFont,
            FontSize = _theme.Config.CenterTitleFontSize,
            FontWeight = FontWeights.Medium,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = _theme.Config.CenterTitleFontSize + 2.5,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            MaxWidth = textMaxWidth
        };

        _centerSubtitleBlock = new TextBlock
        {
            Foreground = _theme.ActiveSurfaceBrush,
            FontFamily = _theme.UiFont,
            FontSize = _theme.Config.CenterSubtitleFontSize,
            FontWeight = FontWeights.Medium,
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

    private void AttachIconSlot(
        Canvas container,
        System.Windows.Point center,
        string iconName,
        double size,
        Action<Action<bool, SolidColorBrush>> registerStyle)
    {
        var iconElement = _icons.GetIcon(iconName, _theme.TextBrush, size);
        var host = new ContentControl
        {
            Content = iconElement,
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalContentAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        PlaceCenteredIn(container, host, center, size, size);
        registerStyle((_, fg) => IconProvider.RecolorIcon(iconElement, fg));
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

    private TextBlock CreateCenteredText(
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
            FontFamily = _theme.UiFont,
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

    private static string Truncate(string value, int maxLen)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLen)
        {
            return value;
        }

        return value.Substring(0, maxLen - 1) + "…";
    }
}

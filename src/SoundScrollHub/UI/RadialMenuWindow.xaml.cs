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
using SoundScrollHub.Media;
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
        FolderEntrySettings,
        LinksLauncher,
        LinksConfigMenu,
        LinkEntrySettings,
        MediaPlayer,
        MediaSeekAdjust
    }

    private enum EditableMenuTarget
    {
        MainMenu,
        SettingsMenu,
        AppsLauncher,
        FoldersLauncher,
        LinksLauncher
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
            ["links_config"] = new("links_config", "links", "Ссылки"),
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
    private readonly MediaControllerService _mediaService = new();
    private readonly AutostartService _autostartService = new();
    private readonly DispatcherTimer _backConfirmTimer;
    private readonly DispatcherTimer _pinFollowTimer;
    private readonly DispatcherTimer _mediaTickTimer;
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

    // Quick links launcher & config state
    private int _linksLauncherPage;
    private int _linksConfigPage;
    private string? _editingLinkId;

    // Media player state (Windows GSMTC)
    private MediaSessionSnapshot _mediaSnapshot = new();
    private bool _returnToMediaAfterVolumeDial;
    private TimeSpan _mediaSeekPreviewPos;
    private DateTime _lastUserSeekUtc = DateTime.MinValue;
    private int _mediaTickCounter;
    private Path? _mediaCenterProgressArc;
    private Ellipse? _mediaCenterScrim;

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

    public void SyncAutostartIfStale()
    {
        var enabled = _settingsService.Current.AutostartEnabled;
        var asAdmin = _settingsService.Current.AutostartAsAdmin;
        if (enabled)
        {
            _ = Task.Run(() => _autostartService.SyncIfStale(enabled, asAdmin));
        }
    }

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

        _mediaTickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _mediaTickTimer.Tick += (_, _) => OnMediaTick();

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
        StopMediaTickTimer();
        DisarmBackConfirmation();
        SyncMouseInteractiveState();

        RefreshMediaSnapshotAsync(rerenderOnChange: false);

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
        StopMediaTickTimer();
        DisarmBackConfirmation();
        SetMouseInteractive(false);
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
}

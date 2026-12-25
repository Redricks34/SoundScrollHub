using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using SoundScrollHub.Input;
using SoundScrollHub.Native;
using SoundScrollHub.Settings;
using SoundScrollHub.UI;
using SoundScrollHub.Updates;

namespace SoundScrollHub;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "SoundScrollHub.SingleInstance.Mutex";
    private const string RestartArg = "--restart";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private UpdateService? _updateService;
    private GlobalKnobHook? _knobHook;
    private RadialMenuWindow? _radialMenu;
    private NativeTrayIcon? _trayIcon;
    private TrayMenuItem? _updateTrayItem;

    // Open trigger timers (DoublePress and Hold modes)
    private DispatcherTimer? _doublePressTimer;
    private DispatcherTimer? _holdTimer;
    private bool _awaitingSecondPress;
    private bool _holdPending;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var isRestart = e.Args.Any(a => string.Equals(a, RestartArg, StringComparison.OrdinalIgnoreCase));
        _singleInstanceMutex = new Mutex(false, SingleInstanceMutexName);

        try
        {
            _ownsMutex = _singleInstanceMutex.WaitOne(isRestart ? TimeSpan.FromSeconds(3) : TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            _ownsMutex = true;
        }

        if (!_ownsMutex)
        {
            Shutdown();
            return;
        }

        _updateService = new UpdateService();
        _updateService.StateChanged += OnUpdateStateChanged;

        _radialMenu = new RadialMenuWindow(_updateService, Shutdown);
        _radialMenu.InputSettingsChanged += ApplyInputSettingsToHook;
        _radialMenu.InputHookSuspendRequested += suspended =>
        {
            if (_knobHook != null)
            {
                _knobHook.IsSuspended = suspended;
            }
        };
        InitializeTriggerTimers();
        InitializeTrayIcon();

        _knobHook = new GlobalKnobHook
        {
            IsMenuOpenProvider = () => _radialMenu?.IsMenuOpen == true
        };
        _knobHook.KnobPressed += OnKnobPressed;
        _knobHook.KnobReleased += OnKnobReleased;
        _knobHook.KnobRotated += OnKnobRotated;
        _knobHook.KeyboardTogglePressed += OnKeyboardTogglePressed;
        _knobHook.KeyboardConfirmPressed += OnKeyboardConfirmPressed;
        _knobHook.EscapePressed += OnEscapePressed;
        ApplyInputSettingsToHook();
        _knobHook.Install();

        // First-ever launch: ask the user to choose Encoder or Keyboard control.
        if (!_radialMenu.HasCompletedInputSetup)
        {
            _radialMenu.OpenInputSettingsDialog(isFirstRun: true, reopenWheelInSettings: false);
        }

        // Repair stale autostart path/settings silently (e.g. after moving the exe or output folder change).
        _radialMenu.SyncAutostartIfStale();

        // Check (and automatically download & apply in release builds) on every launch/autostart.
        if (_radialMenu.IsAutoUpdateEnabled)
        {
            _ = RunStartupAutoUpdateAsync();
        }
    }

    private void ApplyInputSettingsToHook()
    {
        if (_knobHook == null || _radialMenu == null)
        {
            return;
        }

        _knobHook.ControlMode = _radialMenu.CurrentInputControlMode;
        _knobHook.KeyboardBindings = _radialMenu.CurrentKeyboardBindings.Clone();
    }

    private async Task RunStartupAutoUpdateAsync()
    {
        if (_updateService == null)
        {
            return;
        }

        var release = await _updateService.CheckForUpdatesAsync().ConfigureAwait(false);
        if (release != null && !UpdateService.IsDevelopmentBuild())
        {
            await _updateService.DownloadAndInstallAsync(() => Dispatcher.BeginInvoke(Shutdown))
                .ConfigureAwait(false);
        }
    }

    private void OnUpdateStateChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_updateTrayItem == null || _updateService == null)
            {
                return;
            }

            _updateTrayItem.Text = _updateService.Status switch
            {
                UpdateStatus.Checking => "Проверка обновлений…",
                UpdateStatus.UpdateAvailable => $"Установить обновление ({_updateService.LatestRelease?.TagName})",
                UpdateStatus.Downloading => $"Загрузка обновления ({_updateService.DownloadProgressPercent}%)…",
                UpdateStatus.Installing => "Установка обновления…",
                UpdateStatus.UpToDate => $"Актуальная версия ({_updateService.CurrentVersionTag})",
                UpdateStatus.DevBuildSkipped => $"Обновление готово ({_updateService.LatestRelease?.TagName}, Dev)",
                UpdateStatus.Error => "Проверить обновления (повтор)",
                _ => $"Проверить обновления ({_updateService.CurrentVersionTag})"
            };
        });
    }

    private void InitializeTriggerTimers()
    {
        _doublePressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        _doublePressTimer.Tick += (_, _) =>
        {
            _doublePressTimer.Stop();
            if (_awaitingSecondPress)
            {
                _awaitingSecondPress = false;
                GlobalKnobHook.SendSyntheticVolumeMute();
            }
        };

        _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _holdTimer.Tick += (_, _) =>
        {
            _holdTimer.Stop();
            if (_holdPending)
            {
                _holdPending = false;
                if (_radialMenu != null && !_radialMenu.IsMenuOpen)
                {
                    _radialMenu.ShowAtCursor();
                }
            }
        };
    }

    private bool OnKnobPressed()
    {
        Dispatcher.BeginInvoke(HandleKnobDownOnUiThread);
        return true;
    }

    private void OnKnobReleased()
    {
        Dispatcher.BeginInvoke(HandleKnobUpOnUiThread);
    }

    private void HandleKnobDownOnUiThread()
    {
        if (_radialMenu == null)
        {
            return;
        }

        // When menu is already open, every knob press is an immediate Confirm.
        if (_radialMenu.IsMenuOpen)
        {
            CancelPendingOpenTriggers();
            _radialMenu.HandleConfirmPress();
            return;
        }

        switch (_radialMenu.CurrentOpenTriggerMode)
        {
            case OpenTriggerMode.SinglePress:
                _radialMenu.ShowAtCursor();
                break;

            case OpenTriggerMode.DoublePress:
                if (_awaitingSecondPress)
                {
                    _awaitingSecondPress = false;
                    _doublePressTimer?.Stop();
                    _radialMenu.ShowAtCursor();
                }
                else
                {
                    _awaitingSecondPress = true;
                    _doublePressTimer?.Stop();
                    _doublePressTimer?.Start();
                }
                break;

            case OpenTriggerMode.Hold:
                _holdPending = true;
                _holdTimer?.Stop();
                _holdTimer?.Start();
                break;
        }
    }

    private void HandleKnobUpOnUiThread()
    {
        if (!_holdPending)
        {
            return;
        }

        // Released before the 350ms hold threshold => perform normal Windows Volume Mute.
        _holdPending = false;
        _holdTimer?.Stop();
        GlobalKnobHook.SendSyntheticVolumeMute();
    }

    private void CancelPendingOpenTriggers()
    {
        _awaitingSecondPress = false;
        _holdPending = false;
        _doublePressTimer?.Stop();
        _holdTimer?.Stop();
    }

    private bool OnKnobRotated(int delta)
    {
        if (_radialMenu == null || !_radialMenu.IsMenuOpen)
        {
            return false;
        }

        Dispatcher.BeginInvoke(() => _radialMenu.HandleRotate(delta));
        return true;
    }

    private bool OnKeyboardTogglePressed()
    {
        Dispatcher.BeginInvoke(ToggleMenu);
        return true;
    }

    private bool OnKeyboardConfirmPressed()
    {
        if (_radialMenu == null || !_radialMenu.IsMenuOpen)
        {
            return false;
        }

        Dispatcher.BeginInvoke(() => _radialMenu.HandleConfirmPress());
        return true;
    }

    private bool OnEscapePressed()
    {
        if (_radialMenu == null || !_radialMenu.IsMenuOpen)
        {
            return false;
        }

        Dispatcher.BeginInvoke(() => _radialMenu.HandleEscape());
        return true;
    }

    private void ToggleMenu()
    {
        if (_radialMenu == null)
        {
            return;
        }

        if (_radialMenu.IsMenuOpen)
        {
            _radialMenu.CloseMenu();
        }
        else
        {
            _radialMenu.ShowAtCursor();
        }
    }

    private void InitializeTrayIcon()
    {
        var isAdmin = IsRunningAsAdministrator();

        _updateTrayItem = new TrayMenuItem
        {
            Text = $"Проверить обновления ({_updateService?.CurrentVersionTag ?? "v0.1.0"})",
            OnClick = HandleTrayUpdateClick
        };

        var items = new List<TrayMenuItem>
        {
            new() { Text = "Открыть / скрыть колесо", OnClick = ToggleMenu },
            new() { Text = "Управление…", OnClick = () => _radialMenu?.OpenInputSettingsDialog(isFirstRun: false) },
            TrayMenuItem.Separator(),
            new() { Text = "Папка тем", OnClick = OpenThemesFolder },
            new() { Text = "Создать шаблон темы", OnClick = CreateTemplateTheme },
            new() { Text = "Перезагрузить тему", OnClick = () => _radialMenu?.ReloadTheme() },
            TrayMenuItem.Separator(),
            _updateTrayItem,
            TrayMenuItem.Separator(),
            isAdmin
                ? new TrayMenuItem { Text = "Запущено от администратора", Enabled = false, Checked = true }
                : new TrayMenuItem { Text = "Перезапустить от администратора", OnClick = RestartAsAdministrator },
            TrayMenuItem.Separator(),
            new() { Text = "Выход", OnClick = Shutdown }
        };

        _trayIcon = new NativeTrayIcon(
            isAdmin ? "SoundScrollHub (Админ)" : "SoundScrollHub",
            items);
        _trayIcon.DoubleClicked += ToggleMenu;
    }

    private void HandleTrayUpdateClick()
    {
        if (_updateService == null)
        {
            return;
        }

        if (_updateService.Status == UpdateStatus.UpdateAvailable)
        {
            _ = _updateService.DownloadAndInstallAsync(() => Dispatcher.BeginInvoke(Shutdown));
        }
        else if (_updateService.Status != UpdateStatus.Checking &&
                 _updateService.Status != UpdateStatus.Downloading &&
                 _updateService.Status != UpdateStatus.Installing)
        {
            _ = _updateService.CheckForUpdatesAsync();
        }
    }

    private void OpenThemesFolder()
    {
        var dir = _radialMenu?.Theme.ThemesRootDirectory;
        if (string.IsNullOrWhiteSpace(dir))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore explorer launch errors.
        }
    }

    private void CreateTemplateTheme()
    {
        if (_radialMenu == null)
        {
            return;
        }

        try
        {
            var createdDir = _radialMenu.Theme.CreateTemplatePack();
            Process.Start(new ProcessStartInfo
            {
                FileName = createdDir,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore filesystem/explorer errors.
        }
    }

    private void RestartAsAdministrator()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = RestartArg,
                UseShellExecute = true,
                Verb = "runas"
            };

            Process.Start(startInfo);
            Shutdown();
        }
        catch (Win32Exception)
        {
            // User cancelled the UAC prompt — keep the current instance running.
        }
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _knobHook?.Dispose();
        _trayIcon?.Dispose();

        if (_ownsMutex)
        {
            try
            {
                _singleInstanceMutex?.ReleaseMutex();
            }
            catch
            {
                // Ignore if already released.
            }
        }

        _singleInstanceMutex?.Dispose();

        base.OnExit(e);
    }
}

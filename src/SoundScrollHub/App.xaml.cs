using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using SoundScrollHub.Input;
using SoundScrollHub.Settings;
using SoundScrollHub.UI;
using SoundScrollHub.Updates;
using Forms = System.Windows.Forms;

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
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _updateTrayItem;
    private Icon? _generatedTrayIcon;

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
        _generatedTrayIcon = CreateMinimalTrayIcon();
        var isAdmin = IsRunningAsAdministrator();

        var contextMenu = new Forms.ContextMenuStrip();
        contextMenu.Items.Add("Открыть / скрыть колесо", null, (_, _) => ToggleMenu());
        contextMenu.Items.Add("Управление…", null, (_, _) => _radialMenu?.OpenInputSettingsDialog(isFirstRun: false));
        contextMenu.Items.Add(new Forms.ToolStripSeparator());
        contextMenu.Items.Add("Папка тем", null, (_, _) => OpenThemesFolder());
        contextMenu.Items.Add("Создать шаблон темы", null, (_, _) => CreateTemplateTheme());
        contextMenu.Items.Add("Перезагрузить тему", null, (_, _) => _radialMenu?.ReloadTheme());
        contextMenu.Items.Add(new Forms.ToolStripSeparator());

        _updateTrayItem = new Forms.ToolStripMenuItem(
            $"Проверить обновления ({_updateService?.CurrentVersionTag ?? "v0.1.0"})",
            null,
            (_, _) => HandleTrayUpdateClick());
        contextMenu.Items.Add(_updateTrayItem);
        contextMenu.Items.Add(new Forms.ToolStripSeparator());

        if (isAdmin)
        {
            var adminItem = new Forms.ToolStripMenuItem("Запущено от администратора")
            {
                Enabled = false,
                Checked = true
            };
            contextMenu.Items.Add(adminItem);
        }
        else
        {
            contextMenu.Items.Add("Перезапустить от администратора", null, (_, _) => RestartAsAdministrator());
        }

        contextMenu.Items.Add(new Forms.ToolStripSeparator());
        contextMenu.Items.Add("Выход", null, (_, _) => Shutdown());

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _generatedTrayIcon,
            Text = isAdmin ? "SoundScrollHub (Админ)" : "SoundScrollHub",
            ContextMenuStrip = contextMenu,
            Visible = true
        };

        _trayIcon.DoubleClick += (_, _) => ToggleMenu();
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

    private static Icon CreateMinimalTrayIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            var resourceInfo = GetResourceStream(uri);
            if (resourceInfo?.Stream != null)
            {
                using var stream = resourceInfo.Stream;
                return new Icon(stream, new System.Drawing.Size(32, 32));
            }
        }
        catch
        {
            // Fall through to GDI fallback if resource stream is unavailable.
        }

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var outerPen = new Pen(Color.FromArgb(237, 237, 237), 3f);
            using var fillBrush = new SolidBrush(Color.FromArgb(20, 20, 22));
            using var accentBrush = new SolidBrush(Color.FromArgb(229, 149, 0));

            g.FillEllipse(fillBrush, 3, 3, 26, 26);
            g.DrawEllipse(outerPen, 3, 3, 26, 26);
            g.FillEllipse(accentBrush, 11, 11, 10, 10);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _knobHook?.Dispose();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        _generatedTrayIcon?.Dispose();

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

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

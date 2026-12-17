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
using Forms = System.Windows.Forms;

namespace SoundScrollHub;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "SoundScrollHub.SingleInstance.Mutex";
    private const string RestartArg = "--restart";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private SettingsService? _settingsService;
    private GlobalKnobHook? _knobHook;
    private RadialMenuWindow? _radialMenu;
    private ConfigWindow? _configWindow;
    private Forms.NotifyIcon? _trayIcon;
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
        var showConfigOnStart = e.Args.Any(a => string.Equals(a, "--config", StringComparison.OrdinalIgnoreCase));

        DispatcherUnhandledException += (_, exArgs) =>
        {
            LogCrash(exArgs.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            if (exArgs.ExceptionObject is Exception ex)
            {
                LogCrash(ex);
            }
        };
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

        _settingsService = new SettingsService();
        _radialMenu = new RadialMenuWindow(_settingsService);
        _radialMenu.OpenConfigWindowRequested += ShowConfigWindow;

        InitializeTriggerTimers();
        InitializeTrayIcon();

        _knobHook = new GlobalKnobHook();
        _knobHook.KnobPressed += OnKnobPressed;
        _knobHook.KnobReleased += OnKnobReleased;
        _knobHook.KnobRotated += OnKnobRotated;
        _knobHook.EscapePressed += OnEscapePressed;
        _knobHook.Install();

        // Open the companion configuration window automatically once on first launch (or with --config).
        if (showConfigOnStart || !_settingsService.Current.HasShownConfigWindow)
        {
            _settingsService.Current.HasShownConfigWindow = true;
            _settingsService.Save();
            ShowConfigWindow();
        }
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SoundScrollHub");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]\n{ex}\n\n");
        }
        catch
        {
            // Ignore logging errors.
        }
    }

    private void ShowConfigWindow()
    {
        if (_settingsService == null || _radialMenu == null)
        {
            return;
        }

        _configWindow ??= new ConfigWindow(_settingsService, _radialMenu.Theme, _radialMenu.Icons);
        _configWindow.ShowAndActivate();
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
        contextMenu.Items.Add("Open Settings Window", null, (_, _) => ShowConfigWindow());
        contextMenu.Items.Add("Toggle Radial Wheel", null, (_, _) => ToggleMenu());
        contextMenu.Items.Add(new Forms.ToolStripSeparator());
        contextMenu.Items.Add("Open Themes Folder", null, (_, _) => OpenThemesFolder());
        contextMenu.Items.Add("Create Template Theme", null, (_, _) => CreateTemplateTheme());
        contextMenu.Items.Add("Reload Theme", null, (_, _) => _radialMenu?.ReloadTheme());
        contextMenu.Items.Add(new Forms.ToolStripSeparator());

        if (isAdmin)
        {
            var adminItem = new Forms.ToolStripMenuItem("Running as Administrator")
            {
                Enabled = false,
                Checked = true
            };
            contextMenu.Items.Add(adminItem);
        }
        else
        {
            contextMenu.Items.Add("Restart as Administrator", null, (_, _) => RestartAsAdministrator());
        }

        contextMenu.Items.Add(new Forms.ToolStripSeparator());
        contextMenu.Items.Add("Exit", null, (_, _) => Shutdown());

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _generatedTrayIcon,
            Text = isAdmin ? "SoundScrollHub (Admin)" : "SoundScrollHub",
            ContextMenuStrip = contextMenu,
            Visible = true
        };

        _trayIcon.DoubleClick += (_, _) => ShowConfigWindow();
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
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var outerPen = new Pen(Color.FromArgb(244, 244, 245), 3f);
            using var fillBrush = new SolidBrush(Color.FromArgb(24, 24, 27));
            using var accentBrush = new SolidBrush(Color.FromArgb(245, 158, 11));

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
        _configWindow?.ForceClose();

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

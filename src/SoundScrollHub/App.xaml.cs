using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using SoundScrollHub.Input;
using SoundScrollHub.UI;
using Forms = System.Windows.Forms;

namespace SoundScrollHub;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "SoundScrollHub.SingleInstance.Mutex";
    private const string RestartArg = "--restart";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private GlobalKnobHook? _knobHook;
    private RadialMenuWindow? _radialMenu;
    private Forms.NotifyIcon? _trayIcon;
    private Icon? _generatedTrayIcon;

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

        _radialMenu = new RadialMenuWindow();
        InitializeTrayIcon();

        _knobHook = new GlobalKnobHook();
        _knobHook.KnobPressed += OnKnobPressed;
        _knobHook.KnobRotated += OnKnobRotated;
        _knobHook.EscapePressed += OnEscapePressed;
        _knobHook.Install();
    }

    private bool OnKnobPressed()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_radialMenu == null)
            {
                return;
            }

            if (_radialMenu.IsMenuOpen)
            {
                _radialMenu.HandleConfirmPress();
            }
            else
            {
                _radialMenu.ShowAtCursor();
            }
        });
        return true;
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
        contextMenu.Items.Add("Toggle Menu", null, (_, _) => ToggleMenu());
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

        _trayIcon.DoubleClick += (_, _) => ToggleMenu();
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

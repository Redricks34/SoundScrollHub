using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows;
using SoundScrollHub.Input;
using SoundScrollHub.UI;
using Forms = System.Windows.Forms;

namespace SoundScrollHub;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "SoundScrollHub.SingleInstance.Mutex";

    private Mutex? _singleInstanceMutex;
    private GlobalKnobHook? _knobHook;
    private RadialMenuWindow? _radialMenu;
    private Forms.NotifyIcon? _trayIcon;
    private Icon? _generatedTrayIcon;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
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

        var contextMenu = new Forms.ContextMenuStrip();
        contextMenu.Items.Add("Toggle Menu", null, (_, _) => ToggleMenu());
        contextMenu.Items.Add(new Forms.ToolStripSeparator());
        contextMenu.Items.Add("Exit", null, (_, _) => Shutdown());

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _generatedTrayIcon,
            Text = "SoundScrollHub",
            ContextMenuStrip = contextMenu,
            Visible = true
        };

        _trayIcon.DoubleClick += (_, _) => ToggleMenu();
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
        _singleInstanceMutex?.Dispose();

        base.OnExit(e);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

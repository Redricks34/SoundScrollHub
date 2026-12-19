using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace SoundScrollHub.Native;

internal sealed class TrayMenuItem
{
    public string Text { get; set; } = string.Empty;
    public bool IsSeparator { get; init; }
    public bool Enabled { get; set; } = true;
    public bool Checked { get; set; }
    public Action? OnClick { get; init; }

    public static TrayMenuItem Separator() => new() { IsSeparator = true };
}

/// <summary>
/// Lightweight zero-WinForms system tray icon using native Shell_NotifyIconW + Win32 popup menu.
/// Automatically restores the tray icon if Windows Explorer restarts.
/// </summary>
internal sealed class NativeTrayIcon : IDisposable
{
    private const int WmUser = 0x0400;
    private const int WmTrayCallback = WmUser + 0x55;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint MfChecked = 0x00000008;
    private const uint MfGrayed = 0x00000001;

    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmBottomAlign = 0x0020;

    private readonly HwndSource _messageWindow;
    private readonly uint _taskbarCreatedMsg;
    private readonly List<TrayMenuItem> _menuItems;
    private readonly IntPtr _hIcon;
    private readonly bool _ownsIcon;
    private string _tooltip;
    private bool _disposed;

    public event Action? DoubleClicked;

    public NativeTrayIcon(string tooltip, List<TrayMenuItem> menuItems)
    {
        _tooltip = tooltip;
        _menuItems = menuItems;
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");

        var parameters = new HwndSourceParameters("SoundScrollHubTrayHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);

        (_hIcon, _ownsIcon) = LoadAppSmallIcon();
        AddOrUpdateNotifyIcon(NimAdd);
    }

    public void UpdateTooltip(string tooltip)
    {
        _tooltip = tooltip;
        if (!_disposed)
        {
            AddOrUpdateNotifyIcon(NimModify);
        }
    }

    private void AddOrUpdateNotifyIcon(uint message)
    {
        var data = new NotifyIconData
        {
            CbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            HWnd = _messageWindow.Handle,
            UId = 1,
            UFlags = NifMessage | NifIcon | NifTip,
            UCallbackMessage = WmTrayCallback,
            HIcon = _hIcon,
            SzTip = _tooltip.Length > 127 ? _tooltip.Substring(0, 127) : _tooltip
        };

        Shell_NotifyIcon(message, ref data);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmTrayCallback)
        {
            var eventId = lParam.ToInt32() & 0xFFFF;
            if (eventId == WmLButtonDblClk)
            {
                DoubleClicked?.Invoke();
                handled = true;
            }
            else if (eventId == WmRButtonUp || eventId == WmContextMenu)
            {
                ShowContextMenu();
                handled = true;
            }
        }
        else if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            AddOrUpdateNotifyIcon(NimAdd);
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        var hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var actionMap = new Dictionary<uint, Action>();
            uint nextId = 1000;

            foreach (var item in _menuItems)
            {
                if (item.IsSeparator)
                {
                    AppendMenu(hMenu, MfSeparator, UIntPtr.Zero, null);
                    continue;
                }

                var flags = MfString;
                if (!item.Enabled) flags |= MfGrayed;
                if (item.Checked) flags |= MfChecked;

                var id = nextId++;
                AppendMenu(hMenu, flags, (UIntPtr)id, item.Text);
                if (item.OnClick != null)
                {
                    actionMap[id] = item.OnClick;
                }
            }

            GetCursorPos(out var pt);
            SetForegroundWindow(_messageWindow.Handle);
            var selected = TrackPopupMenuEx(
                hMenu,
                TpmRightButton | TpmReturnCmd | TpmBottomAlign,
                pt.X,
                pt.Y,
                _messageWindow.Handle,
                IntPtr.Zero);
            PostMessage(_messageWindow.Handle, 0, IntPtr.Zero, IntPtr.Zero);

            if (selected > 0 && actionMap.TryGetValue((uint)selected, out var action))
            {
                action();
            }
        }
        finally
        {
            DestroyMenu(hMenu);
        }
    }

    private static (IntPtr HIcon, bool Owns) LoadAppSmallIcon()
    {
        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            var smallIcons = new IntPtr[1];
            var largeIcons = new IntPtr[1];
            var extracted = ExtractIconEx(exePath, 0, largeIcons, smallIcons, 1);
            if (extracted > 0)
            {
                if (smallIcons[0] != IntPtr.Zero)
                {
                    if (largeIcons[0] != IntPtr.Zero) DestroyIcon(largeIcons[0]);
                    return (smallIcons[0], true);
                }

                if (largeIcons[0] != IntPtr.Zero)
                {
                    return (largeIcons[0], true);
                }
            }
        }

        // Fallback to standard Windows application icon if exe has no embedded icon.
        return (LoadIcon(IntPtr.Zero, new IntPtr(32512)), false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        var data = new NotifyIconData
        {
            CbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            HWnd = _messageWindow.Handle,
            UId = 1
        };
        Shell_NotifyIcon(NimDelete, ref data);

        if (_ownsIcon && _hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
        }

        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint CbSize;
        public IntPtr HWnd;
        public uint UId;
        public uint UFlags;
        public uint UCallbackMessage;
        public IntPtr HIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string SzTip;
        public uint DwState;
        public uint DwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string SzInfo;
        public uint UTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string SzInfoTitle;
        public uint DwInfoFlags;
        public Guid GuidItem;
        public IntPtr HBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Win32Helper.PointInt lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
}

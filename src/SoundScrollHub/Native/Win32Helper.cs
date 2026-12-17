using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SoundScrollHub.Native;

internal static class Win32Helper
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int MdtEffectiveDpi = 0;

    private static readonly IntPtr HwndTopMost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

    [StructLayout(LayoutKind.Sequential)]
    public struct PointInt
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RectInt
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int CbSize;
        public RectInt RcMonitor;
        public RectInt RcWork;
        public uint DwFlags;
    }

    public static PointInt GetCursorPosition()
    {
        GetCursorPos(out var pt);
        return pt;
    }

    /// <summary>
    /// Returns the cursor position and the active monitor's working area in WPF DIPs.
    /// </summary>
    public static (System.Windows.Point CursorDip, Rect WorkAreaDip) GetCursorAndWorkAreaInDips()
    {
        var cursorPx = GetCursorPosition();
        var hMonitor = MonitorFromPoint(cursorPx, MonitorDefaultToNearest);

        double dpiX = 96.0;
        double dpiY = 96.0;
        if (hMonitor != IntPtr.Zero && GetDpiForMonitor(hMonitor, MdtEffectiveDpi, out var x, out var y) == 0)
        {
            dpiX = x;
            dpiY = y;
        }

        var scaleX = 96.0 / dpiX;
        var scaleY = 96.0 / dpiY;

        var cursorDip = new System.Windows.Point(cursorPx.X * scaleX, cursorPx.Y * scaleY);

        var monitorInfo = new MonitorInfo { CbSize = Marshal.SizeOf<MonitorInfo>() };
        if (hMonitor != IntPtr.Zero && GetMonitorInfo(hMonitor, ref monitorInfo))
        {
            var r = monitorInfo.RcWork;
            var workDip = new Rect(
                r.Left * scaleX,
                r.Top * scaleY,
                (r.Right - r.Left) * scaleX,
                (r.Bottom - r.Top) * scaleY);
            return (cursorDip, workDip);
        }

        return (cursorDip, SystemParameters.WorkArea);
    }

    /// <summary>
    /// Returns the working area (in WPF DIPs) of the monitor nearest to the given DIP point.
    /// </summary>
    public static Rect GetWorkAreaForDipPoint(System.Windows.Point pointDip)
    {
        // Convert approximate DIPs to physical pixels using primary DPI for MonitorFromPoint lookup.
        var cursorPx = GetCursorPosition();
        var hRef = MonitorFromPoint(cursorPx, MonitorDefaultToNearest);
        double refDpiX = 96.0;
        double refDpiY = 96.0;
        if (hRef != IntPtr.Zero && GetDpiForMonitor(hRef, MdtEffectiveDpi, out var rx, out var ry) == 0)
        {
            refDpiX = rx;
            refDpiY = ry;
        }

        var probePx = new PointInt
        {
            X = (int)Math.Round(pointDip.X * (refDpiX / 96.0)),
            Y = (int)Math.Round(pointDip.Y * (refDpiY / 96.0))
        };

        var hMonitor = MonitorFromPoint(probePx, MonitorDefaultToNearest);
        double dpiX = 96.0;
        double dpiY = 96.0;
        if (hMonitor != IntPtr.Zero && GetDpiForMonitor(hMonitor, MdtEffectiveDpi, out var x, out var y) == 0)
        {
            dpiX = x;
            dpiY = y;
        }

        var scaleX = 96.0 / dpiX;
        var scaleY = 96.0 / dpiY;

        var monitorInfo = new MonitorInfo { CbSize = Marshal.SizeOf<MonitorInfo>() };
        if (hMonitor != IntPtr.Zero && GetMonitorInfo(hMonitor, ref monitorInfo))
        {
            var r = monitorInfo.RcWork;
            return new Rect(
                r.Left * scaleX,
                r.Top * scaleY,
                (r.Right - r.Left) * scaleX,
                (r.Bottom - r.Top) * scaleY);
        }

        return SystemParameters.WorkArea;
    }

    /// <summary>
    /// Marks a WPF window as non-activating, click-through (mouse-transparent), and hidden from Alt+Tab.
    /// </summary>
    public static void ApplyOverlayWindowStyles(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var exStyle = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, exStyle | WsExToolWindow | WsExNoActivate | WsExTransparent);
    }

    /// <summary>
    /// Dynamically enables or disables WS_EX_TRANSPARENT so the wheel is normally click-through,
    /// but unlocks mouse drag-and-drop while editing petal layouts.
    /// </summary>
    public static void SetOverlayClickThrough(Window window, bool clickThrough)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var exStyle = GetWindowLong(hwnd, GwlExStyle);
        var updated = clickThrough
            ? (exStyle | WsExTransparent)
            : (exStyle & ~WsExTransparent);
        SetWindowLong(hwnd, GwlExStyle, updated);
    }

    /// <summary>
    /// Re-asserts HWND_TOPMOST without activating the window so the overlay rises above
    /// the taskbar and other topmost windows (e.g. PiP players) every time it opens.
    /// </summary>
    public static void BringToTopMostNoActivate(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(
            hwnd,
            HwndTopMost,
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out PointInt lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(PointInt pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);
}

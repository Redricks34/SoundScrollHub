using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SoundScrollHub.Input;

/// <summary>
/// Global low-level keyboard hook that intercepts hardware knob events
/// (VK_VOLUME_MUTE, VK_VOLUME_UP, VK_VOLUME_DOWN) and Escape.
/// </summary>
public sealed class GlobalKnobHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyUp = 0x0105;

    private const uint VkVolumeMute = 0xAD;
    private const uint VkVolumeDown = 0xAE;
    private const uint VkVolumeUp = 0xAF;
    private const uint VkEscape = 0x1B;

    private readonly LowLevelKeyboardProc _hookProc;
    private IntPtr _hookHandle = IntPtr.Zero;
    private bool _isMuteDown;
    private bool _swallowedVolumeUp;
    private bool _swallowedVolumeDown;
    private bool _disposed;

    /// <summary>
    /// Fired when the knob button (VK_VOLUME_MUTE) is pressed.
    /// Return true to swallow the key event so Windows does not mute audio.
    /// </summary>
    public event Func<bool>? KnobPressed;

    /// <summary>
    /// Fired when the knob is rotated. Delta is +1 (clockwise / Volume Up) or -1 (counter-clockwise / Volume Down).
    /// Return true to swallow the key event so Windows does not change volume.
    /// </summary>
    public event Func<int, bool>? KnobRotated;

    /// <summary>
    /// Fired when Escape is pressed.
    /// Return true to swallow the key event.
    /// </summary>
    public event Func<bool>? EscapePressed;

    public GlobalKnobHook()
    {
        _hookProc = HookCallback;
    }

    public void Install()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            return;
        }

        using var currentProcess = Process.GetCurrentProcess();
        using var currentModule = currentProcess.MainModule;
        var moduleHandle = currentModule != null
            ? GetModuleHandle(currentModule.ModuleName)
            : IntPtr.Zero;

        _hookHandle = SetWindowsHookEx(WhKeyboardLl, _hookProc, moduleHandle, 0);
        if (_hookHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"Failed to install keyboard hook. Win32 error: {Marshal.GetLastWin32Error()}");
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var msg = wParam.ToInt32();
            var isKeyDown = msg == WmKeyDown || msg == WmSysKeyDown;
            var isKeyUp = msg == WmKeyUp || msg == WmSysKeyUp;

            if (isKeyDown || isKeyUp)
            {
                var hookStruct = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);

                switch (hookStruct.VkCode)
                {
                    case VkVolumeMute:
                        if (isKeyDown)
                        {
                            if (_isMuteDown)
                            {
                                // Ignore key auto-repeat while holding the knob down
                                return KnobPressed != null ? (IntPtr)1 : CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                            }

                            _isMuteDown = true;
                            if (InvokeHandlers(KnobPressed))
                            {
                                return (IntPtr)1;
                            }
                        }
                        else
                        {
                            _isMuteDown = false;
                            if (KnobPressed != null)
                            {
                                // Swallow matching key-up for mute when we own the knob press
                                return (IntPtr)1;
                            }
                        }
                        break;

                    case VkVolumeUp:
                        if (isKeyDown)
                        {
                            if (InvokeHandlers(KnobRotated, 1))
                            {
                                _swallowedVolumeUp = true;
                                return (IntPtr)1;
                            }
                            _swallowedVolumeUp = false;
                        }
                        else if (_swallowedVolumeUp)
                        {
                            _swallowedVolumeUp = false;
                            return (IntPtr)1;
                        }
                        break;

                    case VkVolumeDown:
                        if (isKeyDown)
                        {
                            if (InvokeHandlers(KnobRotated, -1))
                            {
                                _swallowedVolumeDown = true;
                                return (IntPtr)1;
                            }
                            _swallowedVolumeDown = false;
                        }
                        else if (_swallowedVolumeDown)
                        {
                            _swallowedVolumeDown = false;
                            return (IntPtr)1;
                        }
                        break;

                    case VkEscape:
                        if (isKeyDown && InvokeHandlers(EscapePressed))
                        {
                            return (IntPtr)1;
                        }
                        break;
                }
            }
        }

        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private static bool InvokeHandlers(Func<bool>? handlers)
    {
        if (handlers == null)
        {
            return false;
        }

        var handled = false;
        foreach (var d in handlers.GetInvocationList())
        {
            if (d is Func<bool> func && func())
            {
                handled = true;
            }
        }
        return handled;
    }

    private static bool InvokeHandlers(Func<int, bool>? handlers, int arg)
    {
        if (handlers == null)
        {
            return false;
        }

        var handled = false;
        foreach (var d in handlers.GetInvocationList())
        {
            if (d is Func<int, bool> func && func(arg))
            {
                handled = true;
            }
        }
        return handled;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }

        _disposed = true;
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int idHook,
        LowLevelKeyboardProc lpfn,
        IntPtr hMod,
        uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(
        IntPtr hhk,
        int nCode,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using SoundScrollHub.Settings;

namespace SoundScrollHub.Input;

/// <summary>
/// Global low-level keyboard hook that supports both hardware rotary encoder events
/// (VK_VOLUME_MUTE, VK_VOLUME_UP, VK_VOLUME_DOWN) and customizable keyboard controls.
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
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12; // Alt
    private const int VkShift = 0x10;

    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private static readonly IntPtr SyntheticExtraInfo = new(0x53534801);

    private readonly LowLevelKeyboardProc _hookProc;
    private IntPtr _hookHandle = IntPtr.Zero;
    private bool _isMuteDown;
    private bool _swallowedVolumeUp;
    private bool _swallowedVolumeDown;
    private bool _isOpenHotkeyDown;
    private bool _isConfirmKeyDown;
    private bool _swallowedLeft;
    private bool _swallowedRight;
    private bool _disposed;

    private bool _isSuspended;
    private InputControlMode _controlMode = InputControlMode.Encoder;

    /// <summary>
    /// Temporarily suspends interception (e.g. while recording new key bindings in InputSettingsWindow).
    /// </summary>
    public bool IsSuspended
    {
        get => _isSuspended;
        set
        {
            _isSuspended = value;
            if (value)
            {
                ResetState();
            }
        }
    }

    public InputControlMode ControlMode
    {
        get => _controlMode;
        set
        {
            if (_controlMode != value)
            {
                _controlMode = value;
                ResetState();
            }
        }
    }

    public void ResetState()
    {
        _isMuteDown = false;
        _swallowedVolumeUp = false;
        _swallowedVolumeDown = false;
        _isOpenHotkeyDown = false;
        _isConfirmKeyDown = false;
        _swallowedLeft = false;
        _swallowedRight = false;
    }

    public KeyboardControlBindings KeyboardBindings { get; set; } = new();

    /// <summary>
    /// Returns true while the radial menu is visible, so keyboard navigation keys are only intercepted when open.
    /// </summary>
    public Func<bool>? IsMenuOpenProvider { get; set; }

    /// <summary>
    /// Fired when the knob button (VK_VOLUME_MUTE) is pressed down (ignores key auto-repeat).
    /// Return true to swallow the key event so Windows does not mute audio.
    /// </summary>
    public event Func<bool>? KnobPressed;

    /// <summary>
    /// Fired when the knob button (VK_VOLUME_MUTE) is released.
    /// </summary>
    public event Action? KnobReleased;

    /// <summary>
    /// Fired when rotated clockwise (+1) or counter-clockwise (-1) by encoder or keyboard arrows.
    /// Return true to swallow the key event.
    /// </summary>
    public event Func<int, bool>? KnobRotated;

    /// <summary>
    /// Fired in Keyboard mode when the configured open/close hotkey is pressed.
    /// </summary>
    public event Func<bool>? KeyboardTogglePressed;

    /// <summary>
    /// Fired in Keyboard mode when the configured confirm key is pressed while the menu is open.
    /// </summary>
    public event Func<bool>? KeyboardConfirmPressed;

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
        if (nCode >= 0 && !IsSuspended)
        {
            var msg = wParam.ToInt32();
            var isKeyDown = msg == WmKeyDown || msg == WmSysKeyDown;
            var isKeyUp = msg == WmKeyUp || msg == WmSysKeyUp;

            if (isKeyDown || isKeyUp)
            {
                var hookStruct = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);

                // Pass through synthetic events injected by SoundScrollHub itself (e.g. forwarded Mute).
                if (hookStruct.DwExtraInfo == SyntheticExtraInfo)
                {
                    return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                }

                if (hookStruct.VkCode == VkEscape)
                {
                    if (isKeyDown && InvokeHandlers(EscapePressed))
                    {
                        return (IntPtr)1;
                    }
                    return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                }

                if (ControlMode == InputControlMode.Encoder)
                {
                    if (HandleEncoderKey(hookStruct.VkCode, isKeyDown))
                    {
                        return (IntPtr)1;
                    }
                }
                else
                {
                    if (HandleKeyboardModeKey((int)hookStruct.VkCode, isKeyDown))
                    {
                        return (IntPtr)1;
                    }
                }
            }
        }

        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private bool HandleEncoderKey(uint vkCode, bool isKeyDown)
    {
        switch (vkCode)
        {
            case VkVolumeMute:
                if (isKeyDown)
                {
                    if (_isMuteDown)
                    {
                        return KnobPressed != null;
                    }

                    _isMuteDown = true;
                    return InvokeHandlers(KnobPressed);
                }
                else
                {
                    _isMuteDown = false;
                    KnobReleased?.Invoke();
                    return KnobPressed != null;
                }

            case VkVolumeUp:
                if (isKeyDown)
                {
                    if (InvokeHandlers(KnobRotated, 1))
                    {
                        _swallowedVolumeUp = true;
                        return true;
                    }
                    _swallowedVolumeUp = false;
                }
                else if (_swallowedVolumeUp)
                {
                    _swallowedVolumeUp = false;
                    return true;
                }
                break;

            case VkVolumeDown:
                if (isKeyDown)
                {
                    if (InvokeHandlers(KnobRotated, -1))
                    {
                        _swallowedVolumeDown = true;
                        return true;
                    }
                    _swallowedVolumeDown = false;
                }
                else if (_swallowedVolumeDown)
                {
                    _swallowedVolumeDown = false;
                    return true;
                }
                break;
        }

        return false;
    }

    private bool HandleKeyboardModeKey(int vkCode, bool isKeyDown)
    {
        var b = KeyboardBindings;

        // 1. Open / toggle hotkey (works globally whether menu is open or closed)
        if (vkCode == b.OpenKeyVk)
        {
            if (isKeyDown)
            {
                if (_isOpenHotkeyDown)
                {
                    return true;
                }

                if (GetCurrentModifiers() == b.OpenModifiers)
                {
                    _isOpenHotkeyDown = true;
                    return InvokeHandlers(KeyboardTogglePressed);
                }
            }
            else if (_isOpenHotkeyDown)
            {
                _isOpenHotkeyDown = false;
                return true;
            }
        }

        // 2. Navigation & confirm keys (ONLY intercepted while the radial menu is open)
        var isMenuOpen = IsMenuOpenProvider?.Invoke() == true;

        if (vkCode == b.RotateLeftVk)
        {
            if (isKeyDown && isMenuOpen)
            {
                if (InvokeHandlers(KnobRotated, -1))
                {
                    _swallowedLeft = true;
                    return true;
                }
            }
            else if (!isKeyDown && _swallowedLeft)
            {
                _swallowedLeft = false;
                return true;
            }
        }

        if (vkCode == b.RotateRightVk)
        {
            if (isKeyDown && isMenuOpen)
            {
                if (InvokeHandlers(KnobRotated, 1))
                {
                    _swallowedRight = true;
                    return true;
                }
            }
            else if (!isKeyDown && _swallowedRight)
            {
                _swallowedRight = false;
                return true;
            }
        }

        if (vkCode == b.ConfirmVk)
        {
            if (isKeyDown && isMenuOpen)
            {
                if (_isConfirmKeyDown)
                {
                    return true;
                }

                _isConfirmKeyDown = true;
                return InvokeHandlers(KeyboardConfirmPressed);
            }
            else if (!isKeyDown && _isConfirmKeyDown)
            {
                _isConfirmKeyDown = false;
                return true;
            }
        }

        return false;
    }

    private static KeyModifiers GetCurrentModifiers()
    {
        var mods = KeyModifiers.None;
        if ((GetAsyncKeyState(VkControl) & 0x8000) != 0) mods |= KeyModifiers.Ctrl;
        if ((GetAsyncKeyState(VkMenu) & 0x8000) != 0) mods |= KeyModifiers.Alt;
        if ((GetAsyncKeyState(VkShift) & 0x8000) != 0) mods |= KeyModifiers.Shift;
        return mods;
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

    /// <summary>
    /// Sends a real Windows VK_VOLUME_MUTE press+release tagged so our own hook ignores it.
    /// Used in DoublePress and Hold modes when a short single press should perform normal system mute.
    /// </summary>
    public static void SendSyntheticVolumeMute()
    {
        var inputs = new InputStruct[2];
        inputs[0].Type = InputKeyboard;
        inputs[0].Union.Keyboard = new KeyboardInput
        {
            Vk = (ushort)VkVolumeMute,
            Flags = 0,
            ExtraInfo = SyntheticExtraInfo
        };

        inputs[1].Type = InputKeyboard;
        inputs[1].Union.Keyboard = new KeyboardInput
        {
            Vk = (ushort)VkVolumeMute,
            Flags = KeyEventFKeyUp,
            ExtraInfo = SyntheticExtraInfo
        };

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<InputStruct>());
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

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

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

    [StructLayout(LayoutKind.Sequential)]
    private struct InputStruct
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint DwFlags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, InputStruct[] pInputs, int cbSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}

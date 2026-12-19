using System.Text;
using System.Windows.Input;
using SoundScrollHub.Settings;

namespace SoundScrollHub.Input;

/// <summary>
/// Human-readable formatting and WPF-to-Win32 VK conversion for keyboard bindings.
/// </summary>
public static class VkKeyFormatter
{
    public static bool IsModifierVk(int vk) =>
        vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C;

    public static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin
            or Key.System;

    public static int ToVirtualKey(Key key) => KeyInterop.VirtualKeyFromKey(key);

    public static KeyModifiers FromWpfModifiers(ModifierKeys mods)
    {
        var result = KeyModifiers.None;
        if (mods.HasFlag(ModifierKeys.Control)) result |= KeyModifiers.Ctrl;
        if (mods.HasFlag(ModifierKeys.Alt)) result |= KeyModifiers.Alt;
        if (mods.HasFlag(ModifierKeys.Shift)) result |= KeyModifiers.Shift;
        return result;
    }

    public static string FormatHotkey(KeyModifiers mods, int vk)
    {
        var sb = new StringBuilder();
        if (mods.HasFlag(KeyModifiers.Ctrl)) sb.Append("Ctrl + ");
        if (mods.HasFlag(KeyModifiers.Alt)) sb.Append("Alt + ");
        if (mods.HasFlag(KeyModifiers.Shift)) sb.Append("Shift + ");
        sb.Append(FormatKey(vk));
        return sb.ToString();
    }

    public static string FormatKey(int vk)
    {
        return vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x14 => "CapsLock",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "PgUp",
            0x22 => "PgDn",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            0x2C => "PrtSc",
            0x2D => "Insert",
            0x2E => "Delete",
            0x6A => "Num *",
            0x6B => "Num +",
            0x6D => "Num -",
            0x6E => "Num .",
            0x6F => "Num /",
            0x91 => "ScrLk",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "~",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            >= 0x30 and <= 0x39 => ((char)vk).ToString(),
            >= 0x41 and <= 0x5A => ((char)vk).ToString(),
            >= 0x60 and <= 0x69 => $"Num {vk - 0x60}",
            >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
            _ => $"0x{vk:X2}"
        };
    }
}

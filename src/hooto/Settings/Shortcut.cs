using System.Windows.Forms;

namespace Hooto.Settings;

internal sealed record Shortcut(Keys Key, Keys Modifiers = Keys.None)
{
    private const Keys AllowedModifiers = Keys.Control | Keys.Alt | Keys.Shift;

    internal static Shortcut ControlDefault => new(Keys.RControlKey);

    internal static Shortcut DictationDefault => new(Keys.RMenu);

    internal static Shortcut FromLegacy(Hotkey key) => key switch
    {
        Hotkey.RightCtrl => ControlDefault,
        Hotkey.RightShift => new(Keys.RShiftKey),
        Hotkey.Pause => new(Keys.Pause),
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };

    internal bool IsValid
    {
        get
        {
            if (((int)Key & ~(int)Keys.KeyCode) != 0) return false;
            if (((int)Modifiers & ~(int)AllowedModifiers) != 0) return false;
            var key = Key & Keys.KeyCode;
            if (key == Keys.None || key is Keys.LWin or Keys.RWin or Keys.Sleep or
                Keys.ProcessKey or Keys.Packet or Keys.NoName) return false;
            if (IsModifier(key))
                return Modifiers == Keys.None && IsSideModifier(key);
            if (Modifiers == Keys.None)
                return IsSafeSingle(key);
            if (key == Keys.Delete && (Modifiers & (Keys.Control | Keys.Alt)) == (Keys.Control | Keys.Alt))
                return false;
            return IsRealKey(key);
        }
    }

    internal string Label(bool chinese)
    {
        var parts = new List<string>(4);
        if ((Modifiers & Keys.Control) != Keys.None) parts.Add("Ctrl");
        if ((Modifiers & Keys.Alt) != Keys.None) parts.Add("Alt");
        if ((Modifiers & Keys.Shift) != Keys.None) parts.Add("Shift");
        parts.Add(KeyLabel(Key & Keys.KeyCode, chinese));
        return string.Join("+", parts);
    }

    internal bool Conflicts(Shortcut other) =>
        other is not null && Key == other.Key && Modifiers == other.Modifiers;

    private static bool IsSideModifier(Keys key) => key is Keys.LShiftKey or Keys.RShiftKey or
        Keys.LControlKey or Keys.RControlKey or Keys.LMenu or Keys.RMenu;

    private static bool IsModifier(Keys key) => key is Keys.ShiftKey or Keys.ControlKey or Keys.Menu or
        Keys.LShiftKey or Keys.RShiftKey or Keys.LControlKey or Keys.RControlKey or Keys.LMenu or Keys.RMenu;

    private static bool IsSafeSingle(Keys key)
    {
        if (IsSideModifier(key)) return true;
        int code = (int)key;
        if (code is >= 0x70 and <= 0x87) return true;
        return code is 0x13 or 0x2C or 0x91 || code is >= 0xA6 and <= 0xB7;
    }

    private static bool IsRealKey(Keys key)
    {
        int code = (int)key;
        return code is 0x08 or 0x09 or 0x0D or 0x13 or 0x14 or 0x1B or 0x20 or 0x5D ||
               code is >= 0x21 and <= 0x2E ||
               code is >= 0x30 and <= 0x39 ||
               code is >= 0x41 and <= 0x5A ||
               code is >= 0x60 and <= 0x87 ||
               code is 0x90 or 0x91 ||
               code is >= 0xA6 and <= 0xB7 ||
               code is >= 0xBA and <= 0xC0 ||
               code is >= 0xDB and <= 0xE2;
    }

    private static string KeyLabel(Keys key, bool chinese)
    {
        int code = (int)key;
        if (code is >= 0x30 and <= 0x39) return ((char)code).ToString();
        if (code is >= 0x41 and <= 0x5A) return ((char)code).ToString();
        if (code is >= 0x70 and <= 0x87) return $"F{code - 0x70 + 1}";
        if (code is >= 0x60 and <= 0x69) return chinese ? $"小键盘 {code - 0x60}" : $"Num {code - 0x60}";
        return code switch
        {
            0x00 => chinese ? "无" : "None",
            0x08 => chinese ? "退格" : "Backspace",
            0x09 => "Tab",
            0x0D => chinese ? "回车" : "Enter",
            0x10 => "Shift",
            0x11 => "Ctrl",
            0x12 => "Alt",
            0x13 => "Pause",
            0x14 => "Caps Lock",
            0x1B => "Esc",
            0x20 => chinese ? "空格" : "Space",
            0x21 => "Page Up",
            0x22 => "Page Down",
            0x23 => "End",
            0x24 => "Home",
            0x25 => chinese ? "左" : "Left",
            0x26 => chinese ? "上" : "Up",
            0x27 => chinese ? "右" : "Right",
            0x28 => chinese ? "下" : "Down",
            0x2C => "Print Screen",
            0x2D => chinese ? "插入" : "Insert",
            0x2E => chinese ? "删除" : "Delete",
            0x5B => chinese ? "左 Win" : "Left Win",
            0x5C => chinese ? "右 Win" : "Right Win",
            0x5D => "Menu",
            0x6A => "Num *",
            0x6B => "Num +",
            0x6C => "Num ,",
            0x6D => "Num -",
            0x6E => "Num .",
            0x6F => "Num /",
            0x90 => "Num Lock",
            0x91 => "Scroll Lock",
            0xA0 => chinese ? "左 Shift" : "Left Shift",
            0xA1 => chinese ? "右 Shift" : "Right Shift",
            0xA2 => chinese ? "左 Ctrl" : "Left Ctrl",
            0xA3 => chinese ? "右 Ctrl" : "Right Ctrl",
            0xA4 => chinese ? "左 Alt" : "Left Alt",
            0xA5 => chinese ? "右 Alt" : "Right Alt",
            0xA6 => "Browser Back",
            0xA7 => "Browser Forward",
            0xA8 => "Browser Refresh",
            0xA9 => "Browser Stop",
            0xAA => "Browser Search",
            0xAB => "Browser Favorites",
            0xAC => "Browser Home",
            0xAD => "Volume Mute",
            0xAE => "Volume Down",
            0xAF => "Volume Up",
            0xB0 => "Next Track",
            0xB1 => "Previous Track",
            0xB2 => "Media Stop",
            0xB3 => "Play/Pause",
            0xB4 => "Mail",
            0xB5 => "Media",
            0xB6 => "App 1",
            0xB7 => "App 2",
            0xBA => "Semicolon",
            0xBB => "Plus",
            0xBC => "Comma",
            0xBD => "Minus",
            0xBE => "Period",
            0xBF => "Slash",
            0xC0 => "Tilde",
            0xDB => "Open Bracket",
            0xDC => "Backslash",
            0xDD => "Close Bracket",
            0xDE => "Quotes",
            0xDF => "OEM 8",
            0xE2 => "OEM 102",
            _ => $"0x{code:X2}"
        };
    }
}

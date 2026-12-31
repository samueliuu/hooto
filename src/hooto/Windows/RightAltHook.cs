using System.Runtime.InteropServices;
using System.Windows.Forms;
using Shortcut = Hooto.Settings.Shortcut;
using Hooto.Core;
using Hooto.Settings;

namespace Hooto.Windows;

internal enum AltRoute { Pass, Consume, ForwardChord }

internal sealed class ModifierPress(Action<RightAlt> post, Keys primary)
{
    private long pressedTurn;

    internal AltRoute Route(long turn, Keys key, bool released, bool injected, bool modified)
    {
        if (injected) return AltRoute.Pass;
        if (pressedTurn == 0)
        {
            if (turn == 0 || key != primary || released || modified) return AltRoute.Pass;
            pressedTurn = turn;
            post(new RightAlt(turn, AltGesture.Press));
            return AltRoute.Consume;
        }

        if (key == primary && !released) return AltRoute.Consume;
        if (key != primary && released) return AltRoute.Pass;
        bool chord = key != primary;
        post(new RightAlt(pressedTurn, chord ? AltGesture.Chord : AltGesture.Tap));
        pressedTurn = 0;
        return chord ? AltRoute.ForwardChord : AltRoute.Consume;
    }
}

internal sealed class ShortcutPress(Action<RightAlt> post, Shortcut shortcut)
{
    private long pressedTurn;

    internal AltRoute Route(long turn, Keys key, bool released, bool injected, Keys modifiers, bool extraModifiers)
    {
        if (injected) return AltRoute.Pass;
        if (pressedTurn == 0)
        {
            if (turn == 0 || released || key != shortcut.Key ||
                modifiers != shortcut.Modifiers || extraModifiers)
                return AltRoute.Pass;
            pressedTurn = turn;
            post(new RightAlt(turn, AltGesture.Press));
            return AltRoute.Consume;
        }

        if (turn != pressedTurn || key != shortcut.Key) return AltRoute.Pass;
        if (!released) return AltRoute.Consume;
        post(new RightAlt(pressedTurn, AltGesture.Tap));
        pressedTurn = 0;
        return AltRoute.Consume;
    }
}

internal static class HookKeys
{
    internal static Keys Canonical(int key, int scan, int flags)
    {
        if (key is >= 0xA0 and <= 0xA5) return (Keys)key;
        bool extended = (flags & 0x01) != 0;
        return key switch
        {
            0x10 => scan == 0x36 ? Keys.RShiftKey : Keys.LShiftKey,
            0x11 => extended ? Keys.RControlKey : Keys.LControlKey,
            0x12 => extended ? Keys.RMenu : Keys.LMenu,
            _ => (Keys)key
        };
    }

    internal static bool IsTrackedModifier(Keys key) => key is Keys.LShiftKey or Keys.RShiftKey or
        Keys.ShiftKey or Keys.LControlKey or Keys.RControlKey or Keys.ControlKey or
        Keys.LMenu or Keys.RMenu or Keys.Menu or Keys.LWin or Keys.RWin;

    internal static bool IsSideModifier(Keys key) => key is Keys.LShiftKey or Keys.RShiftKey or
        Keys.LControlKey or Keys.RControlKey or Keys.LMenu or Keys.RMenu;

    internal static (Keys Modifiers, bool Extra) ModifierState(IEnumerable<Keys> held, Keys primary)
    {
        Keys modifiers = Keys.None;
        bool extra = false;
        foreach (var key in held)
        {
            if (key == primary) continue;
            if (key is Keys.LWin or Keys.RWin)
            {
                extra = true;
                continue;
            }
            var flag = key switch
            {
                Keys.LShiftKey or Keys.RShiftKey or Keys.ShiftKey => Keys.Shift,
                Keys.LControlKey or Keys.RControlKey or Keys.ControlKey => Keys.Control,
                Keys.LMenu or Keys.RMenu or Keys.Menu => Keys.Alt,
                _ => Keys.None
            };
            if (flag == Keys.None) continue;
            if ((modifiers & flag) != Keys.None) extra = true;
            else modifiers |= flag;
        }
        return (modifiers, extra);
    }
}

internal sealed class RightAltHook : IDisposable
{
    private const int KeyboardLowLevel = 13;
    private const int Injected = 0x10, Released = 0x80, Extended = 0x01;
    private delegate nint KeyboardProc(int code, nuint message, nint data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookExW(int id, KeyboardProc callback, nint module, uint thread);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nuint message, nint data);
    [DllImport("kernel32.dll")]
    private static extern nint GetModuleHandleW(nint name);

    private readonly Action<RightAlt> post;
    private readonly KeyboardProc callback;
    private readonly HashSet<Keys> held = [];
    private Shortcut dictation = Shortcut.DictationDefault;
    private nint hook;
    private long turn;
    private ModifierPress? modifierPress;
    private ShortcutPress? shortcutPress;
    private Keys pressKey;

    internal RightAltHook(Action<RightAlt> post)
    {
        this.post = post;
        callback = Filter;
    }

    internal Shortcut Dictation
    {
        get => Volatile.Read(ref dictation);
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!value.IsValid) throw new ArgumentException("Shortcut is not valid.", nameof(value));
            Volatile.Write(ref dictation, value);
        }
    }

    internal static long Target(Snapshot state) =>
        state.Phase == Phase.Listening && state.Preferences.AltTakeover ? state.Turn : 0;

    internal bool Update(Snapshot state)
    {
        long current = Target(state);
        if (current == turn) return true;
        Detach();
        if (current == 0) return true;
        hook = SetWindowsHookExW(KeyboardLowLevel, callback, GetModuleHandleW(0), 0);
        if (hook == 0) return false;
        var shortcut = Dictation;
        held.Clear();
        foreach (var key in WindowsKeys.HeldModifiers()) held.Add(key);
        if (shortcut.Modifiers == Keys.None && HookKeys.IsSideModifier(shortcut.Key))
        {
            pressKey = shortcut.Key;
            modifierPress = new ModifierPress(post, shortcut.Key);
        }
        else
        {
            shortcutPress = new ShortcutPress(post, shortcut);
        }
        turn = current;
        return true;
    }

    private nint Filter(int code, nuint message, nint data)
    {
        if (code == 0 && turn != 0)
        {
            int rawKey = Marshal.ReadInt32(data);
            int scan = Marshal.ReadInt32(data, 4);
            int flags = Marshal.ReadInt32(data, 8);
            bool released = (flags & Released) != 0;
            bool injected = (flags & Injected) != 0;
            if (!injected)
            {
                var key = HookKeys.Canonical(rawKey, scan, flags);
                if (HookKeys.IsTrackedModifier(key))
                {
                    if (released) held.Remove(key);
                    else held.Add(key);
                }
                var (modifiers, extra) = HookKeys.ModifierState(held, key);
                if (modifierPress != null)
                {
                    bool modified = !released && (modifiers != Keys.None || extra);
                    var route = modifierPress.Route(turn, key, released, false, modified);
                    if (route == AltRoute.Consume) return 1;
                    if (route == AltRoute.ForwardChord &&
                        WindowsKeys.ForwardChord(pressKey, (ushort)rawKey, (ushort)scan, (flags & Extended) != 0))
                        return 1;
                }
                else if (shortcutPress != null)
                {
                    var route = shortcutPress.Route(turn, key, released, false, modifiers, extra);
                    if (route == AltRoute.Consume) return 1;
                }
            }
        }
        return CallNextHookEx(hook, code, message, data);
    }

    private void Detach()
    {
        modifierPress = null;
        shortcutPress = null;
        held.Clear();
        pressKey = Keys.None;
        turn = 0;
        if (hook != 0) UnhookWindowsHookEx(hook);
        hook = 0;
    }

    public void Dispose()
    {
        Detach();
        GC.SuppressFinalize(this);
    }
}

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Shortcut = Hooto.Settings.Shortcut;
using Hooto.Core;
using Hooto.Settings;

namespace Hooto.Windows;

internal sealed class ControlGestures(Action<Gesture> send)
{
    private bool keyboardHeld, mouseHeld;

    internal void Keyboard(Gesture gesture) => Forward(gesture, ref keyboardHeld, mouseHeld);
    internal void Mouse(Gesture gesture) => Forward(gesture, ref mouseHeld, keyboardHeld);

    private void Forward(Gesture gesture, ref bool held, bool otherHeld)
    {
        if (gesture is Gesture.HoldStart or Gesture.HoldRelease or Gesture.HoldAbort or Gesture.Hotkey)
        {
            held = gesture == Gesture.HoldStart;
            if (otherHeld) return;
        }
        send(gesture);
    }
}

internal sealed class InputGestures
{
    internal const int HoldMilliseconds = 700;
    // Mapped Right Ctrl sometimes produces a second 16–32 ms pulse within 30 ms.
    private const int EchoMilliseconds = 40;
    private readonly Dictionary<int, Keys> held = [];
    private Shortcut selected = Shortcut.ControlDefault;
    private long? down;
    private (nint Device, long Up, long Duration)? lastTap;

    internal Gesture? SelectHotkey(Hotkey key) => SelectHotkey(Shortcut.FromLegacy(key));

    internal Gesture? SelectHotkey(Shortcut key)
    {
        if (!key.IsValid) throw new ArgumentException("Shortcut is not valid.", nameof(key));
        if (key == selected && key != Shortcut.ControlDefault) return null;
        var abort = AbortPress();
        selected = key;
        return abort;
    }

    private Gesture? AbortPress()
    {
        bool holding = selected == Shortcut.ControlDefault && down.HasValue;
        down = null;
        lastTap = null;
        return holding ? Gesture.HoldAbort : null;
    }

    internal Gesture? Keyboard(nint device, ushort scan, ushort flags, ushort key, long now)
    {
        // Injected keys and the dictation hotkey listener's echo have no device.
        if (device == 0 || key == 0xff) return null;
        bool released = (flags & 1) != 0;
        int prefix = flags & 6;
        int code = scan == 0 || key == 0x13 ? 0x10000 + key : scan | (prefix << 8);
        var canonical = CanonicalKey(scan, flags, key);
        bool changed = released ? held.Remove(code) : held.TryAdd(code, canonical);
        if (!changed) return Gesture.Activity;
        bool matches = canonical == selected.Key && ModifiersMatch(selected, code);
        if (!matches) return AbortPress() ?? Gesture.Activity;
        if (!released)
        {
            if (down.HasValue) return Gesture.Activity;
            down = now;
            return selected == Shortcut.ControlDefault ? Gesture.HoldStart : Gesture.Activity;
        }

        if (down is not long since) return Gesture.Activity;
        down = null;
        long duration = now - since;
        if (duration is < 0 or >= HoldMilliseconds)
        {
            lastTap = null;
            return selected == Shortcut.ControlDefault ? Gesture.HoldRelease : Gesture.Activity;
        }
        if (selected != Shortcut.ControlDefault) return Gesture.Hotkey;

        bool echo = lastTap is { } prior && prior.Device == device &&
            since - prior.Up is >= 0 and <= EchoMilliseconds &&
            Math.Min(duration, prior.Duration) <= EchoMilliseconds;
        if (echo) return Gesture.HoldAbort;
        lastTap = (device, now, duration);
        return Gesture.Hotkey;
    }

    private bool ModifiersMatch(Shortcut shortcut, int primaryCode)
    {
        Keys actual = Keys.None;
        int count = 0;
        foreach (var entry in held)
        {
            if (entry.Key == primaryCode) continue;
            var flag = ModifierFlag(entry.Value);
            if (flag == Keys.None || (actual & flag) != Keys.None) return false;
            actual |= flag;
            count++;
        }
        return count == ModifierCount(shortcut.Modifiers) && actual == shortcut.Modifiers;
    }

    private static Keys ModifierFlag(Keys key) => key switch
    {
        Keys.LShiftKey or Keys.RShiftKey or Keys.ShiftKey => Keys.Shift,
        Keys.LControlKey or Keys.RControlKey or Keys.ControlKey => Keys.Control,
        Keys.LMenu or Keys.RMenu or Keys.Menu => Keys.Alt,
        _ => Keys.None
    };

    private static int ModifierCount(Keys modifiers) =>
        ((modifiers & Keys.Control) != Keys.None ? 1 : 0) +
        ((modifiers & Keys.Alt) != Keys.None ? 1 : 0) +
        ((modifiers & Keys.Shift) != Keys.None ? 1 : 0);

    private static Keys CanonicalKey(ushort scan, ushort flags, ushort key)
    {
        if (key is >= 0xA0 and <= 0xA5) return (Keys)key;
        if (key == 0x13) return Keys.Pause;
        int prefix = flags & 6;
        return key switch
        {
            0x11 => prefix == 2 ? Keys.RControlKey : Keys.LControlKey,
            0x12 => prefix == 2 ? Keys.RMenu : Keys.LMenu,
            0x10 => scan == 0x36 ? Keys.RShiftKey : Keys.LShiftKey,
            _ => (Keys)key
        };
    }

    internal Gesture? Mouse(nint device, ushort buttons, int x, int y)
    {
        if (device == 0 || (buttons == 0 && x == 0 && y == 0)) return null;
        return buttons == 0 ? Gesture.Activity : AbortPress() ?? Gesture.Activity;
    }
}

internal sealed class RawInputWindow : NativeWindow, IDisposable
{
    private readonly InputGestures gestures = new();
    private readonly Action<Gesture> send;
    private bool activity;

    [StructLayout(LayoutKind.Sequential)]
    private struct Device
    {
        public ushort Page, Usage;
        public uint Flags;
        public nint Target;
    }

    // Windows x64 RAWINPUTHEADER is 24 bytes, followed by RAWKEYBOARD or RAWMOUSE.
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct Packet
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public nint Device;
        [FieldOffset(24)] public ushort Scan;
        [FieldOffset(26)] public ushort Flags;
        [FieldOffset(30)] public ushort Key;
        [FieldOffset(28)] public ushort Buttons;
        [FieldOffset(36)] public int X;
        [FieldOffset(40)] public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(nint raw, uint command, out Packet packet, ref uint bytes, uint headerSize);

    private static bool Register(nint target)
    {
        uint flags = target == 0 ? 1u : 0x100u; // REMOVE or INPUTSINK. Never suppress application input.
        return RegisterRawInputDevices([
            new Device { Page = 1, Usage = 6, Flags = flags, Target = target },
            new Device { Page = 1, Usage = 2, Flags = flags, Target = target }
        ], 2, (uint)Marshal.SizeOf<Device>());
    }

    internal RawInputWindow(Action<Gesture> send)
    {
        this.send = send;
        CreateHandle(new CreateParams { Parent = new nint(-3), Caption = "Hooto.Input" });
        if (Register(Handle)) return;
        var error = new Win32Exception();
        DestroyHandle();
        throw error;
    }

    internal void SelectHotkey(Hotkey key)
    {
        if (gestures.SelectHotkey(key) is { } gesture) Emit(gesture);
    }

    internal void SelectHotkey(Shortcut key)
    {
        if (gestures.SelectHotkey(key) is { } gesture) Emit(gesture);
    }

    private void Emit(Gesture action)
    {
        if (action == Gesture.Activity) activity = true;
        else send(action);
    }

    internal void FlushActivity(bool enabled)
    {
        if (!activity) return;
        activity = false;
        if (enabled) send(Gesture.Activity);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0xff)
        {
            uint bytes = 48;
            uint count = GetRawInputData(message.LParam, 0x10000003, out var packet, ref bytes, 24);
            Gesture? action = (packet.Type, count) switch
            {
                (1, 40) => gestures.Keyboard(packet.Device, packet.Scan, packet.Flags, packet.Key, Environment.TickCount64),
                (0, 48) => gestures.Mouse(packet.Device, packet.Buttons, packet.X, packet.Y),
                _ => null
            };
            if (action is { } gesture) Emit(gesture);
        }
        base.WndProc(ref message);
    }

    public void Dispose()
    {
        if (Handle == 0) return;
        Register(0);
        DestroyHandle();
        GC.SuppressFinalize(this);
    }
}

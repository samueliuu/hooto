using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Shortcut = Hooto.Settings.Shortcut;
using Hooto.Input;
using Hooto.Settings;

namespace Hooto.Windows;

internal sealed class WindowsKeys : IKeyboard
{
    private const uint Extra = 0x5359534F;
    private const uint KeyUp = 0x0002;
    private const uint ScanCode = 0x0008;
    private const uint ExtendedKey = 0x0001;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, ref InputEvent input, int size);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] InputEvent[] input, int size);

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct InputEvent
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort VirtualKey;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(24)] public nuint Extra;
    }

    internal readonly record struct Stroke(Keys Key, bool Released);
    internal readonly record struct NativeKey(ushort VirtualKey, ushort Scan, uint Flags);

    private Shortcut dictation = Shortcut.DictationDefault;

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

    internal static bool Modified => GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 ||
        GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;

    internal static HashSet<Keys> HeldModifiers()
    {
        HashSet<Keys> held = [];
        void Check(int virtualKey, Keys key)
        {
            if (GetAsyncKeyState(virtualKey) < 0) held.Add(key);
        }
        Check(0xA0, Keys.LShiftKey);
        Check(0xA1, Keys.RShiftKey);
        Check(0xA2, Keys.LControlKey);
        Check(0xA3, Keys.RControlKey);
        Check(0xA4, Keys.LMenu);
        Check(0xA5, Keys.RMenu);
        Check(0x5B, Keys.LWin);
        Check(0x5C, Keys.RWin);
        return held;
    }

    private static InputEvent KeyEvent(Keys key, bool released)
    {
        var input = new InputEvent { Type = 1, VirtualKey = (ushort)key, Extra = Extra };
        switch (key)
        {
            case Keys.RMenu:
                input.Scan = 0x38;
                input.Flags = ScanCode | ExtendedKey;
                break;
            case Keys.LMenu:
                input.Scan = 0x38;
                input.Flags = ScanCode;
                break;
            case Keys.RControlKey:
                input.Scan = 0x1d;
                input.Flags = ScanCode | ExtendedKey;
                break;
            case Keys.LControlKey:
                input.Scan = 0x1d;
                input.Flags = ScanCode;
                break;
            case Keys.RShiftKey:
                input.Scan = 0x36;
                input.Flags = ScanCode;
                break;
            case Keys.LShiftKey:
                input.Scan = 0x2a;
                input.Flags = ScanCode;
                break;
        }
        if (released) input.Flags |= KeyUp;
        return input;
    }

    internal static NativeKey Describe(Keys key, bool released)
    {
        var input = KeyEvent(key, released);
        return new(input.VirtualKey, input.Scan, input.Flags);
    }

    internal static Shortcut Resolve(Key key, Shortcut dictation) => key switch
    {
        Key.RightAlt => dictation,
        Key.Enter => new Shortcut(Keys.Enter),
        Key.Escape => new Shortcut(Keys.Escape),
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };

    internal static Stroke[] TapPlan(Shortcut shortcut)
    {
        var keys = new List<Keys>(4);
        if ((shortcut.Modifiers & Keys.Control) != Keys.None) keys.Add(Keys.LControlKey);
        if ((shortcut.Modifiers & Keys.Alt) != Keys.None) keys.Add(Keys.LMenu);
        if ((shortcut.Modifiers & Keys.Shift) != Keys.None) keys.Add(Keys.LShiftKey);
        keys.Add(shortcut.Key);
        var plan = new Stroke[keys.Count * 2];
        for (int index = 0; index < keys.Count; index++)
            plan[index] = new(keys[index], false);
        for (int index = 0; index < keys.Count; index++)
            plan[keys.Count + index] = new(keys[keys.Count - 1 - index], true);
        return plan;
    }

    internal static bool ForwardChord(Keys primary, ushort key, ushort scan, bool extended)
    {
        var second = new InputEvent
        {
            Type = 1, VirtualKey = key, Scan = scan, Flags = extended ? 1u : 0u, Extra = Extra
        };
        return SendInput(2, [KeyEvent(primary, false), second], 40) == 2;
    }

    public async Task WaitForReleaseAsync(CancellationToken token)
    {
        while (Modified) await Task.Delay(15, token);
    }

    public async Task TapAsync(Key key, CancellationToken token)
    {
        if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("Requires Windows x64.");
        var shortcut = Resolve(key, Dictation);
        var plan = TapPlan(shortcut);
        int split = plan.Length / 2;
        var down = new InputEvent[split];
        var up = new InputEvent[split];
        for (int index = 0; index < split; index++)
        {
            down[index] = KeyEvent(plan[index].Key, plan[index].Released);
            up[index] = KeyEvent(plan[split + index].Key, plan[split + index].Released);
        }
        token.ThrowIfCancellationRequested();
        if (Modified) throw new InputFailure(InputProblem.ModifierHeld);
        uint sent = SendInput((uint)down.Length, down, 40);
        if (sent != (uint)down.Length)
        {
            ReleasePartial(down, sent);
            throw new Win32Exception();
        }
        try
        {
            // Once pressed, always complete the tap, even when a close arrives.
            if (key == Key.RightAlt) await Task.Delay(40);
        }
        finally
        {
            if (SendInput((uint)up.Length, up, 40) != (uint)up.Length) throw new Win32Exception();
        }
    }

    private static void ReleasePartial(InputEvent[] down, uint sent)
    {
        if (sent == 0) return;
        int count = (int)sent;
        var release = new InputEvent[count];
        for (int index = 0; index < count; index++)
        {
            release[index] = down[count - 1 - index];
            release[index].Flags |= KeyUp;
        }
        SendInput((uint)count, release, 40);
    }
}

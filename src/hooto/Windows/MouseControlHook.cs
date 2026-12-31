using System.ComponentModel;
using System.Runtime.InteropServices;
using Hooto.Core;
using Hooto.Settings;

namespace Hooto.Windows;

internal readonly record struct MouseControlInput(MouseKey Button, bool Released, bool Injected, long Time);

internal readonly record struct MouseHookResult(bool Consume, Gesture? Emit = null, bool StopAfter = false);

internal interface IMouseHookBackend
{
    bool IsActive { get; }

    void Start(Func<MouseControlInput, MouseHookResult> handler);
    void Stop();
}

internal static class MouseHookInput
{
    private const uint MiddleDown = 0x0207;
    private const uint MiddleUp = 0x0208;
    private const uint XDown = 0x020B;
    private const uint XUp = 0x020C;
    private const uint Injected = 0x0003;

    internal static bool IsButtonMessage(uint message) =>
        message is MiddleDown or MiddleUp or XDown or XUp;

    internal static bool TryDecode(uint message, uint mouseData, uint flags, long time,
        out MouseControlInput input)
    {
        MouseKey button;
        bool released;
        switch (message)
        {
            case MiddleDown:
                button = MouseKey.Middle;
                released = false;
                break;
            case MiddleUp:
                button = MouseKey.Middle;
                released = true;
                break;
            case XDown:
                button = XButton(mouseData);
                released = false;
                break;
            case XUp:
                button = XButton(mouseData);
                released = true;
                break;
            default:
                input = default;
                return false;
        }

        if (button == MouseKey.None)
        {
            input = default;
            return false;
        }

        input = new(button, released, (flags & Injected) != 0, time);
        return true;
    }

    private static MouseKey XButton(uint mouseData) => (ushort)(mouseData >> 16) switch
    {
        1 => MouseKey.X1,
        2 => MouseKey.X2,
        _ => MouseKey.None
    };
}

internal sealed class MouseControlState
{
    private uint captured;
    private MouseKey active;
    private long pressedAt;

    internal MouseKey Selected { get; private set; }
    internal bool HasCaptured => captured != 0;

    internal Gesture? Select(MouseKey key)
    {
        if (key == Selected) return null;
        Selected = key;
        if (active == MouseKey.None) return null;
        active = MouseKey.None;
        return Gesture.HoldAbort;
    }

    internal MouseHookResult Handle(MouseControlInput input)
    {
        if (input.Injected || input.Button == MouseKey.None) return default;
        uint bit = Bit(input.Button);
        bool wasCaptured = (captured & bit) != 0;
        if (!input.Released)
        {
            if (input.Button != Selected && !wasCaptured) return default;
            if (wasCaptured) return new(true);
            captured |= bit;
            active = input.Button;
            pressedAt = input.Time;
            return new(true, Gesture.HoldStart);
        }

        if (!wasCaptured) return default;
        captured &= ~bit;
        bool stop = Selected == MouseKey.None && captured == 0;
        if (active != input.Button) return new(true, StopAfter: stop);
        active = MouseKey.None;
        Gesture gesture = input.Time - pressedAt is >= 0 and < InputGestures.HoldMilliseconds
            ? Gesture.Hotkey
            : Gesture.HoldRelease;
        return new(true, gesture, stop);
    }

    private static uint Bit(MouseKey key) => key switch
    {
        MouseKey.Middle => 1u,
        MouseKey.X1 => 2u,
        MouseKey.X2 => 4u,
        _ => 0u
    };
}

internal sealed class MouseControlHook : IDisposable
{
    private readonly Action<Gesture> send;
    private readonly IMouseHookBackend backend;
    private readonly MouseControlState state = new();
    private bool disposed;

    internal MouseControlHook(Action<Gesture> send) : this(send, new WindowsMouseHookBackend()) { }

    internal MouseControlHook(Action<Gesture> send, IMouseHookBackend backend)
    {
        this.send = send;
        this.backend = backend;
    }

    // Bindings and low-level callbacks run on the same tray UI thread.
    internal void Select(MouseKey key)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!Enum.IsDefined(key)) throw new ArgumentOutOfRangeException(nameof(key));
        if (state.Selected == key) return;
        if (key == MouseKey.None && !state.HasCaptured) backend.Stop();
        if (key != MouseKey.None && !backend.IsActive) backend.Start(Handle);
        if (state.Select(key) is { } gesture) send(gesture);
    }

    private MouseHookResult Handle(MouseControlInput input)
    {
        if (disposed) return default;
        MouseHookResult result = state.Handle(input);
        if (result.Emit is { } gesture) send(gesture);
        if (result.StopAfter) Release();
        return result;
    }

    private void Release()
    {
        try { backend.Stop(); }
        catch (Win32Exception) { /* No binding remains. Pass through until teardown. */ }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (backend.IsActive) Release();
    }
}

internal sealed class WindowsMouseHookBackend : IMouseHookBackend
{
    private const int MouseLowLevel = 14;
    private delegate nint HookProc(int code, nuint message, nint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookData
    {
        public Point Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookExW(int hook, HookProc callback, nint module, uint thread);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nuint message, nint data);
    [DllImport("kernel32.dll")]
    private static extern nint GetModuleHandleW(nint module);

    private readonly HookProc hookCallback;
    private nint hook;
    private Func<MouseControlInput, MouseHookResult>? handler;

    internal WindowsMouseHookBackend() => hookCallback = Filter;
    public bool IsActive => hook != 0;

    public void Start(Func<MouseControlInput, MouseHookResult> value)
    {
        hook = SetWindowsHookExW(MouseLowLevel, hookCallback, GetModuleHandleW(0), 0);
        if (hook == 0) throw new Win32Exception();
        handler = value;
    }

    public void Stop()
    {
        if (!IsActive) return;
        if (!UnhookWindowsHookEx(hook)) throw new Win32Exception();
        hook = 0;
        handler = null;
    }

    private nint Filter(int code, nuint message, nint data)
    {
        if (code >= 0 && handler is { } current && MouseHookInput.IsButtonMessage((uint)message))
        {
            var info = Marshal.PtrToStructure<MouseHookData>(data);
            if (MouseHookInput.TryDecode((uint)message, info.MouseData, info.Flags,
                    Environment.TickCount64, out var input) && current(input).Consume)
                return 1;
        }
        return CallNextHookEx(hook, code, message, data);
    }
}

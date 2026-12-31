using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Hooto.Windows;

internal static class WindowSurvey
{
    private delegate bool EnumProc(nint hwnd, nint data);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EnumWindows(EnumProc callback, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowLongW(nint hwnd, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

    internal static bool Exists(WindowId id) =>
        GetWindowThreadProcessId(id.Handle, out uint owner) == id.Thread && owner == id.Process;

    internal static bool Visible(WindowId id) => IsWindowVisible(id.Handle);

    internal static void ForEach(Action<WindowId> visit)
    {
        if (!EnumWindows((hwnd, _) =>
        {
            uint thread = GetWindowThreadProcessId(hwnd, out uint owner);
            if (thread != 0 && owner != Environment.ProcessId)
                visit(new WindowId(hwnd, owner, thread));
            return true;
        }, 0)) throw new Win32Exception();
    }

    internal static HashSet<WindowId> VisibleWindows(bool candidatesOnly)
    {
        var visible = new HashSet<WindowId>();
        nint foreground = GetForegroundWindow();
        ForEach(id =>
        {
            if (!Visible(id)) return;
            if (candidatesOnly)
            {
                nint hwnd = id.Handle;
                if (hwnd == foreground || IsIconic(hwnd)) return;
                if (!IsFloating(GetWindowLongW(hwnd, -16), GetWindowLongW(hwnd, -20))) return;
                const int cloaked = 14;
                if (DwmGetWindowAttribute(hwnd, cloaked, out int value, sizeof(int)) == 0 && value != 0) return;
            }
            visible.Add(id);
        });
        return visible;
    }

    internal static bool IsFloating(uint style, uint extended)
    {
        const uint caption = 0x00C00000, popup = 0x80000000;
        const uint topmost = 8, toolWindow = 0x80, noActivate = 0x08000000;
        return (style & caption) != caption &&
            ((style & popup) != 0 || (extended & (topmost | toolWindow | noActivate)) != 0);
    }
}

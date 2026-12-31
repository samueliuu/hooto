using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Hooto.Input;

namespace Hooto.Windows;

internal sealed class RecordingWindow : IRecordingWindow
{
    private readonly SynchronizationContext ui;
    private readonly nint window;
    private readonly uint pid;
    private readonly BubbleRegion bubble;
    private readonly WinEvent callback;
    private readonly nint hook;

    private delegate void WinEvent(nint hook, uint type, nint hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string className, string title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEvent callback,
        uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

    private static (nint Window, uint Pid) FindRecordingWindow()
    {
        var window = FindWindow("Tauri Window", "网易叭哥说录音");
        if (window == 0 || GetWindowThreadProcessId(window, out uint pid) == 0)
            throw new InputFailure(InputProblem.RecordingWindowMissing);
        using var process = Process.GetProcessById((int)pid);
        if (!process.ProcessName.Equals("bageshuo", StringComparison.OrdinalIgnoreCase))
            throw new InputFailure(InputProblem.RecordingWindowOwnerMismatch);
        return (window, pid);
    }

    internal static void RestoreAfterInterruption()
    {
        try
        {
            var (hwnd, owner) = FindRecordingWindow();
            new BubbleRegion(hwnd, owner).SetHidden(false);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or Win32Exception)
        {
            // The input method need not be running when hooto starts.
        }
    }

    private RecordingWindow(SynchronizationContext ui, Action changed)
    {
        this.ui = ui;
        (window, pid) = FindRecordingWindow();
        bubble = new BubbleRegion(window, pid);
        callback = (_, _, hwnd, obj, child, _, _) =>
        {
            if (hwnd == window && obj == 0 && child == 0) changed();
        };
        hook = SetWinEventHook(0x8001, 0x8003, 0, callback, pid, 0, 0); // Destroy, show, hide.
        if (hook == 0) throw new Win32Exception();
    }

    public void SetBubbleHidden(bool hidden) => bubble.SetHidden(hidden);

    public bool Visible
    {
        get
        {
            var visible = IsWindowVisible(window);
            if (GetWindowThreadProcessId(window, out uint owner) == 0 || owner != pid)
                throw new InputFailure(InputProblem.RecordingWindowLost);
            return visible;
        }
    }

    public static Task<IRecordingWindow> OpenAsync(SynchronizationContext ui, Action changed)
    {
        var done = new TaskCompletionSource<IRecordingWindow>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(_ =>
        {
            try { done.SetResult(new RecordingWindow(ui, changed)); }
            catch (Exception e) { done.SetException(e); }
        }, null);
        return done.Task;
    }

    public ValueTask DisposeAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(_ =>
        {
            UnhookWinEvent(hook);
            bubble.Dispose();
            GC.KeepAlive(callback);
            done.SetResult();
        }, null);
        return new ValueTask(done.Task);
    }
}

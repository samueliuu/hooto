using System.ComponentModel;
using System.Runtime.InteropServices;
using Hooto.Input;

namespace Hooto.Windows;

internal sealed class RecordingWindows(SynchronizationContext ui)
{
    private WindowId? previous;

    internal Task<IRecordingWindow> OpenAsync(Action changed)
    {
        var done = new TaskCompletionSource<IRecordingWindow>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(_ =>
        {
            try
            {
                if (previous is { } id && !WindowSurvey.Exists(id)) previous = null;
                done.SetResult(new RecordingWindow(ui, previous, id => previous = id, changed));
            }
            catch (Exception e) { done.SetException(e); }
        }, null);
        return done.Task;
    }

    internal static void RestoreAfterInterruption()
    {
        try { WindowSurvey.ForEach(BubbleRegion.RestoreIfMarked); }
        catch (Win32Exception) { return; }
    }
}

internal sealed class RecordingWindow : IRecordingWindow
{
    private readonly SynchronizationContext ui;
    private readonly WindowId? previous;
    private readonly Action<WindowId> remember;
    private readonly WinEvent callback;
    private readonly nint hook;
    private BubbleDiscovery? search;
    private BubbleRegion? bubble;
    private bool hide;
    private nint tracked;

    private delegate void WinEvent(nint hook, uint type, nint hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEvent callback,
        uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

    internal RecordingWindow(SynchronizationContext ui, WindowId? previous, Action<WindowId> remember, Action changed)
    {
        this.ui = ui;
        this.previous = previous;
        this.remember = remember;
        callback = (_, _, hwnd, obj, child, _, _) =>
        {
            if (hwnd == 0 || obj != 0 || child != 0) return;
            var target = Volatile.Read(ref tracked);
            if (target == 0 || hwnd == target) changed();
        };
        const uint skipOwnProcess = 2;
        hook = SetWinEventHook(0x8001, 0x8003, 0, callback, 0, 0, skipOwnProcess);
        if (hook == 0) throw new Win32Exception();
    }

    public void Arm()
    {
        var before = WindowSurvey.VisibleWindows(candidatesOnly: false);
        if (previous is { } known && before.Contains(known))
            throw new InputFailure(InputProblem.RecordingWindowBusy);
        search = new BubbleDiscovery(before, previous);
        if (hide && previous is { } cached && WindowSurvey.Exists(cached))
        {
            bubble = new BubbleRegion(cached);
            bubble.SetHidden(true);
        }
    }

    public bool Visible
    {
        get
        {
            if (search == null)
                return previous is { } cached && WindowSurvey.Exists(cached) && WindowSurvey.Visible(cached);

            if (search.Target is { } target) return IsVisible(target);

            var found = search.Observe(WindowSurvey.VisibleWindows(candidatesOnly: true), Environment.TickCount64);
            if (found is not { } id) return false;
            if (!IsVisible(id)) throw new InputFailure(InputProblem.RecordingWindowLost);
            Volatile.Write(ref tracked, id.Handle);
            remember(id);
            if (id != previous || bubble == null)
            {
                bubble?.Dispose();
                bubble = new BubbleRegion(id);
            }
            bubble.SetHidden(hide);
            return true;
        }
    }

    private static bool IsVisible(WindowId id)
    {
        bool visible = WindowSurvey.Visible(id);
        if (!WindowSurvey.Exists(id)) throw new InputFailure(InputProblem.RecordingWindowLost);
        return visible;
    }

    public void SetBubbleHidden(bool hidden)
    {
        hide = hidden;
        bubble?.SetHidden(hidden);
    }

    public ValueTask DisposeAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(_ =>
        {
            UnhookWinEvent(hook);
            bubble?.Dispose();
            GC.KeepAlive(callback);
            done.SetResult();
        }, null);
        return new ValueTask(done.Task);
    }
}

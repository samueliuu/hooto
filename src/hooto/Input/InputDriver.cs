using Hooto.Core;
using Hooto.Runtime;

namespace Hooto.Input;

internal enum CaptureState { Idle, Recording, Processing }
internal enum InputProblem { RecordingWindowBusy, RecordingWindowLost, ModifierHeld }
internal sealed class InputFailure(InputProblem reason) : InvalidOperationException(reason.ToString()), IFaultCode
{
    string IFaultCode.Code => reason.ToString();
}

internal enum Key : ushort { Enter = 0x0D, Escape = 0x1B, RightAlt = 0xA5 }

internal interface IKeyboard
{
    Task WaitForReleaseAsync(CancellationToken token);
    Task TapAsync(Key key, CancellationToken token);
}

internal interface IRecordingWindow : IAsyncDisposable
{
    bool Visible { get; }
    void Arm();
    void SetBubbleHidden(bool hidden);
}

internal interface IHexClient
{
    Task<CaptureState> ReadAsync(CancellationToken token);
    Task StopAsync(bool cancel, CancellationToken token);
}

internal sealed class InputDriver(
    Action<Signal> report, IKeyboard keyboard,
    Func<Action, Task<IRecordingWindow>> observe, Func<IHexClient> connect) : IInputDriver
{
    private Recording? current;

    public void SetManual(bool manual) => current?.SetManual(manual);

    public Task ExecuteAsync(Operation op, CancellationToken cancellation)
    {
        if (op.Command == Command.Begin && current is null)
            current = new Recording(op.Turn, op.Mode, report, keyboard, observe, connect);
        if (current is null || !current.Matches(op.Turn, op.Mode))
            throw new InvalidOperationException("Operation is not for the current recording.");
        return current.ExecuteAsync(op.Command, cancellation);
    }

    public async ValueTask ReleaseAsync(long turn, bool faulted)
    {
        if (current is not { } run || run.Id != turn) return;
        current = null;
        await run.CloseAsync();
    }

    private sealed class Recording(long id, Mode mode, Action<Signal> report, IKeyboard keys,
        Func<Action, Task<IRecordingWindow>> observe, Func<IHexClient> connect)
    {
        private const int DiscoverySampleMs = 40, WindowRecheckMs = 250, HexPollMs = 100;
        private readonly SemaphoreSlim gate = new(1, 1);
        private readonly SemaphoreSlim change = new(0, 1);
        private IRecordingWindow? window;
        private IHexClient? hex;
        private Task watcher = Task.CompletedTask;
        private bool beginSent, started, stopped, ended, enterSent;
        public long Id => id;
        public bool Matches(long turn, Mode selected) => id == turn && mode == selected;
        public void SetManual(bool manual) => window?.SetBubbleHidden(!manual);

        private Task<CaptureState> ReadAsync(CancellationToken token) =>
            hex?.ReadAsync(token) ?? Task.FromResult(window!.Visible ? CaptureState.Recording : CaptureState.Idle);

        private void Wake()
        {
            if (change.CurrentCount == 0) change.Release();
        }

        private async Task WaitForIdleAsync(CancellationToken token)
        {
            InputBusyReason? previous = null;
            while (true)
            {
                await keys.WaitForReleaseAsync(token);
                var state = await ReadAsync(token);
                token.ThrowIfCancellationRequested();
                InputBusyReason? busy = state switch
                {
                    CaptureState.Idle => null,
                    CaptureState.Processing => InputBusyReason.HexProcessing,
                    _ => hex == null ? InputBusyReason.WindowVisible : InputBusyReason.HexRecording
                };
                if (busy != previous) report(new InputAvailability(id, busy));
                if (busy is null) return;
                previous = busy;
                await change.WaitAsync(hex == null ? WindowRecheckMs : HexPollMs, token);
            }
        }

        public async Task ExecuteAsync(Command command, CancellationToken token)
        {
            await gate.WaitAsync(token);
            try
            {
                switch (command)
                {
                    case Command.Begin:
                        if (window != null || hex != null) throw new InvalidOperationException();
                        if (mode == Mode.Hex) hex = connect();
                        else window = await observe(Wake);
                        await WaitForIdleAsync(token);
                        window?.SetBubbleHidden(true);
                        window?.Arm();
                        await keys.TapAsync(Key.RightAlt, token);
                        beginSent = true;
                        watcher = WatchAsync(token);
                        break;
                    case Command.Finish:
                    case Command.Cancel:
                        await StopAsync(command == Command.Cancel, token);
                        break;
                    case Command.Enter:
                        if (mode != Mode.Universal || !ended || !stopped || enterSent)
                            throw new InvalidOperationException("Unexpected Enter.");
                        await keys.WaitForReleaseAsync(token);
                        if (await ReadAsync(token) != CaptureState.Idle)
                            throw new InvalidOperationException("Input method not idle.");
                        enterSent = true;
                        await keys.TapAsync(Key.Enter, token);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(command));
                }
            }
            finally { gate.Release(); }
        }

        private async Task StopAsync(bool cancel, CancellationToken token)
        {
            if (!beginSent || stopped || ended) return;
            if (hex == null) await keys.WaitForReleaseAsync(token);
            var state = await ReadAsync(token);
            if (state != CaptureState.Recording)
            {
                if (state == CaptureState.Idle) End();
                return;
            }
            if (hex != null) await hex.StopAsync(cancel, token);
            else await keys.TapAsync(cancel ? Key.Escape : Key.RightAlt, token);
            stopped = true;
        }

        private void End()
        {
            if (ended) return;
            ended = true;
            report(new Ended(id, Early: !stopped));
        }

        private int ObservationIntervalMs =>
            hex != null ? HexPollMs : started ? WindowRecheckMs : DiscoverySampleMs;

        private async Task WatchAsync(CancellationToken token)
        {
            try
            {
                while (true)
                {
                    await gate.WaitAsync(token);
                    try
                    {
                        if (ended) return;
                        token.ThrowIfCancellationRequested();
                        var state = await ReadAsync(token);
                        token.ThrowIfCancellationRequested();
                        if (!started && state == CaptureState.Recording)
                        {
                            started = true;
                            report(new Ready(id));
                        }
                        else if (started && state == CaptureState.Idle)
                        {
                            End();
                            return;
                        }
                    }
                    finally { gate.Release(); }
                    await change.WaitAsync(ObservationIntervalMs, token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                report(new Faulted(id) { FailureCode = $"Observer {FaultLog.Code(error)}" });
            }
        }

        // The controller cancels this turn before releasing it. Join any in-flight key or request first.
        public async ValueTask CloseAsync()
        {
            await watcher;
            await gate.WaitAsync();
            try
            {
                if (beginSent && !stopped && !ended && (started || hex != null))
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try { await StopAsync(true, timeout.Token); }
                    catch (Exception error)
                    {
                        report(new Faulted(id) { FailureCode = $"Cancel {FaultLog.Code(error)}" });
                    }
                }
                if (window != null) await window.DisposeAsync();
            }
            finally
            {
                gate.Release();
                gate.Dispose();
                change.Dispose();
            }
        }
    }
}

using System.Threading.Channels;
using Hooto.Audio;
using Hooto.Core;

namespace Hooto.Runtime;

public interface IInputDriver
{
    // The return value acknowledges the command. Ready and Ended are separate observations.
    Task ExecuteAsync(Operation operation, CancellationToken cancellation);
    ValueTask ReleaseAsync(long turn, bool faulted);
    void SetManual(bool manual) { }
}

public sealed class Controller : IAsyncDisposable
{
    private readonly record struct Message(Signal Signal, TimeSpan Time, TaskCompletionSource<Snapshot>? Reply);
    private sealed record AudioChange(Operation Start, bool? Speaking) : Signal;

    private readonly Channel<Message> inbox = Channel.CreateUnbounded<Message>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly Session session;
    private readonly IInputDriver driver;
    private readonly TimeProvider clock;
    private readonly long origin;
    private readonly ITimer timer;
    private readonly Action<Snapshot, Cue?> publish;
    private readonly Task loop;
    private readonly VoiceMonitor? microphone;
    internal double VoiceLevel => microphone?.Level ?? 0;
    internal FaultLog? Diagnostics { get; init; }
    private CancellationTokenSource? audioStop;
    private Task audioLoop = Task.CompletedTask;
    private Operation? audioStart;
    private bool? speaking;
    private CancellationTokenSource? active;
    private TimeSpan Now => clock.GetElapsedTime(origin);
    private TimeSpan lastVoice;

    public Controller(Mode mode, Preferences preferences, TimeSpan doubleClick,
        IInputDriver driver, Action<Snapshot, Cue?> publish, TimeProvider? clock = null,
        VoiceMonitor? microphone = null)
    {
        this.microphone = microphone;
        session = new Session(mode, preferences, doubleClick, microphone != null);
        this.driver = driver;
        this.publish = publish;
        this.clock = clock ?? TimeProvider.System;
        origin = this.clock.GetTimestamp();
        timer = this.clock.CreateTimer(_ => Post(new Tick()), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        loop = Task.Run(RunAsync);
    }

    public bool Post(Signal signal) => inbox.Writer.TryWrite(new(signal, Now, null));

    public Task<Snapshot> DispatchAsync(Signal signal)
    {
        var reply = new TaskCompletionSource<Snapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!inbox.Writer.TryWrite(new(signal, Now, reply)))
            reply.SetException(new ObjectDisposedException(nameof(Controller)));
        return reply.Task;
    }

    private async Task RunAsync()
    {
        TimeSpan time = default;
        try
        {
            await foreach (var message in inbox.Reader.ReadAllAsync())
            {
                try
                {
                    var before = session.State;
                    if (message.Time > time) time = message.Time;
                    var signal = message.Signal;
                    if (signal is AudioChange audio)
                    {
                        if (audio.Start != audioStart) continue;
                        bool first = speaking is null;
                        speaking = audio.Speaking;
                        if (audio.Speaking == true) lastVoice = message.Time;
                        signal = speaking is null ? new Faulted(before.Turn) { FailureCode = audio.FailureCode }
                            : first ? new Completed(audio.Start.Turn, audio.Start.Id)
                            : new Voice(before.Turn, speaking.Value);
                    }
                    if (signal is Ready ready && speaking.HasValue)
                        signal = ready with { Speaking = speaking.Value };
                    var decision = session.Step(signal, time);
                    Diagnostics?.Observe(time, before, signal, decision);
                    var state = decision.State;
                    // Keep the current presentation through recognition until this turn is released.
                    if (state.Phase == Phase.Listening && state.Manual != before.Manual)
                        driver.SetManual(state.Manual);
                    if (session.SuppressPendingEnter) active?.Cancel();
                    if (before.Turn != state.Turn || state.Phase is Phase.Fault or Phase.Off)
                        await ReleaseAsync(before.Turn, state.Phase == Phase.Fault);
                    if (state.Phase is Phase.Off or Phase.Fault || state.StandbyPending)
                        await StopAudioAsync();
                    if (decision.Action is { Command: Command.PrepareAudio } prepare)
                        StartAudio(prepare);
                    else if (decision.Action is { } op)
                    {
                        active ??= new CancellationTokenSource();
                        _ = ExecuteAsync(op, active.Token);
                    }
                    if (before != state || decision.Sound != null) publish(state, decision.Sound);
                    Schedule();
                    message.Reply?.SetResult(state);
                    if (state.Exiting) break;
                }
                catch (Exception error)
                {
                    Diagnostics?.Report($"Controller {FaultLog.Code(error)}");
                    message.Reply?.SetException(error);
                    throw;
                }
            }
        }
        finally
        {
            inbox.Writer.TryComplete();
            timer.Dispose();
            while (inbox.Reader.TryRead(out var pending))
                pending.Reply?.TrySetException(new ObjectDisposedException(nameof(Controller)));
            try { await ReleaseAsync(session.State.Turn, true); }
            finally { await StopAudioAsync(); }
        }
    }

    private void StartAudio(Operation start)
    {
        audioStart = start;
        audioStop = new CancellationTokenSource();
        var token = audioStop.Token;
        audioLoop = Task.Run(async () =>
        {
            try
            {
                await microphone!.RunAsync((value, timestamp) =>
                    inbox.Writer.TryWrite(new(new AudioChange(start, value),
                        clock.GetElapsedTime(origin, timestamp), null)), clock, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                Post(new AudioChange(start, null) { FailureCode = $"Audio {FaultLog.Code(error)}" });
            }
        });
    }

    private async Task StopAudioAsync()
    {
        if (audioStop is null) return;
        audioStart = null;
        speaking = null;
        audioStop.Cancel();
        await audioLoop;
        audioStop.Dispose();
        audioStop = null;
    }

    internal bool QuietFor(TimeSpan span) => speaking != true && Now - lastVoice >= span;

    private void Schedule()
    {
        if (session.Deadline is not { } deadline)
        {
            timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }

        var delay = deadline - Now;
        if (delay <= TimeSpan.Zero)
        {
            timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            Post(new Tick());
        }
        else
        {
            timer.Change(TimeSpan.FromMilliseconds(Math.Ceiling(delay.TotalMilliseconds)), Timeout.InfiniteTimeSpan);
        }
    }

    private async Task ExecuteAsync(Operation op, CancellationToken token)
    {
        try
        {
            await driver.ExecuteAsync(op, token).ConfigureAwait(false);
            Post(new Completed(op.Turn, op.Id));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (op.Command == Command.Enter) Post(new Completed(op.Turn, op.Id));
        }
        catch (Exception error)
        {
            Post(new Completed(op.Turn, op.Id, false) { FailureCode = $"{op.Command} {FaultLog.Code(error)}" });
        }
    }

    private async ValueTask ReleaseAsync(long turn, bool faulted)
    {
        if (active is null) return;
        using var old = active;
        active = null;
        old.Cancel();
        await driver.ReleaseAsync(turn, faulted);
    }

    public async ValueTask DisposeAsync()
    {
        inbox.Writer.TryComplete();
        await loop.ConfigureAwait(false);
    }
}

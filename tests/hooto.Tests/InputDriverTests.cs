using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using Hooto.Audio;
using Hooto.Core;
using Hooto.Input;
using Hooto.Runtime;
using Hooto.Windows;

namespace Hooto.Tests;

public sealed class InputDriverTests
{
    private sealed class Device : IKeyboard, IRecordingWindow, IHexClient
    {
        internal readonly ConcurrentQueue<string> Log = new();
        internal volatile CaptureState State;
        internal Action? Changed;
        internal bool VanishBeforeStop;
        internal bool Unavailable;
        internal bool IgnoreAlt;
        internal bool HoldEnter;
        internal readonly TaskCompletionSource EnterWaiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Disposed;
        internal bool BubbleHidden;
        internal readonly ConcurrentQueue<bool> BubbleAtKey = new();
        public void SetBubbleHidden(bool hidden) => BubbleHidden = hidden;
        public int Armed;
        public void Arm()
        {
            Assert.Equal(CaptureState.Idle, State);
            Armed++;
        }
        public bool Visible => Unavailable ? throw new IOException() : State == CaptureState.Recording;
        public ValueTask DisposeAsync()
        {
            Changed = null;
            BubbleHidden = false;
            Disposed++;
            return ValueTask.CompletedTask;
        }
        public Task WaitForReleaseAsync(CancellationToken token)
        {
            if (HoldEnter && State == CaptureState.Idle && Log.Count == 2)
            {
                EnterWaiting.TrySetResult();
                return Task.Delay(Timeout.Infinite, token);
            }
            if (VanishBeforeStop && State == CaptureState.Recording)
            {
                VanishBeforeStop = false;
                State = CaptureState.Idle;
            }
            return Task.CompletedTask;
        }
        public Task TapAsync(Key key, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Log.Enqueue(key.ToString());
            BubbleAtKey.Enqueue(BubbleHidden);
            if (key == Key.RightAlt && !IgnoreAlt)
                State = State == CaptureState.Idle ? CaptureState.Recording : CaptureState.Idle;
            else if (key == Key.Escape) State = CaptureState.Idle;
            Changed?.Invoke();
            return Task.CompletedTask;
        }
        public Task<CaptureState> ReadAsync(CancellationToken token) => Task.FromResult(State);
        public Task StopAsync(bool cancel, CancellationToken token)
        {
            Log.Enqueue(cancel ? "cancel" : "stop");
            State = CaptureState.Idle;
            return Task.CompletedTask;
        }
    }

    private sealed class Rig : IAsyncDisposable
    {
        public readonly Device Device = new();
        public readonly FakeTimeProvider Clock = new();
        public readonly Controller Controller;
        private readonly Channel<Snapshot> states = Channel.CreateUnbounded<Snapshot>();

        public Rig(Mode mode, bool yolo = true, VoiceMonitor? microphone = null, FaultLog? diagnostics = null)
        {
            var driver = new InputDriver(e => Controller!.Post(e), Device, changed =>
            {
                Device.Changed = changed;
                return Task.FromResult<IRecordingWindow>(Device);
            }, () => Device.Unavailable ? throw new IOException() : Device);
            Controller = new(mode, new(Yolo: yolo), TimeSpan.FromMilliseconds(500),
                driver, (s, _) => states.Writer.TryWrite(s), microphone == null ? Clock : TimeProvider.System, microphone)
                { Diagnostics = diagnostics };
        }

        public async Task<Snapshot> Until(Phase phase)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (true)
            {
                var state = await states.Reader.ReadAsync(limit.Token);
                if (state.Phase == phase) return state;
                Assert.NotEqual(Phase.Fault, state.Phase);
            }
        }

        public async Task<long> Start()
        {
            await Controller.DispatchAsync(new User(Gesture.TrayToggle));
            return (await Until(Phase.Listening)).Turn;
        }

        public async Task Speak(long turn)
        {
            await Controller.DispatchAsync(new Voice(turn, true));
            await Controller.DispatchAsync(new Voice(turn, false));
            Clock.Advance(TimeSpan.FromSeconds(5));
        }

        public ValueTask DisposeAsync() => Controller.DisposeAsync();
    }

    [Theory]
    [InlineData(Mode.Universal, "RightAlt RightAlt Enter RightAlt Escape")]
    [InlineData(Mode.Hex, "RightAlt stop RightAlt cancel")]
    public async Task RealModelAndControllerRearmAndClose(Mode mode, string sequence)
    {
        using var capture = new AudioTests.Capture();
        await using var r = new Rig(mode, microphone: new VoiceMonitor(() => capture));
        var quiet = new byte[3200];
        await r.Controller.DispatchAsync(new User(Gesture.TrayToggle));
        await capture.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        capture.Feed(quiet);
        var first = await r.Until(Phase.Listening);

        var speech = AudioTests.Speech();
        for (int i = 0; i < speech.Length; i += quiet.Length)
        {
            capture.Feed(speech.AsSpan(i, Math.Min(quiet.Length, speech.Length - i)).ToArray());
            await Task.Delay(100);
        }
        for (int i = 0; i < 50; i++)
        {
            capture.Feed(quiet);
            await Task.Delay(100);
        }
        Assert.True((await r.Until(Phase.Listening)).Turn > first.Turn);
        await r.Controller.DispatchAsync(new User(Gesture.Exit));
        Assert.True((await r.Until(Phase.Off)).Exiting);
        Assert.True(capture.Disposed);
        Assert.Equal(sequence, string.Join(' ', r.Device.Log));
    }

    [Theory]
    [InlineData(Mode.Universal, true, "RightAlt RightAlt Enter RightAlt")]
    [InlineData(Mode.Universal, false, "RightAlt RightAlt RightAlt")]
    [InlineData(Mode.Hex, true, "RightAlt stop RightAlt")]
    [InlineData(Mode.Hex, false, "RightAlt stop RightAlt")]
    public async Task EndToEndCommandOwnership(Mode mode, bool yolo, string expected)
    {
        await using var r = new Rig(mode, yolo);
        long turn = await r.Start();
        await r.Speak(turn);
        Assert.True((await r.Until(Phase.Listening)).Turn > turn);
        Assert.Equal(expected, string.Join(' ', r.Device.Log));
        Assert.Equal(mode == Mode.Universal ? 2 : 0, r.Device.Armed);
        await r.Controller.DispatchAsync(new User(Gesture.Exit));
        Assert.True((await r.Until(Phase.Off)).Exiting);
        Assert.Equal(mode == Mode.Universal ? "Escape" : "cancel", r.Device.Log.Last());
        Assert.Equal(mode == Mode.Universal ? 2 : 0, r.Device.Disposed);
    }

    [Fact]
    public async Task RapidCtrlTapsFromStandbyWhenAltIsIgnoredStayOff()
    {
        await using var r = new Rig(Mode.Universal);
        r.Device.IgnoreAlt = true;
        var input = new InputGestures();
        for (int i = 0; i < 21; i++)
        {
            if (i > 0) r.Clock.Advance(TimeSpan.FromMilliseconds(180));
            var down = input.Keyboard(1, 0x1d, 2, 0x11, 180 * i);
            Assert.Equal(Gesture.HoldStart, down);
            await r.Controller.DispatchAsync(new User(down!.Value));
            var tap = input.Keyboard(1, 0x1d, 3, 0x11, 180 * i + 40);
            Assert.Equal(Gesture.Hotkey, tap);
            await r.Controller.DispatchAsync(new User(tap!.Value));
        }
        r.Clock.Advance(TimeSpan.FromSeconds(3));
        var state = await r.Controller.DispatchAsync(new Tick());
        Assert.Equal(Phase.Off, state.Phase);
        Assert.Equal(["RightAlt"], r.Device.Log);
        Assert.Equal(1, r.Device.Disposed);
        Assert.False(r.Device.BubbleHidden);
        r.Device.IgnoreAlt = false;
        await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        await r.Until(Phase.Listening);
        Assert.Equal(["RightAlt", "RightAlt"], r.Device.Log);
    }

    [Fact]
    public async Task DoubleTapReopensWithoutSendingThePreviousTurn()
    {
        await using var r = new Rig(Mode.Universal);
        r.Device.HoldEnter = true;
        var turn = await r.Start();
        await r.Speak(turn);
        await r.Device.EnterWaiting.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        r.Device.HoldEnter = false;
        r.Clock.Advance(TimeSpan.FromMilliseconds(120));
        await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        Assert.True((await r.Until(Phase.Listening)).Turn > turn);
        Assert.Equal(["RightAlt", "RightAlt", "RightAlt"], r.Device.Log);
    }

    [Fact]
    public async Task CancellingAnIdleWaitLeavesTheOtherRecordingAlone()
    {
        await using var r = new Rig(Mode.Universal);
        r.Device.State = CaptureState.Recording;
        await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        var waiting = await r.Controller.DispatchAsync(new Tick());
        Assert.Equal(InputBusyReason.WindowVisible, waiting.Busy);
        Assert.Equal(0, r.Device.Armed);
        var closed = await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        Assert.Equal(Phase.Off, closed.Phase);
        Assert.Equal(CaptureState.Recording, r.Device.State);
        Assert.False(r.Device.BubbleHidden);
        Assert.Null(r.Device.Changed);
        r.Device.State = CaptureState.Idle;
        r.Clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(Phase.Off, (await r.Controller.DispatchAsync(new Tick())).Phase);
        Assert.Empty(r.Device.Log);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BusyWindowLogDistinguishesSuccessfulWaitFromTimeout(bool clears)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "faults.log");
        await using var r = new Rig(Mode.Universal, diagnostics: new FaultLog(path));
        r.Device.State = CaptureState.Recording;
        await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        Assert.Equal(InputBusyReason.WindowVisible, (await r.Controller.DispatchAsync(new Tick())).Busy);
        r.Clock.Advance(TimeSpan.FromMilliseconds(1200));
        Assert.Empty(r.Device.Log);
        Assert.False(r.Device.BubbleHidden);
        if (clears)
        {
            r.Device.State = CaptureState.Idle;
            r.Device.Changed!();
            await r.Until(Phase.Listening);
            Assert.Equal(["RightAlt"], r.Device.Log);
        }
        else
        {
            r.Clock.Advance(TimeSpan.FromMilliseconds(1800));
            await r.Until(Phase.Fault);
        }
        var log = await File.ReadAllTextAsync(path);
        Assert.Contains("InputBusy=WindowVisible", log);
        Assert.Contains(clears ? "StartedAfterBusy" : "InputBusyTimeout=WindowVisible", log);
        Assert.Contains(clears ? "waitedMs=1200" : "waitedMs=3000", log);
    }

    [Fact]
    public async Task ReleaseCannotAdoptALateUnconfirmedWindowOrInjectEscape()
    {
        var device = new Device { IgnoreAlt = true };
        var driver = new InputDriver(_ => { }, device, _ => Task.FromResult<IRecordingWindow>(device), () => device);
        using var turn = new CancellationTokenSource();
        await driver.ExecuteAsync(new Operation(1, 1, Mode.Universal, Command.Begin), turn.Token);
        turn.Cancel();
        device.State = CaptureState.Recording;
        await driver.ReleaseAsync(1, faulted: true);
        Assert.Equal(["RightAlt"], device.Log);
        Assert.Equal(1, device.Disposed);
    }

    [Fact]
    public async Task ClosingBeforeReadyIsDeliveredCancelsTheOwnedRecording()
    {
        var device = new Device();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var driver = new InputDriver(signal =>
        {
            if (signal is Ready) ready.TrySetResult();
        }, device, _ => Task.FromResult<IRecordingWindow>(device), () => device);
        using var turn = new CancellationTokenSource();
        await driver.ExecuteAsync(new Operation(1, 1, Mode.Universal, Command.Begin), turn.Token);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
        turn.Cancel();
        await driver.ReleaseAsync(1, faulted: false);
        Assert.Equal(CaptureState.Idle, device.State);
        Assert.Equal(["RightAlt", "Escape"], device.Log);
        Assert.False(device.BubbleHidden);
    }

    [Fact]
    public async Task SwitchCancelsAnEnterWaitingForModifiersAndReleasesWindow()
    {
        await using var r = new Rig(Mode.Universal);
        r.Device.HoldEnter = true;
        var turn = await r.Start();
        await r.Speak(turn);
        await r.Device.EnterWaiting.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await r.Controller.DispatchAsync(new SelectMode(Mode.Hex));
        var off = await r.Until(Phase.Off);
        Assert.Equal(Mode.Hex, off.Mode);
        Assert.Equal(["RightAlt", "RightAlt"], r.Device.Log);
        Assert.Equal(1, r.Device.Disposed);
    }

    [Theory]
    [InlineData(Mode.Hex, "cancel")]
    [InlineData(Mode.Universal, "Escape")]
    public async Task OwnedCaptureIsReleasedBeforeAutomaticRecovery(Mode mode, string cancel)
    {
        await using var r = new Rig(mode);
        var turn = await r.Start();
        await r.Controller.DispatchAsync(new Faulted(turn));
        Assert.True((await r.Until(Phase.Fault)).Recovering);
        Assert.Equal(["RightAlt", cancel], r.Device.Log);
        r.Clock.Advance(TimeSpan.FromSeconds(2));
        var ready = await r.Until(Phase.Listening);
        Assert.True(ready.Turn > turn);
        Assert.False(ready.Recovering);
        Assert.Equal(["RightAlt", cancel, "RightAlt"], r.Device.Log);
    }

    [Theory]
    [InlineData(true, "RightAlt RightAlt Enter RightAlt")]
    [InlineData(false, "RightAlt RightAlt RightAlt")]
    public async Task SlowBubbleKeepsTheSameObserverAndNeverTogglesTwice(bool yolo, string keys)
    {
        await using var r = new Rig(Mode.Universal, yolo);
        long turn = await r.Start();
        r.Device.IgnoreAlt = true;
        await r.Speak(turn);
        await r.Until(Phase.Finishing);
        await r.Controller.DispatchAsync(new Tick());
        r.Clock.Advance(TimeSpan.FromSeconds(15));
        var warning = await r.Controller.DispatchAsync(new Tick());
        Assert.True(warning.Recovering);
        Assert.Equal(Phase.Finishing, warning.Phase);
        Assert.Equal(0, r.Device.Disposed);
        Assert.Equal(["RightAlt", "RightAlt"], r.Device.Log);
        r.Clock.Advance(TimeSpan.FromSeconds(3));
        r.Device.IgnoreAlt = false;
        r.Device.State = CaptureState.Idle;
        r.Device.Changed!();
        Assert.True((await r.Until(Phase.Listening)).Turn > turn);
        Assert.Equal(keys, string.Join(' ', r.Device.Log));
        Assert.Equal(1, r.Device.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingWithAStuckWindowReleasesOldTurnAndGuardsReopen(bool reopen)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "faults.log");
        await using var r = new Rig(Mode.Universal, diagnostics: new FaultLog(path));
        long old = await r.Start();
        r.Device.IgnoreAlt = true;
        await r.Speak(old);
        await r.Until(Phase.Finishing);
        var tap = new User(Gesture.Hotkey);
        await r.Controller.DispatchAsync(tap);
        r.Clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.True((await r.Controller.DispatchAsync(new Tick())).StandbyPending);
        if (reopen) await r.Controller.DispatchAsync(tap);
        // The initiating command can fall out of the twelve-event history.
        for (int i = 0; i < 7; i++)
        {
            await r.Controller.DispatchAsync(new User(Gesture.HoldStart));
            await r.Controller.DispatchAsync(new User(Gesture.HoldRelease));
        }
        r.Clock.Advance(TimeSpan.FromSeconds(3));
        var state = await r.Controller.DispatchAsync(new Tick());
        Assert.Equal(reopen ? Phase.Starting : Phase.Off, state.Phase);
        var log = await File.ReadAllTextAsync(path);
        Assert.Contains($"t{old} Finish", log);
        Assert.Contains("EndUnconfirmed", log);
        Assert.DoesNotContain("FinishTimeout", log);
        Assert.False(r.Device.BubbleHidden);
        Assert.Equal(1, r.Device.Disposed);
        Assert.Equal(["RightAlt", "RightAlt"], r.Device.Log);
        await r.Controller.DispatchAsync(new Ended(old));
        if (reopen)
        {
            Assert.Equal(InputBusyReason.WindowVisible, (await r.Controller.DispatchAsync(new Tick())).Busy);
            r.Device.IgnoreAlt = false;
            r.Device.State = CaptureState.Idle;
            r.Device.Changed!();
            Assert.True((await r.Until(Phase.Listening)).Turn > old);
            Assert.Equal(["RightAlt", "RightAlt", "RightAlt"], r.Device.Log);
        }
        else
        {
            r.Clock.Advance(TimeSpan.FromSeconds(30));
            Assert.Equal(Phase.Off, (await r.Controller.DispatchAsync(new Tick())).Phase);
            Assert.Equal(["RightAlt", "RightAlt"], r.Device.Log);
        }
    }

    [Fact]
    public async Task RecoveryDoesNotToggleAnAlreadyBusyInputMethod()
    {
        await using var r = new Rig(Mode.Universal);
        var turn = await r.Start();
        await r.Controller.DispatchAsync(new Faulted(turn));
        await r.Until(Phase.Fault);
        Assert.False(r.Device.BubbleHidden);
        r.Device.State = CaptureState.Recording;
        r.Clock.Advance(TimeSpan.FromSeconds(2));
        await r.Until(Phase.Starting);
        Assert.Equal(InputBusyReason.WindowVisible, (await r.Controller.DispatchAsync(new Tick())).Busy);
        r.Clock.Advance(TimeSpan.FromSeconds(3));
        Assert.False((await r.Until(Phase.Fault)).Recovering);
        Assert.False(r.Device.BubbleHidden);
        r.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(Phase.Fault, (await r.Controller.DispatchAsync(new Tick())).Phase);
        Assert.Equal(["RightAlt", "Escape"], r.Device.Log);
    }

    [Fact]
    public async Task HiddenBeforeStopNeverTogglesOrEnters()
    {
        await using var r = new Rig(Mode.Universal);
        var turn = await r.Start();
        r.Device.VanishBeforeStop = true;
        await r.Speak(turn);
        Assert.True((await r.Until(Phase.Listening)).Turn > turn);
        Assert.Equal(["RightAlt", "RightAlt"], r.Device.Log);
    }

    [Fact]
    public async Task NativeStopBeforeSpeechWaitsForTheWindowToHideThenRearmsWithoutEnter()
    {
        await using var r = new Rig(Mode.Universal);
        long turn = await r.Start();
        r.Clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(Phase.Listening, (await r.Controller.DispatchAsync(new Tick())).Phase);
        Assert.Equal(["RightAlt"], r.Device.Log);

        r.Device.State = CaptureState.Idle;
        r.Device.Changed!();
        Assert.True((await r.Until(Phase.Listening)).Turn > turn);
        Assert.Equal(["RightAlt", "RightAlt"], r.Device.Log);
    }

    [Theory]
    [InlineData(Mode.Universal, true, true, "RightAlt RightAlt Enter RightAlt")]
    [InlineData(Mode.Universal, false, true, "RightAlt RightAlt RightAlt")]
    [InlineData(Mode.Universal, true, false, "RightAlt RightAlt RightAlt")]
    [InlineData(Mode.Hex, true, true, "RightAlt stop RightAlt")]
    public async Task AltTakeoverKeepsOneRecordingAndReturnsToAutomatic(
        Mode mode, bool yolo, bool speech, string expected)
    {
        await using var r = new Rig(mode, yolo);
        await r.Controller.DispatchAsync(new Configure(new(Yolo: yolo, AltTakeover: true)));
        long turn = await r.Start();
        Assert.Equal(mode == Mode.Universal, r.Device.BubbleHidden);
        async Task Tap()
        {
            await r.Controller.DispatchAsync(new RightAlt(turn, AltGesture.Press));
            await r.Controller.DispatchAsync(new RightAlt(turn, AltGesture.Tap));
        }

        await Tap();
        Assert.False(r.Device.BubbleHidden);
        if (speech) await r.Speak(turn);
        r.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True((await r.Controller.DispatchAsync(new Tick())).Manual);
        Assert.Equal(["RightAlt"], r.Device.Log);
        Assert.Equal(CaptureState.Recording, r.Device.State);
        await Tap();
        var next = await r.Until(Phase.Starting);
        Assert.True(next.Turn > turn);
        var ready = await r.Until(Phase.Listening);
        Assert.False(ready.Manual);
        Assert.Equal(mode == Mode.Universal, r.Device.BubbleHidden);
        if (mode == Mode.Universal)
        {
            var atKey = r.Device.BubbleAtKey.ToArray();
            Assert.True(atKey[0]);
            Assert.False(atKey[1]);
            Assert.True(atKey[^1]);
        }
        Assert.Equal(expected, string.Join(' ', r.Device.Log));
    }

    [Fact]
    public async Task ReturningControlRestoresAutomaticBubblePolicyWithoutSendingKeys()
    {
        await using var r = new Rig(Mode.Universal);
        await r.Controller.DispatchAsync(new Configure(new(AltTakeover: true)));
        var turn = await r.Start();
        Assert.True(r.Device.BubbleHidden);
        await r.Controller.DispatchAsync(new RightAlt(turn, AltGesture.Press));
        await r.Controller.DispatchAsync(new RightAlt(turn, AltGesture.Tap));
        Assert.False(r.Device.BubbleHidden);
        await r.Controller.DispatchAsync(new Configure(new(AltTakeover: false)));
        Assert.True(r.Device.BubbleHidden);
        Assert.Equal(["RightAlt"], r.Device.Log);
        await r.Controller.DispatchAsync(new User(Gesture.TrayToggle));
        await r.Until(Phase.Off);
        Assert.False(r.Device.BubbleHidden);
    }

    [Fact]
    public async Task CancelDuringAltTakeoverDoesNotSendOrRestart()
    {
        await using var r = new Rig(Mode.Universal);
        await r.Controller.DispatchAsync(new Configure(new(AltTakeover: true)));
        var turn = await r.Start();
        await r.Controller.DispatchAsync(new RightAlt(turn, AltGesture.Press));
        await r.Controller.DispatchAsync(new RightAlt(turn, AltGesture.Tap));
        await r.Speak(turn);
        await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        r.Clock.Advance(TimeSpan.FromSeconds(1));
        await r.Until(Phase.Off);
        Assert.False(r.Device.BubbleHidden);
        Assert.Equal([true, false], r.Device.BubbleAtKey);
        Assert.Equal(["RightAlt", "Escape"], r.Device.Log);
    }

    [Fact]
    public async Task UserEscapeDoesNotCauseAnotherEscapeOrEnter()
    {
        await using var r = new Rig(Mode.Universal);
        long turn = await r.Start();
        await r.Controller.DispatchAsync(new Voice(turn, true));
        r.Device.State = CaptureState.Idle;
        r.Device.Changed!();
        Assert.True((await r.Until(Phase.Listening)).Turn > turn);
        Assert.Equal(["RightAlt", "RightAlt"], r.Device.Log);
    }

    [Theory]
    [InlineData(Mode.Hex)]
    [InlineData(Mode.Universal)]
    public async Task CannotTakeOverAnExistingRecording(Mode mode)
    {
        await using var r = new Rig(mode);
        r.Device.State = CaptureState.Recording;
        await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        var expected = mode == Mode.Universal ? InputBusyReason.WindowVisible : InputBusyReason.HexRecording;
        Assert.Equal(expected, (await r.Controller.DispatchAsync(new Tick())).Busy);
        r.Clock.Advance(TimeSpan.FromSeconds(3));
        await r.Until(Phase.Fault);
        Assert.Empty(r.Device.Log);
    }

    [Fact]
    public async Task HexFinishesProcessingBeforeStartingOnce()
    {
        await using var r = new Rig(Mode.Hex);
        r.Device.State = CaptureState.Processing;
        await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        Assert.Equal(InputBusyReason.HexProcessing, (await r.Controller.DispatchAsync(new Tick())).Busy);
        Assert.Empty(r.Device.Log);
        r.Device.State = CaptureState.Idle;
        await r.Until(Phase.Listening);
        Assert.Equal(["RightAlt"], r.Device.Log);
    }

    [Fact]
    public async Task MissingHexDoesNotFallBack()
    {
        await using var r = new Rig(Mode.Hex);
        r.Device.Unavailable = true;
        await r.Controller.DispatchAsync(new User(Gesture.Hotkey));
        Assert.Equal(Mode.Hex, (await r.Until(Phase.Fault)).Mode);
        Assert.Empty(r.Device.Log);
        r.Device.Unavailable = false;
        await r.Start();
        Assert.Equal(["RightAlt"], r.Device.Log);
    }

    private sealed class Handler : HttpMessageHandler
    {
        public readonly Queue<string> States = new(["recording", "transcribing", "idle", "idle", "unknown"]);
        public readonly List<string> Actions = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("http://127.0.0.1:1234/control", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer local-test", request.Headers.Authorization!.ToString());
            var bytes = await request.Content!.ReadAsByteArrayAsync(token);
            Assert.Equal(bytes.Length, request.Content.Headers.ContentLength);
            using var json = JsonDocument.Parse(bytes);
            var body = json.RootElement;
            Assert.Equal(6, body.GetProperty("version").GetInt32());
            if (body.GetProperty("command").GetString() == "dictation")
            {
                Actions.Add(body.GetProperty("action").GetString()!);
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"version":6,"status":"done"}""") };
            }
            Assert.Equal("status", body.GetProperty("command").GetString());
            string state = States.Dequeue();
            var reply = new { version = 6, status = "status", listener = new { running = true },
                capture = new { state, pending_jobs = States.Count == 2 ? 1 : 0 } };
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(reply)) };
        }
    }

    [Fact]
    public async Task HexProtocolWaitsForPendingJobsAndRejectsUnknownState()
    {
        var handler = new Handler();
        using var http = new HttpClient(handler);
        var hex = new HexClient(http, 1234, "local-test");
        Assert.Equal(CaptureState.Recording, await hex.ReadAsync(default));
        await hex.StopAsync(false, default);
        Assert.Equal(CaptureState.Processing, await hex.ReadAsync(default));
        Assert.Equal(CaptureState.Processing, await hex.ReadAsync(default));
        Assert.Equal(CaptureState.Idle, await hex.ReadAsync(default));
        await Assert.ThrowsAsync<InvalidDataException>(() => hex.ReadAsync(default));
        await hex.StopAsync(true, default);
        Assert.Equal(["stop", "cancel"], handler.Actions);
    }
}

using System.Threading.Channels;
using System.Runtime.InteropServices;
using Cue = Hooto.Core.Cue;
using NAudio.Wave;
using Hooto.Audio;
using Hooto.Core;
using Hooto.Runtime;

namespace Hooto.Tests;

public sealed class AudioTests
{
    // Synthetic formants. Reference probabilities from Python ONNX Runtime 1.20.1 CPU.
    internal static byte[] Speech()
    {
        using var wav = new WaveFileReader(Path.Combine(AppContext.BaseDirectory, "Fixtures", "speech.wav"));
        Assert.Equal(16000, wav.WaveFormat.SampleRate);
        Assert.Equal(2, wav.WaveFormat.BlockAlign);
        var pcm = new byte[wav.Length];
        wav.ReadExactly(pcm);
        return pcm;
    }

    [Fact]
    public void SilenceAndSpeechMatchReferenceAfterReset()
    {
        using var model = new SileroVad(VoiceMonitor.ModelPath);
        var pcm = MemoryMarshal.Cast<byte, short>(Speech().AsSpan());
        for (int pass = 0; pass < 2; pass++)
        {
            model.Reset();
            foreach (float expected in new[] { .010820f, .013652f, .012060f })
                Assert.InRange(Math.Abs(expected - model.Predict(new short[512])), 0f, .0001f);
            model.Reset();
            var probabilities = new List<float>();
            for (int i = 0; i + 512 <= pcm.Length; i += 512)
                probabilities.Add(model.Predict(pcm.Slice(i, 512)));
            Assert.Equal(3, probabilities.FindIndex(p => p >= .5f));
            Assert.Equal(59, probabilities.FindIndex(3, p => p < .5f));
            Assert.InRange(Math.Abs(probabilities[3] - .81826115f), 0, .0001f);
            Assert.InRange(Math.Abs(probabilities[59] - .35161436f), 0, .0001f);
        }
    }

    internal sealed class Capture : IWaveIn
    {
        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;
        public WaveFormat WaveFormat { get; set; } = new WaveFormat();
        public bool Disposed { get; private set; }
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action? OnStart { get; set; }
        public void StartRecording()
        {
            Started.TrySetResult();
            OnStart?.Invoke();
        }
        public void StopRecording() => RecordingStopped?.Invoke(this, new StoppedEventArgs());
        public void Dispose() => Disposed = true;
        public void Feed(byte[] buffer, int? count = null) =>
            DataAvailable?.Invoke(this, new WaveInEventArgs(buffer, count ?? buffer.Length));
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(1478)]
    [InlineData(8192)]
    public async Task SplitPacketsProduceOnlyInitialStateAndEdges(int blockSize)
    {
        using var device = new Capture();
        var audio = new VoiceMonitor(() => device);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var edges = Channel.CreateUnbounded<bool>();
        var running = audio.RunAsync((value, _) => edges.Writer.TryWrite(value), TimeProvider.System, cts.Token);
        var pcm = Speech();
        var buffer = new byte[blockSize + 24];
        for (int offset = 0; offset < pcm.Length; offset += blockSize)
        {
            int count = Math.Min(blockSize, pcm.Length - offset);
            pcm.AsSpan(offset, count).CopyTo(buffer);
            device.Feed(buffer, count);
            Array.Fill(buffer, (byte)0x7f);
            await Task.Delay(5, cts.Token);
        }
        foreach (bool expected in new[] { false, true, false })
            Assert.Equal(expected, await edges.Reader.ReadAsync(cts.Token));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.False(edges.Reader.TryPeek(out _));
        Assert.True(device.Disposed);
    }

    private sealed class Driver : IInputDriver
    {
        public readonly Channel<Operation> Commands = Channel.CreateUnbounded<Operation>();
        public Task ExecuteAsync(Operation op, CancellationToken token)
        {
            Commands.Writer.TryWrite(op);
            return Task.CompletedTask;
        }
        public ValueTask ReleaseAsync(long turn, bool faulted) => ValueTask.CompletedTask;
        public async Task<Operation> Next() =>
            await Commands.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task OverflowBeforePreparationDoesNotSignalReadiness()
    {
        using var device = new Capture();
        device.OnStart = () =>
        {
            for (int i = 0; i < 100; i++) device.Feed(new byte[1024]);
        };
        var audio = new VoiceMonitor(() => device);
        int notifications = 0;
        await Assert.ThrowsAsync<IOException>(() => audio.RunAsync((_, _) => notifications++,
            TimeProvider.System, CancellationToken.None));
        Assert.True(device.Disposed);
        Assert.Equal(0, notifications);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoPhrasesFinishOnceThenReuseCapture(bool holdThroughLongPause)
    {
        using var device = new Capture();
        var driver = new Driver();
        int opens = 0;
        await using var c = new Controller(Mode.Universal, new(), TimeSpan.FromMilliseconds(500),
            driver, (_, _) => { }, microphone: new VoiceMonitor(() => { opens++; return device; }));
        var silence = new byte[3200];
        var words = Speech();
        await c.DispatchAsync(new User(Gesture.TrayToggle));
        await device.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        device.Feed(silence);
        var first = await driver.Next();
        Assert.Equal(Command.Begin, first.Command);
        await c.DispatchAsync(new Ready(first.Turn));

        async Task Speak()
        {
            for (int i = 0; i < words.Length; i += silence.Length)
            {
                device.Feed(words.AsSpan(i, Math.Min(silence.Length, words.Length - i)).ToArray());
                await Task.Delay(15);
            }
        }
        async Task Pause(int tenths)
        {
            for (int i = 0; i < tenths; i++)
            {
                device.Feed(silence);
                await Task.Delay(100);
            }
        }

        await Speak();
        if (holdThroughLongPause)
        {
            await c.DispatchAsync(new User(Gesture.HoldStart));
            await Pause(60);
            Assert.False(driver.Commands.Reader.TryPeek(out _));
            await c.DispatchAsync(new User(Gesture.HoldRelease));
        }
        await Pause(20);
        await Speak();
        await Pause(34);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
        await Pause(18);
        var finish = await driver.Next();
        Assert.Equal(Command.Finish, finish.Command);
        await c.DispatchAsync(new Ended(first.Turn));
        Assert.Equal(Command.Enter, (await driver.Next()).Command);
        var next = await driver.Next();
        Assert.Equal(Command.Begin, next.Command);
        Assert.Equal(1, opens);
        await c.DispatchAsync(new Ready(next.Turn));
        await c.DispatchAsync(new User(Gesture.TrayToggle));
        Assert.Equal(Command.Cancel, (await driver.Next()).Command);
        Assert.Equal(Phase.Off, (await c.DispatchAsync(new Ended(next.Turn))).Phase);
        Assert.True(device.Disposed);
    }

    [Fact]
    public async Task ClosedCueFollowsMicReleaseAndReopenWaitsForOldRecording()
    {
        using var first = new Capture();
        using var second = new Capture();
        var devices = new Queue<Capture>([first, second]);
        var driver = new Driver();
        var cues = new System.Collections.Concurrent.ConcurrentQueue<Cue>();
        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var c = new Controller(Mode.Universal, new(), TimeSpan.FromMilliseconds(500),
            driver, (s, cue) =>
            {
                if (cue.HasValue) cues.Enqueue(cue.Value);
                if (cue == Cue.Closed) closed.TrySetResult(first.Disposed && s.StandbyPending);
            }, microphone: new VoiceMonitor(devices.Dequeue));
        var tap = new User(Gesture.Hotkey);
        await c.DispatchAsync(new User(Gesture.TrayToggle));
        await first.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        first.Feed(new byte[1024]);
        var begin = await driver.Next();
        await c.DispatchAsync(new Ready(begin.Turn));
        await c.DispatchAsync(tap);
        Assert.Equal(Command.Cancel, (await driver.Next()).Command);
        Assert.True(await closed.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.True((await c.DispatchAsync(tap)).StandbyPending);
        Assert.False(second.Started.Task.IsCompleted);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
        await c.DispatchAsync(new Ended(begin.Turn));
        await second.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        second.Feed(new byte[1024]);
        var next = await driver.Next();
        Assert.Equal(Command.Begin, next.Command);
        Assert.Equal([Cue.Ready, Cue.Closed], cues.ToArray());
        await c.DispatchAsync(new Ready(next.Turn));
        Assert.Equal([Cue.Ready, Cue.Closed, Cue.Ready], cues.ToArray());
    }

    [Fact]
    public async Task DeviceLossIsNotSilenceAndRecoveryReopensMicrophoneAutomatically()
    {
        using var first = new Capture();
        using var second = new Capture();
        var devices = new Queue<Capture>([first, second]);
        var driver = new Driver();
        var fault = new TaskCompletionSource<Cue?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var control = new Controller(Mode.Universal, new(), TimeSpan.FromMilliseconds(500),
            driver, (s, cue) => { if (s.Phase == Phase.Fault) fault.TrySetResult(cue); },
            microphone: new VoiceMonitor(devices.Dequeue));
        await control.DispatchAsync(new User(Gesture.Hotkey));
        await first.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(driver.Commands.Reader.TryPeek(out _));
        first.Feed(new byte[1024]);
        var begin = await driver.Next();
        Assert.Equal(Command.Begin, begin.Command);
        await control.DispatchAsync(new Ready(begin.Turn));
        first.StopRecording();
        Assert.Equal(Cue.Fault, await fault.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.True(first.Disposed);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
        await second.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var result = await control.DispatchAsync(new User(Gesture.TrayToggle));
        Assert.Equal(Phase.Off, result.Phase);
        Assert.True(second.Disposed);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
    }

    [Fact]
    public async Task NoFramesCausesFaultInsteadOfStartingDictation()
    {
        using var device = new Capture();
        var driver = new Driver();
        var fault = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var controller = new Controller(Mode.Hex, new(), TimeSpan.FromMilliseconds(500),
            driver, (s, _) => { if (s.Phase == Phase.Fault) fault.TrySetResult(); },
            microphone: new VoiceMonitor(() => device));
        await controller.DispatchAsync(new User(Gesture.TrayToggle));
        await fault.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(device.Disposed);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
    }
}

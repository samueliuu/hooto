using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using Hooto.Core;
using Hooto.Runtime;
using Hooto.Windows;

namespace Hooto.Tests;

public sealed class ControllerTests
{
    private sealed class Driver : IInputDriver
    {
        public readonly Channel<Operation> Commands = Channel.CreateUnbounded<Operation>();
        public readonly Channel<(long, bool)> Releases = Channel.CreateUnbounded<(long, bool)>();
        public Func<Operation, CancellationToken, Task> Handle = (_, _) => Task.CompletedTask;

        public Task ExecuteAsync(Operation op, CancellationToken cancellation)
        {
            Commands.Writer.TryWrite(op);
            return Handle(op, cancellation);
        }

        public ValueTask ReleaseAsync(long turn, bool faulted) => Releases.Writer.WriteAsync((turn, faulted));

        public async Task<Operation> Next(Command command)
        {
            var op = await Commands.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(command, op.Command);
            return op;
        }
    }

    private static readonly User Start = new(Gesture.Hotkey);

    [Theory]
    [InlineData(Mode.Universal)]
    [InlineData(Mode.Hex)]
    public async Task HoldingRightCtrlProtectsTheCurrentTurnUntilSpeechAndSilenceFinish(Mode mode)
    {
        var driver = new Driver();
        var time = new FakeTimeProvider();
        var keys = new InputGestures();
        await using var controller = new Controller(mode, new(), TimeSpan.FromMilliseconds(500),
            driver, (_, _) => { }, time);
        await controller.DispatchAsync(Start);
        var begin = await driver.Next(Command.Begin);
        await controller.DispatchAsync(new Ready(begin.Turn, Speaking: true));
        await controller.DispatchAsync(new Voice(begin.Turn, false));

        time.Advance(TimeSpan.FromMilliseconds(4999));
        await controller.DispatchAsync(new User(keys.Keyboard(1, 0x1d, 2, 0x11, 4999)!.Value));
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(Phase.Listening, (await controller.DispatchAsync(new Tick())).Phase);
        Assert.False(driver.Commands.Reader.TryPeek(out _));

        await controller.DispatchAsync(new User(keys.Keyboard(1, 0x1d, 3, 0x11, 34999)!.Value));
        time.Advance(TimeSpan.FromSeconds(4));
        await controller.DispatchAsync(new Voice(begin.Turn, true));
        time.Advance(TimeSpan.FromSeconds(8));
        await controller.DispatchAsync(new Voice(begin.Turn, false));
        time.Advance(TimeSpan.FromMilliseconds(4999));
        Assert.Equal(Phase.Listening, (await controller.DispatchAsync(new Tick())).Phase);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(begin.Turn, (await driver.Next(Command.Finish)).Turn);
        await controller.DispatchAsync(new Ended(begin.Turn));
        if (mode == Mode.Universal) await driver.Next(Command.Enter);
        Assert.NotEqual(begin.Turn, (await driver.Next(Command.Begin)).Turn);
    }

    [Fact]
    public async Task ClockDrivesRealLoopAndOutOfOrderObservationsAreHarmless()
    {
        var driver = new Driver();
        var time = new FakeTimeProvider();
        await using var controller = new Controller(Mode.Universal, new(), TimeSpan.FromMilliseconds(500),
            driver, (_, _) => { }, time);
        await controller.DispatchAsync(Start);
        var begin = await driver.Next(Command.Begin);
        await controller.DispatchAsync(new Ready(begin.Turn));
        await controller.DispatchAsync(new Voice(begin.Turn, true));
        await controller.DispatchAsync(new Voice(begin.Turn, false));
        time.Advance(TimeSpan.FromMilliseconds(4999));
        await controller.DispatchAsync(new Voice(begin.Turn, true));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(Phase.Listening, (await controller.DispatchAsync(new Voice(begin.Turn, false))).Phase);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
        time.Advance(TimeSpan.FromSeconds(5));
        var finish = await driver.Next(Command.Finish);
        Assert.Equal(begin.Turn, finish.Turn);
        await controller.DispatchAsync(new Ended(begin.Turn));
        await driver.Next(Command.Enter);
        var next = await driver.Next(Command.Begin);
        Assert.Equal((begin.Turn, false), await driver.Releases.Reader.ReadAsync());
        var result = await controller.DispatchAsync(new Ended(begin.Turn));
        Assert.Equal(next.Turn, result.Turn);
        Assert.Equal(Phase.Starting, result.Phase);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
    }

    [Fact]
    public async Task ContinuousTurnsDoNotLeakCommandsOrTimers()
    {
        var driver = new Driver();
        var time = new FakeTimeProvider();
        var sounds = new System.Collections.Concurrent.ConcurrentQueue<Cue>();
        await using var c = new Controller(Mode.Universal, new(), TimeSpan.FromMilliseconds(500),
            driver, (_, cue) => { if (cue.HasValue) sounds.Enqueue(cue.Value); }, time);
        long previous = 0;
        foreach (var mode in new[] { Mode.Universal, Mode.Hex })
        {
            await c.DispatchAsync(new SelectMode(mode));
            await c.DispatchAsync(Start);
            for (int i = 0; i < 20; i++)
            {
                var begin = await driver.Next(Command.Begin);
                Assert.Equal(mode, begin.Mode);
                Assert.True(begin.Turn > previous);
                await c.DispatchAsync(new Ready(begin.Turn, Speaking: true));
                await c.DispatchAsync(new Ended(previous));
                await c.DispatchAsync(new Faulted(previous));
                await c.DispatchAsync(new Voice(begin.Turn, false));
                time.Advance(TimeSpan.FromSeconds(5));
                var stop = await driver.Next(Command.Finish);
                Assert.Equal(begin.Turn, stop.Turn);
                time.Advance(TimeSpan.FromMilliseconds(mode == Mode.Hex ? 118 : 2484));
                await c.DispatchAsync(new Ended(stop.Turn));
                await c.DispatchAsync(new Ended(stop.Turn));
                if (mode == Mode.Universal) await driver.Next(Command.Enter);
                previous = begin.Turn;
            }
            var last = await driver.Next(Command.Begin);
            await c.DispatchAsync(new Ready(last.Turn));
            await c.DispatchAsync(new User(Gesture.TrayToggle));
            await driver.Next(Command.Cancel);
            var closed = await c.DispatchAsync(new Ended(last.Turn));
            Assert.Equal(Phase.Off, closed.Phase);
            time.Advance(TimeSpan.FromMinutes(20));
            await c.DispatchAsync(new Ended(last.Turn));
            Assert.False(driver.Commands.Reader.TryPeek(out _));
        }
        Assert.Equal(new[] { Cue.Ready, Cue.Closed, Cue.Ready, Cue.Closed }, sounds.ToArray());
    }

    [Fact]
    public async Task CancelledStartReleasesBlockedDriverWithoutAnAlarm()
    {
        var driver = new Driver { Handle = (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token) };
        var time = new FakeTimeProvider();
        var cues = new List<Cue>();
        await using var controller = new Controller(Mode.Universal, new(), TimeSpan.FromMilliseconds(500),
            driver, (_, cue) => { if (cue.HasValue) cues.Add(cue.Value); }, time);
        await controller.DispatchAsync(Start);
        var begin = await driver.Next(Command.Begin);
        for (int tap = 0; tap < 5; tap++)
        {
            time.Advance(TimeSpan.FromMilliseconds(180));
            await controller.DispatchAsync(Start);
        }
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(Phase.Off, (await controller.DispatchAsync(new Tick())).Phase);
        Assert.Empty(cues);
        Assert.True(driver.Releases.Reader.TryRead(out var release));
        Assert.Equal((begin.Turn, false), release);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
    }

    [Fact]
    public async Task HungBeginDoesNotBlockExitOrFaultCleanup()
    {
        var driver = new Driver { Handle = (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token) };
        var time = new FakeTimeProvider();
        var fault = new TaskCompletionSource<Snapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var controller = new Controller(Mode.Hex, new(), TimeSpan.FromMilliseconds(500),
            driver, (snapshot, _) => { if (snapshot.Phase == Phase.Fault) fault.TrySetResult(snapshot); }, time);
        var state = await controller.DispatchAsync(Start);
        await driver.Next(Command.Begin);
        time.Advance(TimeSpan.FromSeconds(3));
        var failed = await fault.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(Mode.Hex, failed.Mode);
        Assert.Equal((state.Turn, true), await driver.Releases.Reader.ReadAsync());
        Assert.Equal(Phase.Fault, (await controller.DispatchAsync(new Ready(state.Turn))).Phase);
        Assert.True((await controller.DispatchAsync(new User(Gesture.Exit))).Exiting);
        Assert.False(driver.Commands.Reader.TryPeek(out _));
    }

    [Fact]
    public async Task OnlyFaultsWriteRecentControlEventsAndSafeErrorCodes()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "faults.log");
        var driver = new Driver { Handle = (_, _) => throw new IOException("private text") };
        await using var controller = new Controller(Mode.Universal, new(), TimeSpan.FromMilliseconds(500),
            driver, (_, _) => { }) { Diagnostics = new FaultLog(path) };
        await controller.DispatchAsync(new User(Gesture.Activity));
        Assert.False(File.Exists(path));

        await controller.DispatchAsync(Start);
        await driver.Next(Command.Begin);
        Assert.Equal(Phase.Fault, (await controller.DispatchAsync(new Tick())).Phase);
        var log = await File.ReadAllTextAsync(path);
        Assert.Contains("Hotkey", log);
        Assert.Contains("Begin IOException", log);
        Assert.Contains("Starting>Fault", log);
        Assert.DoesNotContain("private text", log);
        Assert.DoesNotContain("Activity", log);
    }

    [Fact]
    public async Task DriverErrorStopsAndManualRetryKeepsMode()
    {
        var driver = new Driver { Handle = (_, _) => throw new IOException() };
        await using var c = new Controller(Mode.Hex, new(), TimeSpan.FromMilliseconds(500),
            driver, (_, _) => { });
        await c.DispatchAsync(Start);
        var first = await driver.Next(Command.Begin);
        var failed = await c.DispatchAsync(new User(Gesture.Activity));
        Assert.Equal(Phase.Fault, failed.Phase);
        Assert.Equal((first.Turn, true), await driver.Releases.Reader.ReadAsync());
        driver.Handle = (_, _) => Task.CompletedTask;
        await c.DispatchAsync(Start);
        var next = await driver.Next(Command.Begin);
        Assert.Equal(Mode.Hex, next.Mode);
        Assert.NotEqual(first.Turn, next.Turn);
    }
}

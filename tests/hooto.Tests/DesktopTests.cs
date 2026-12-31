using Hooto.Core;
using Hooto.Settings;
using Hooto.Tray;
using Hooto.Windows;

namespace Hooto.Tests;

public sealed class DesktopTests
{
    private readonly InputGestures input = new();

    [Fact]
    public void MutedCloseStaysInStandbyAfterSuccessfulCancelWithoutEndNotification()
    {
        var s = new Session(Mode.Universal, new(Sounds: false), TimeSpan.FromMilliseconds(500));
        Decision Step(Signal signal, int ms) => s.Step(signal, TimeSpan.FromMilliseconds(ms));
        var begin = Step(new User(Gesture.TrayToggle), 0).Action!;
        Step(new Completed(begin.Turn, begin.Id), 40);
        Step(new Ready(begin.Turn), 100);
        var cancel = Step(new User(Gesture.Hotkey), 1000).Action!;
        var waiting = Step(new Tick(), 1500);
        Assert.Equal(FaceState.On, TrayApp.Appearance(waiting.State, FaceState.On));
        var closed = Step(new Completed(cancel.Turn, cancel.Id), 1600);
        Assert.Null(closed.Sound);
        Assert.Equal(FaceState.Off, TrayApp.Appearance(closed.State, FaceState.On));
        Assert.Equal(Phase.Finishing, closed.State.Phase);
        var timeout = Step(new Tick(), 16000);
        Assert.Equal(Phase.Off, timeout.State.Phase);
        Assert.Equal(FaceState.Off, TrayApp.Appearance(timeout.State, FaceState.Off));
        Assert.Null(timeout.Sound);
    }

    [Fact]
    public void CloseRequestMarksGlowClosingUntilRestart()
    {
        var s = new Session(Mode.Universal, new(Sounds: false), TimeSpan.FromMilliseconds(500));
        Decision Step(Signal signal, int ms) => s.Step(signal, TimeSpan.FromMilliseconds(ms));
        var begin = Step(new User(Gesture.TrayToggle), 0).Action!;
        Step(new Completed(begin.Turn, begin.Id), 40);
        Step(new Ready(begin.Turn), 100);
        var closing = Step(new User(Gesture.Hotkey), 1000);
        Assert.Equal(Phase.Finishing, closing.State.Phase);
        Assert.True(closing.State.Closing);
        Assert.False(closing.State.StandbyPending);
        var restart = Step(new User(Gesture.Hotkey), 1150);
        Assert.False(restart.State.Closing);
    }

    [Fact]
    public void IdleSwitchAndExitRequestsAlsoMarkGlowClosing()
    {
        Session New()
        {
            var s = new Session(Mode.Universal, new(Sounds: false, IdleMinutes: 1), TimeSpan.FromMilliseconds(500));
            var begin = s.Step(new User(Gesture.TrayToggle), TimeSpan.Zero).Action!;
            s.Step(new Completed(begin.Turn, begin.Id), TimeSpan.FromMilliseconds(40));
            s.Step(new Ready(begin.Turn), TimeSpan.FromMilliseconds(100));
            return s;
        }
        var idle = New();
        Assert.True(idle.Step(new Tick(), TimeSpan.FromMinutes(1)).State.Closing);
        var switching = New();
        Assert.True(switching.Step(new SelectMode(Mode.Hex), TimeSpan.FromMilliseconds(1000)).State.Closing);
        var exiting = New();
        Assert.True(exiting.Step(new User(Gesture.Exit), TimeSpan.FromMilliseconds(1000)).State.Closing);
    }

    private Gesture? Ctrl(long ms, bool up = false) =>
        input.Keyboard(1, 0x1d, (ushort)(up ? 3 : 2), 0x11, ms);

    [Theory]
    [InlineData(123, 30, 16)]
    [InlineData(282, 15, 30)]
    [InlineData(96, 14, 32)]
    [InlineData(22, 21, 148)]
    public void AShortRightCtrlEchoDoesNotUndoTheFirstTap(int first, int gap, int second)
    {
        Assert.Equal(Gesture.HoldStart, Ctrl(0));
        Assert.Equal(Gesture.Hotkey, Ctrl(first, true));
        Assert.Equal(Gesture.HoldStart, Ctrl(first + gap));
        Assert.Equal(Gesture.HoldAbort, Ctrl(first + gap + second, true));
        Assert.Equal(Gesture.HoldStart, Ctrl(500));
        Assert.Equal(Gesture.Hotkey, Ctrl(600, true));
    }

    [Theory]
    [InlineData(20, 90, Gesture.Hotkey)]
    [InlineData(80, 20, Gesture.Hotkey)]
    [InlineData(15, 700, Gesture.HoldRelease)]
    public void NormalSecondTapAndLongHoldRemainAvailable(int gap, int duration, Gesture expected)
    {
        Ctrl(0);
        Assert.Equal(Gesture.Hotkey, Ctrl(100, true));
        Ctrl(100 + gap);
        Assert.Equal(expected, Ctrl(100 + gap + duration, true));
    }

    [Fact]
    public void RightCtrlEchoDoesNotSwallowAnIntentionalSecondTap()
    {
        Ctrl(0);
        Assert.Equal(Gesture.Hotkey, Ctrl(100, true));
        Ctrl(115);
        Assert.Equal(Gesture.HoldAbort, Ctrl(145, true));
        Ctrl(175);
        Assert.Equal(Gesture.Hotkey, Ctrl(275, true));
    }

    [Fact]
    public void RightCtrlEchoFilterDoesNotCombineSeparateDevices()
    {
        Ctrl(0);
        Ctrl(120, true);
        Assert.Equal(Gesture.HoldStart, input.Keyboard(2, 0x1d, 2, 0x11, 140));
        Assert.Equal(Gesture.Hotkey, input.Keyboard(2, 0x1d, 3, 0x11, 160));
    }

    [Fact]
    public void SwitchingPresetsOnlyAcceptsTheChosenPhysicalKey()
    {
        Gesture? Tap(ushort scan, ushort flags, ushort key, Gesture press = Gesture.Activity)
        {
            Assert.Equal(press, input.Keyboard(1, scan, flags, key, 0));
            return input.Keyboard(1, scan, (ushort)(flags | 1), key, 80);
        }
        foreach (var preset in Enum.GetValues<Hotkey>())
        {
            input.SelectHotkey(preset);
            Gesture Expected(Hotkey key) => preset == key ? Gesture.Hotkey : Gesture.Activity;
            var press = preset == Hotkey.RightCtrl ? Gesture.HoldStart : Gesture.Activity;
            Assert.Equal(Expected(Hotkey.RightCtrl), Tap(0x1d, 2, 0x11, press));
            Assert.Equal(Expected(Hotkey.RightCtrl), Tap(0x1d, 2, 0xa3, press));
            Assert.Equal(Expected(Hotkey.RightShift), Tap(0x36, 0, 0x10));
            Assert.Equal(Expected(Hotkey.RightShift), Tap(0x36, 0, 0xa1));
            Assert.Equal(Expected(Hotkey.Pause), Tap(0x45, 4, 0x13));
            Assert.Equal(Expected(Hotkey.Pause), Tap(0x45, 0, 0x13));
            Assert.Equal(Gesture.Activity, Tap(0x45, 2, 0x90)); // Num Lock
            Assert.Equal(Gesture.Activity, Tap(0x38, 2, 0x12)); // Dictation shortcut
            Assert.Equal(Gesture.Activity, Tap(0x1d, 0, 0x11));
            Assert.Equal(Gesture.Activity, Tap(0x2a, 0, 0x10));
        }
    }

    [Fact]
    public void SelectingAKeyDoesNotTurnAnExistingPressIntoATap()
    {
        Ctrl(0);
        input.SelectHotkey(Hotkey.RightShift);
        Assert.Equal(Gesture.Activity, Ctrl(50, true));
        input.Keyboard(1, 0x36, 0, 0x10, 60);
        input.Keyboard(1, 0x1e, 0, 0x41, 75);
        input.Keyboard(1, 0x1e, 1, 0x41, 80);
        Assert.Equal(Gesture.Activity, input.Keyboard(1, 0x36, 1, 0x10, 90));
        input.Keyboard(1, 0x36, 0, 0x10, 100);
        input.SelectHotkey(Hotkey.Pause);
        input.SelectHotkey(Hotkey.RightShift);
        Assert.Equal(Gesture.Activity, input.Keyboard(1, 0x36, 1, 0x10, 140));
        input.Keyboard(1, 0x36, 0, 0x10, 200);
        Assert.Equal(Gesture.Hotkey, input.Keyboard(1, 0x36, 1, 0x10, 240));
    }

    [Theory]
    [InlineData(150, Gesture.Hotkey)]
    [InlineData(699, Gesture.Hotkey)]
    [InlineData(700, Gesture.HoldRelease)]
    [InlineData(5000, Gesture.HoldRelease)]
    public void TapOnReleaseOnlyAndNoRepeat(long duration, Gesture expected)
    {
        Assert.Equal(Gesture.HoldStart, Ctrl(0));
        Assert.Equal(Gesture.Activity, Ctrl(100));
        Assert.Equal(expected, Ctrl(duration, true));
        Assert.Equal(Gesture.Activity, Ctrl(duration + 1, true));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(1000)]
    public void ChordsAndHotkeyChangesAbortOnlyOnce(int duration)
    {
        Assert.Equal(Gesture.HoldStart, Ctrl(0));
        Assert.Equal(Gesture.HoldAbort, input.Keyboard(1, 0x2e, 0, 0x43, 5));
        Assert.Equal(Gesture.Activity, input.Keyboard(1, 0x2e, 0, 0x43, 6));
        Assert.Equal(Gesture.Activity, input.Keyboard(1, 0x2e, 1, 0x43, 7));
        Assert.Equal(Gesture.Activity, Ctrl(duration, true));

        Assert.Equal(Gesture.HoldStart, Ctrl(2000));
        Assert.Equal(Gesture.HoldAbort, input.Mouse(1, 1, 0, 0));
        Assert.Equal(Gesture.Activity, input.Mouse(1, 2, 0, 0));
        Assert.Equal(Gesture.Activity, Ctrl(2000 + duration, true));

        Assert.Equal(Gesture.HoldStart, Ctrl(4000));
        Assert.Equal(Gesture.HoldAbort, input.SelectHotkey(Hotkey.RightCtrl));
        Assert.Equal(Gesture.Activity, Ctrl(4000 + duration, true));
        Assert.Equal(Gesture.HoldStart, Ctrl(6000));
        Assert.Equal(Gesture.HoldAbort, input.SelectHotkey(Hotkey.RightShift));
        Assert.Equal(Gesture.Activity, Ctrl(6000 + duration, true));
    }

    [Fact]
    public void MouseMovementAndInjectionDoNotBreakHoldOrLeftCtrlIsolation()
    {
        Assert.Null(input.SelectHotkey(Hotkey.RightCtrl));
        Assert.Equal(Gesture.HoldStart, Ctrl(0));
        Assert.Equal(Gesture.Activity, input.Mouse(1, 0, 4, -2));
        Assert.Null(input.Keyboard(0, 0x2e, 0, 0x43, 10));
        Assert.Null(input.Keyboard(1, 0x2e, 0, 0xff, 11));
        Assert.Equal(Gesture.HoldRelease, Ctrl(800, true));

        Assert.Equal(Gesture.Activity, input.Keyboard(1, 0x1d, 0, 0x11, 900));
        Assert.Equal(Gesture.Activity, input.Keyboard(1, 0x1d, 1, 0x11, 2000));
        Assert.Equal(Gesture.HoldStart, Ctrl(2100));
        Assert.Equal(Gesture.Activity, input.Mouse(1, 0, 1, 1));
        Assert.Equal(Gesture.Hotkey, Ctrl(2200, true));

        Assert.Equal(Gesture.Activity, input.Keyboard(1, 0x2a, 0, 0x10, 2300));
        Assert.Equal(Gesture.Activity, Ctrl(2310));
        Assert.Equal(Gesture.Activity, Ctrl(4000, true));
    }

    [Theory]
    [InlineData(nameof(Hotkey.RightShift), 0x36, 0, 0x10)]
    [InlineData(nameof(Hotkey.Pause), 0x45, 4, 0x13)]
    public void RightShiftAndPauseKeepTapOnlyGestures(string name, ushort scan, ushort flags, ushort key)
    {
        var preset = Enum.Parse<Hotkey>(name);
        Assert.Null(input.SelectHotkey(preset));
        Assert.Equal(Gesture.Activity, input.Keyboard(1, scan, flags, key, 0));
        Assert.Equal(Gesture.Hotkey, input.Keyboard(1, scan, (ushort)(flags | 1), key, 80));
        Assert.Equal(Gesture.Activity, input.Keyboard(1, scan, flags, key, 200));
        Assert.Equal(Gesture.Activity, input.Keyboard(1, scan, (ushort)(flags | 1), key, 1000));
        Assert.Equal(Gesture.Activity, input.Keyboard(1, scan, flags, key, 1100));
        Assert.Null(input.SelectHotkey(preset));
        Assert.Equal(Gesture.Hotkey, input.Keyboard(1, scan, (ushort)(flags | 1), key, 1200));
    }

    [Fact]
    public void ChordsNeverCancelSpeech()
    {
        Ctrl(0);
        input.Keyboard(1, 0x2e, 0, 0x43, 10);
        input.Keyboard(1, 0x2e, 1, 0x43, 20);
        Assert.Equal(Gesture.Activity, Ctrl(50, true));
        input.Keyboard(1, 0x2a, 0, 0x10, 100);
        Ctrl(120);
        Assert.Equal(Gesture.Activity, Ctrl(160, true));
        input.Keyboard(1, 0x2a, 1, 0x10, 180);
        Ctrl(200);
        input.Mouse(1, 0x400, 0, 0);
        Assert.Equal(Gesture.Activity, Ctrl(280, true));
        Ctrl(300);
        Assert.Equal(Gesture.Hotkey, Ctrl(350, true));
    }

    [Fact]
    public void InjectedAltEnterAndImeEchoCannotResetIdle()
    {
        Assert.Null(input.Keyboard(0, 0x38, 2, 0x12, 0));
        Assert.Null(input.Keyboard(0, 0x1c, 0, 0x0d, 0));
        Assert.Null(input.Keyboard(0, 0, 0, 0xe8, 0));
        Assert.Null(input.Keyboard(0, 0x1d, 3, 0x11, 0));
        Assert.Null(input.Mouse(0, 1, 1, 1));
        Assert.Null(input.Mouse(1, 0, 0, 0));
        Assert.Equal(Gesture.Activity, input.Mouse(1, 0, -1, 1));
        Assert.Equal(Gesture.Activity, input.Mouse(1, 1, 0, 0));
        Assert.Equal(Gesture.Activity, input.Mouse(1, 0x400, 0, 0));
    }

    [Theory]
    [InlineData(nameof(Hotkey.RightCtrl), 0x1d, 2, 0x11)]
    [InlineData(nameof(Hotkey.RightShift), 0x36, 0, 0x10)]
    [InlineData(nameof(Hotkey.Pause), 0x45, 4, 0x13)]
    public void PhysicalTapsRestartThenCloseAndMouseDoesNotReopen(
        string preset, int scan, int flags, int key)
    {
        input.SelectHotkey(Enum.Parse<Hotkey>(preset));
        var session = new Session(Mode.Universal, new(), TimeSpan.FromMilliseconds(500));
        Gesture? Key(long ms, bool up) =>
            input.Keyboard(1, (ushort)scan, (ushort)(flags | (up ? 1 : 0)), (ushort)key, ms);
        Decision Tap(int ms)
        {
            var press = Key(ms, false);
            Assert.Equal(preset == nameof(Hotkey.RightCtrl) ? Gesture.HoldStart : Gesture.Activity, press);
            Assert.Null(session.Step(new User(press!.Value), TimeSpan.FromMilliseconds(ms)).Action);
            var gesture = Key(ms + 50, true);
            Assert.Equal(Gesture.Hotkey, gesture);
            return session.Step(new User(gesture!.Value), TimeSpan.FromMilliseconds(ms + 50));
        }

        var begin = Tap(0).Action!;
        Assert.Equal(Command.Begin, begin.Command);
        session.Step(new Completed(begin.Turn, begin.Id), TimeSpan.FromMilliseconds(60));
        Assert.Equal(Phase.Listening,
            session.Step(new Ready(begin.Turn), TimeSpan.FromMilliseconds(100)).State.Phase);

        var cancel = Tap(1000).Action!;
        Assert.Equal(Command.Cancel, cancel.Command);
        var second = Tap(1200);
        Assert.Null(second.Action);
        Assert.Null(second.Sound);
        var ended = session.Step(new Ended(begin.Turn), TimeSpan.FromMilliseconds(1280));
        Assert.Null(ended.Action);
        Assert.Null(ended.Sound);
        var restart = session.Step(new Completed(cancel.Turn, cancel.Id), TimeSpan.FromMilliseconds(1300));
        Assert.Null(restart.Sound);
        Assert.NotNull(restart.Action);
        var next = restart.Action!;
        Assert.Equal(Command.Begin, next.Command);
        Assert.NotEqual(begin.Turn, next.Turn);
        var restartedAck = session.Step(new Completed(next.Turn, next.Id), TimeSpan.FromMilliseconds(1320));
        Assert.Null(restartedAck.Action);
        Assert.Null(restartedAck.Sound);
        var restartedReady = session.Step(new Ready(next.Turn), TimeSpan.FromMilliseconds(1350));
        Assert.Equal(Cue.Ready, restartedReady.Sound);
        Assert.Equal(Phase.Listening, restartedReady.State.Phase);

        var closeCancel = Tap(2000).Action!;
        Assert.Equal(Command.Cancel, closeCancel.Command);
        var closeAck = session.Step(new Completed(closeCancel.Turn, closeCancel.Id), TimeSpan.FromMilliseconds(2060));
        Assert.Null(closeAck.Action);
        Assert.Null(closeAck.Sound);
        var closeEnded = session.Step(new Ended(next.Turn), TimeSpan.FromMilliseconds(2100));
        Assert.Null(closeEnded.Action);
        Assert.Null(closeEnded.Sound);
        var waiting = session.Step(new Tick(), TimeSpan.FromMilliseconds(2400));
        Assert.Null(waiting.Action);
        Assert.Null(waiting.Sound);
        Assert.NotEqual(Phase.Off, waiting.State.Phase);
        var closed = session.Step(new Tick(), TimeSpan.FromMilliseconds(2600));
        Assert.Null(closed.Action);
        Assert.Equal(Phase.Off, closed.State.Phase);
        Assert.Equal(Cue.Closed, closed.Sound);

        var activity = input.Mouse(1, 0, 1, 0)!.Value;
        var afterMouse = session.Step(new User(activity), TimeSpan.FromSeconds(3));
        Assert.Equal(Phase.Off, afterMouse.State.Phase);
        Assert.Null(afterMouse.Action);
        Assert.Null(afterMouse.Sound);
    }

    [Fact]
    public void FaceDoesNotFlashOffBetweenTurns()
    {
        Assert.Equal(FaceState.Off, TrayApp.Appearance(Phase.Starting, FaceState.Off));
        Assert.Equal(FaceState.On, TrayApp.Appearance(Phase.Listening, FaceState.Off));
        Assert.Equal(FaceState.On, TrayApp.Appearance(Phase.Finishing, FaceState.On));
        Assert.Equal(FaceState.On, TrayApp.Appearance(Phase.Starting, FaceState.On));
        Assert.Equal(FaceState.Fault, TrayApp.Appearance(Phase.Fault, FaceState.On));
        Assert.Equal(FaceState.Off, TrayApp.Appearance(Phase.Off, FaceState.On));
    }

    [Fact]
    public void PreferencesRoundTripWithoutActivatingRunState()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "settings.json");
        var store = new SettingsStore(path);
        Assert.Equal(Options.Default, store.Load());
        Assert.False(Options.Default.AutoListen);
        var saved = new Options(Mode.Hex, new Preferences(false, false, 3, 60), true, Hotkey.Pause);
        store.Save(saved);
        Assert.Equal(saved, store.Load());
        File.WriteAllText(path, """{"Mode":"Hex","Preferences":{"Sounds":false},"AutoListen":true}""");
        Assert.Equal(new Options(Mode.Hex, new Preferences(Sounds:false), true, Hotkey.RightCtrl), store.Load());
        store.Save(Options.Default);
        Assert.Equal(Options.Default, store.Load());
        File.WriteAllText(path, """{"AutoListen":true,"Preferences":{"SilenceSeconds":1}}""");
        Assert.Equal(Options.Default, store.Load());
        File.WriteAllText(path, "invalid");
        Assert.Equal(Options.Default, store.Load());
    }
}

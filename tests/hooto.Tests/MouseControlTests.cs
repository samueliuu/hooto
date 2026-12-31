using System.ComponentModel;
using Hooto.Core;
using Hooto.Settings;
using Hooto.Windows;

namespace Hooto.Tests;

public sealed class MouseControlTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OverlappingHoldsEndOnlyOnTheLastRelease(bool mouseFirst)
    {
        var gestures = new List<Gesture>();
        var controls = new ControlGestures(gestures.Add);
        controls.Keyboard(Gesture.HoldStart);
        controls.Mouse(Gesture.HoldStart);
        if (mouseFirst)
        {
            controls.Mouse(Gesture.HoldRelease);
            controls.Keyboard(Gesture.HoldRelease);
        }
        else
        {
            controls.Keyboard(Gesture.HoldAbort);
            controls.Mouse(Gesture.HoldRelease);
        }
        controls.Keyboard(Gesture.Hotkey);
        controls.Mouse(Gesture.HoldStart);
        controls.Mouse(Gesture.Hotkey);
        Assert.Equal([Gesture.HoldStart, Gesture.HoldRelease, Gesture.Hotkey,
            Gesture.HoldStart, Gesture.Hotkey], gestures);
    }

    [Fact]
    public void SettingsRoundTripEveryMouseKeyAndDefaultToNone()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "settings.json");
        var store = new SettingsStore(path);
        Assert.Equal(MouseKey.None, Options.Default.MouseKey);

        foreach (var key in Enum.GetValues<MouseKey>())
        {
            var options = Options.Default with { MouseKey = key, Mode = Mode.Hex, Chinese = false };
            store.Save(options);
            Assert.Equal(options, store.Load());
            Assert.Contains($"\"MouseKey\": \"{key}\"", File.ReadAllText(path));
        }
    }

    [Fact]
    public void LegacySettingsWithoutMouseKeyKeepOtherValues()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            {"Mode":"Hex","Preferences":{"Yolo":false,"Sounds":false,"SilenceSeconds":8,"IdleMinutes":30,"AltTakeover":true},
             "AutoListen":true,"Hotkey":"Pause","Chinese":false,"Theme":"Dark"}
            """);

        var loaded = new SettingsStore(path).Load();
        Assert.Equal(MouseKey.None, loaded.MouseKey);
        Assert.Equal(Mode.Hex, loaded.Mode);
        Assert.False(loaded.Preferences.Yolo);
        Assert.False(loaded.Preferences.Sounds);
        Assert.Equal(8, loaded.Preferences.SilenceSeconds);
        Assert.Equal(30, loaded.Preferences.IdleMinutes);
        Assert.True(loaded.Preferences.AltTakeover);
        Assert.True(loaded.AutoListen);
        Assert.Equal(Keys.Pause, loaded.Control.Key);
        Assert.False(loaded.Chinese);
        Assert.Equal(AppTheme.Dark, loaded.Theme);
    }

    [Theory]
    [InlineData("\"Back\"")]
    [InlineData("\"2\"")]
    [InlineData("\"Middle, X1\"")]
    [InlineData("2")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void CorruptMouseKeyFallsBackWithoutLosingOtherSettings(string corrupt)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $$"""
            {"Mode":"Hex","Preferences":{"Yolo":false,"SilenceSeconds":8,"IdleMinutes":30},
             "AutoListen":true,"Chinese":false,"Theme":"Dark","MouseKey":{{corrupt}}}
            """);

        var loaded = new SettingsStore(path).Load();
        Assert.Equal(MouseKey.None, loaded.MouseKey);
        Assert.Equal(Mode.Hex, loaded.Mode);
        Assert.False(loaded.Preferences.Yolo);
        Assert.Equal(8, loaded.Preferences.SilenceSeconds);
        Assert.Equal(30, loaded.Preferences.IdleMinutes);
        Assert.True(loaded.AutoListen);
        Assert.False(loaded.Chinese);
        Assert.Equal(AppTheme.Dark, loaded.Theme);
    }

    [Fact]
    public void NativeDecoderAcceptsOnlyMiddleAndXButtons()
    {
        Assert.True(MouseHookInput.TryDecode(0x0207, 0, 0, 10, out var middleDown));
        Assert.Equal(new MouseControlInput(MouseKey.Middle, false, false, 10), middleDown);
        Assert.True(MouseHookInput.TryDecode(0x0208, 0, 0, 20, out var middleUp));
        Assert.Equal(new MouseControlInput(MouseKey.Middle, true, false, 20), middleUp);

        Assert.True(MouseHookInput.TryDecode(0x020B, 2u << 16, 0, 30, out var x2Down));
        Assert.Equal(new MouseControlInput(MouseKey.X2, false, false, 30), x2Down);
        Assert.True(MouseHookInput.TryDecode(0x020C, 1u << 16, 0, 40, out var x1Up));
        Assert.Equal(new MouseControlInput(MouseKey.X1, true, false, 40), x1Up);
        Assert.True(MouseHookInput.TryDecode(0x0207, 0, 3, 50, out var injected));
        Assert.True(injected.Injected);

        Assert.False(MouseHookInput.TryDecode(0x020B, 3u << 16, 0, 60, out _));
        Assert.False(MouseHookInput.TryDecode(0x0200, 0, 0, 60, out _));
        Assert.False(MouseHookInput.TryDecode(0x0201, 0, 0, 60, out _));
        Assert.False(MouseHookInput.TryDecode(0x0202, 0, 0, 60, out _));
        Assert.False(MouseHookInput.TryDecode(0x0204, 0, 0, 60, out _));
        Assert.False(MouseHookInput.TryDecode(0x0205, 0, 0, 60, out _));
        Assert.False(MouseHookInput.TryDecode(0x020A, 120u << 16, 0, 60, out _));
        Assert.False(MouseHookInput.TryDecode(0x020E, 120u << 16, 0, 60, out _));
    }

    [Fact]
    public void HookIsOptInAndSelectingTheSameKeyIsIdempotent()
    {
        var backend = new FakeBackend();
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);
        Assert.False(backend.IsActive);
        Assert.Equal(0, backend.Starts);

        hook.Select(MouseKey.None);
        Assert.Equal(0, backend.Starts);
        Assert.Equal(0, backend.Stops);

        hook.Select(MouseKey.Middle);
        hook.Select(MouseKey.Middle);
        Assert.True(backend.IsActive);
        Assert.Equal(1, backend.Starts);
        Assert.Empty(gestures);

        hook.Select(MouseKey.None);
        Assert.False(backend.IsActive);
        Assert.Equal(1, backend.Stops);
    }

    [Theory]
    [InlineData(nameof(MouseKey.Middle))]
    [InlineData(nameof(MouseKey.X1))]
    [InlineData(nameof(MouseKey.X2))]
    public void ShortLongAndRepeatedPressesReuseKeyboardGestures(string name)
    {
        var key = Enum.Parse<MouseKey>(name);
        var backend = new FakeBackend();
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);
        hook.Select(key);

        Assert.True(backend.Fire(new(key, false, false, 1000)).Consume);
        Assert.True(backend.Fire(new(key, true, false, 1199)).Consume);
        Assert.True(backend.Fire(new(key, false, false, 1300)).Consume);
        Assert.True(backend.Fire(new(key, true, false, 1350)).Consume);
        Assert.True(backend.Fire(new(key, false, false, 2000)).Consume);
        Assert.True(backend.Fire(new(key, true, false, 2700)).Consume);

        Assert.Equal([Gesture.HoldStart, Gesture.Hotkey, Gesture.HoldStart, Gesture.Hotkey,
            Gesture.HoldStart, Gesture.HoldRelease], gestures);
    }

    [Fact]
    public void InjectedEventsPassWithoutChangingCaptureOrTiming()
    {
        var backend = new FakeBackend();
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);
        hook.Select(MouseKey.X1);

        Assert.False(backend.Fire(new(MouseKey.X1, false, true, 0)).Consume);
        Assert.False(backend.Fire(new(MouseKey.X1, true, true, 50)).Consume);
        Assert.True(backend.Fire(new(MouseKey.X1, false, false, 100)).Consume);
        Assert.False(backend.Fire(new(MouseKey.X1, true, true, 150)).Consume);
        Assert.True(backend.Fire(new(MouseKey.X1, true, false, 800)).Consume);

        Assert.Equal([Gesture.HoldStart, Gesture.HoldRelease], gestures);
    }

    [Fact]
    public void OtherButtonsPassWhileSelectedButtonIsActive()
    {
        var backend = new FakeBackend();
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);
        hook.Select(MouseKey.Middle);

        Assert.False(backend.Fire(new(MouseKey.X1, false, false, 100)).Consume);
        Assert.False(backend.Fire(new(MouseKey.X1, true, false, 150)).Consume);
        Assert.True(backend.Fire(new(MouseKey.Middle, false, false, 200)).Consume);
        Assert.False(backend.Fire(new(MouseKey.X2, false, false, 250)).Consume);
        Assert.True(backend.Fire(new(MouseKey.Middle, true, false, 300)).Consume);

        Assert.Equal([Gesture.HoldStart, Gesture.Hotkey], gestures);
    }

    [Fact]
    public void SwitchingKeyAbortsOldHoldAndStillSuppressesItsRelease()
    {
        var backend = new FakeBackend();
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);
        hook.Select(MouseKey.Middle);
        backend.Fire(new(MouseKey.Middle, false, false, 100));

        hook.Select(MouseKey.X1);
        Assert.True(backend.Fire(new(MouseKey.Middle, true, false, 150)).Consume);
        Assert.True(backend.Fire(new(MouseKey.X1, false, false, 200)).Consume);
        Assert.True(backend.Fire(new(MouseKey.X1, true, false, 250)).Consume);

        Assert.Equal([Gesture.HoldStart, Gesture.HoldAbort, Gesture.HoldStart, Gesture.Hotkey], gestures);
        Assert.True(backend.IsActive);
    }

    [Fact]
    public void SelectingNoneWhileHeldAbortsThenDrainsTheCapturedRelease()
    {
        var backend = new FakeBackend();
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);
        hook.Select(MouseKey.Middle);
        backend.Fire(new(MouseKey.Middle, false, false, 0));

        hook.Select(MouseKey.None);
        Assert.True(backend.IsActive);
        var release = backend.Fire(new(MouseKey.Middle, true, false, 50));
        Assert.True(release.Consume);
        Assert.True(release.StopAfter);

        Assert.False(backend.IsActive);
        Assert.Equal([Gesture.HoldStart, Gesture.HoldAbort], gestures);
        hook.Select(MouseKey.X1);
        Assert.True(backend.IsActive);
        Assert.Equal(2, backend.Starts);
        Assert.Equal(1, backend.Stops);
    }

    [Fact]
    public void SelectingNoneAfterSwitchStillStopsWhenTheCapturedButtonReleases()
    {
        var backend = new FakeBackend();
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);
        hook.Select(MouseKey.Middle);
        backend.Fire(new(MouseKey.Middle, false, false, 0));
        hook.Select(MouseKey.X1);
        hook.Select(MouseKey.None);

        var release = backend.Fire(new(MouseKey.Middle, true, false, 50));

        Assert.True(release.Consume);
        Assert.True(release.StopAfter);
        Assert.False(backend.IsActive);
        Assert.Equal([Gesture.HoldStart, Gesture.HoldAbort], gestures);
    }

    [Fact]
    public void HookFailureKeepsThePreviousSelection()
    {
        var backend = new FakeBackend { StartFailure = new Win32Exception(5) };
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);

        Assert.Throws<Win32Exception>(() => hook.Select(MouseKey.Middle));
        Assert.False(backend.IsActive);
        Assert.Equal(0, backend.Starts);
        Assert.Empty(gestures);

        backend.StartFailure = null;
        hook.Select(MouseKey.Middle);
        Assert.True(backend.IsActive);
        Assert.Equal(1, backend.Starts);
    }

    [Fact]
    public void UnhookFailureKeepsTheOriginalSelection()
    {
        var backend = new FakeBackend();
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);
        hook.Select(MouseKey.Middle);
        backend.StopFailure = new Win32Exception(6);

        Assert.Throws<Win32Exception>(() => hook.Select(MouseKey.None));
        backend.StopFailure = null;
        Assert.True(backend.IsActive);
        Assert.True(backend.Fire(new(MouseKey.Middle, false, false, 100)).Consume);
        Assert.True(backend.Fire(new(MouseKey.Middle, true, false, 150)).Consume);
        Assert.Equal([Gesture.HoldStart, Gesture.Hotkey], gestures);
    }

    [Fact]
    public void InvalidMouseKeyValueLeavesTheHookUntouched()
    {
        var backend = new FakeBackend();
        using var hook = new MouseControlHook(_ => { }, backend);
        Assert.Throws<ArgumentOutOfRangeException>(() => hook.Select((MouseKey)99));
        Assert.False(backend.IsActive);
        Assert.Equal(0, backend.Starts);
    }

    [Fact]
    public void FixedInterleavingKeepsCapturedAndActiveButtonsDistinct()
    {
        var backend = new FakeBackend();
        var gestures = new List<Gesture>();
        using var hook = new MouseControlHook(gestures.Add, backend);
        hook.Select(MouseKey.Middle);
        Assert.True(backend.Fire(new(MouseKey.Middle, false, false, 100)).Consume);
        hook.Select(MouseKey.X1);
        Assert.True(backend.Fire(new(MouseKey.X1, false, false, 150)).Consume);

        var oldRelease = backend.Fire(new(MouseKey.Middle, true, false, 200));
        Assert.True(oldRelease.Consume);
        Assert.Null(oldRelease.Emit);
        Assert.False(oldRelease.StopAfter);
        var activeRelease = backend.Fire(new(MouseKey.X1, true, false, 230));
        Assert.True(activeRelease.Consume);
        Assert.Equal(Gesture.Hotkey, activeRelease.Emit);
        Assert.True(backend.IsActive);

        Assert.Equal([Gesture.HoldStart, Gesture.HoldAbort, Gesture.HoldStart, Gesture.Hotkey], gestures);
    }

    private sealed class FakeBackend : IMouseHookBackend
    {
        private Func<MouseControlInput, MouseHookResult>? handler;
        internal Exception? StartFailure { get; set; }
        internal Exception? StopFailure { get; set; }
        internal int Starts { get; private set; }
        internal int Stops { get; private set; }
        public bool IsActive => handler is not null;

        public void Start(Func<MouseControlInput, MouseHookResult> value)
        {
            if (StartFailure is not null) throw StartFailure;
            if (IsActive) throw new InvalidOperationException();
            handler = value;
            Starts++;
        }

        public void Stop()
        {
            if (StopFailure is not null) throw StopFailure;
            Stops++;
            handler = null;
        }

        internal MouseHookResult Fire(MouseControlInput input) =>
            (handler ?? throw new InvalidOperationException())(input);
    }
}

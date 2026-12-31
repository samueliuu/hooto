using System.Windows.Forms;
using Shortcut = Hooto.Settings.Shortcut;
using Hooto.Core;
using Hooto.Input;
using Hooto.Settings;
using Hooto.Windows;

namespace Hooto.Tests;

public sealed class ShortcutTests
{
    [Fact]
    public void DefaultsAreValidDistinctAndLabeled()
    {
        Assert.Equal(new Shortcut(Keys.RControlKey), Shortcut.ControlDefault);
        Assert.Equal(new Shortcut(Keys.RMenu), Shortcut.DictationDefault);
        Assert.True(Shortcut.ControlDefault.IsValid);
        Assert.True(Shortcut.DictationDefault.IsValid);
        Assert.False(Shortcut.ControlDefault.Conflicts(Shortcut.DictationDefault));
        Assert.Equal("Right Ctrl", Shortcut.ControlDefault.Label(false));
        Assert.Equal("Right Alt", Shortcut.DictationDefault.Label(false));
        Assert.Equal("右 Ctrl", Shortcut.ControlDefault.Label(true));
        Assert.Equal("右 Alt", Shortcut.DictationDefault.Label(true));
    }

    [Fact]
    public void ValidationAcceptsSafeSinglesAndCombinationsAndRejectsUnsafeValues()
    {
        Assert.True(new Shortcut(Keys.LControlKey).IsValid);
        Assert.True(new Shortcut(Keys.RShiftKey).IsValid);
        Assert.True(new Shortcut(Keys.LMenu).IsValid);
        Assert.True(new Shortcut(Keys.Pause).IsValid);
        Assert.True(new Shortcut(Keys.F8).IsValid);
        Assert.True(new Shortcut(Keys.VolumeMute).IsValid);
        Assert.True(new Shortcut(Keys.Space, Keys.Control | Keys.Shift).IsValid);
        Assert.True(new Shortcut(Keys.A, Keys.Shift).IsValid);
        Assert.True(new Shortcut(Keys.Delete, Keys.Alt).IsValid);

        Assert.False(new Shortcut(Keys.None).IsValid);
        Assert.False(new Shortcut(Keys.A).IsValid);
        Assert.False(new Shortcut(Keys.Space).IsValid);
        Assert.False(new Shortcut(Keys.Enter).IsValid);
        Assert.False(new Shortcut(Keys.LButton).IsValid);
        Assert.False(new Shortcut(Keys.RButton).IsValid);
        Assert.False(new Shortcut(Keys.ControlKey).IsValid);
        Assert.False(new Shortcut(Keys.LControlKey, Keys.Control).IsValid);
        Assert.False(new Shortcut(Keys.Space, Keys.LWin).IsValid);
        Assert.False(new Shortcut((Keys)0x20020).IsValid);
        Assert.False(new Shortcut(Keys.LWin).IsValid);
        Assert.False(new Shortcut(Keys.Sleep).IsValid);
        Assert.False(new Shortcut(Keys.Delete, Keys.Control | Keys.Alt).IsValid);
        Assert.False(new Shortcut(Keys.ProcessKey, Keys.Control).IsValid);
    }

    [Fact]
    public void ConflictsRequireTheSamePhysicalKeyAndModifiers()
    {
        var combo = new Shortcut(Keys.Space, Keys.Control | Keys.Shift);
        Assert.True(combo.Conflicts(new Shortcut(Keys.Space, Keys.Shift | Keys.Control)));
        Assert.False(combo.Conflicts(new Shortcut(Keys.Space, Keys.Control)));
        Assert.False(combo.Conflicts(new Shortcut(Keys.Enter, Keys.Control | Keys.Shift)));
        Assert.False(new Shortcut(Keys.LControlKey).Conflicts(new Shortcut(Keys.RControlKey)));
        Assert.False(Shortcut.ControlDefault.Conflicts(combo));
        Assert.False(Shortcut.ControlDefault.Conflicts(null!));
    }

    [Fact]
    public void LabelsFormatCombinationsInEnglishAndChinese()
    {
        Assert.Equal("Ctrl+Shift+Space", new Shortcut(Keys.Space, Keys.Control | Keys.Shift).Label(false));
        Assert.Equal("Ctrl+Shift+空格", new Shortcut(Keys.Space, Keys.Control | Keys.Shift).Label(true));
        Assert.Equal("Ctrl+Alt+Shift+A", new Shortcut(Keys.A, Keys.Control | Keys.Alt | Keys.Shift).Label(false));
        Assert.Equal("F8", new Shortcut(Keys.F8).Label(false));
        Assert.Equal("Pause", new Shortcut(Keys.Pause).Label(false));
        Assert.Equal("Left Alt", new Shortcut(Keys.LMenu).Label(false));
    }

    [Fact]
    public void RawInputMatchesCombinationOnlyWithExactModifiers()
    {
        var input = new InputGestures();
        var combo = new Shortcut(Keys.Space, Keys.Control | Keys.Shift);
        Assert.Null(input.SelectHotkey(combo));

        Assert.Equal(Gesture.Activity, SendKey(input, 0, false, 0x1d, 0, 0x11));
        Assert.Equal(Gesture.Activity, SendKey(input, 10, false, 0x2a, 0, 0x10));
        Assert.Equal(Gesture.Activity, SendKey(input, 20, false, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Hotkey, SendKey(input, 80, true, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Activity, SendKey(input, 90, true, 0x2a, 0, 0x10));
        Assert.Equal(Gesture.Activity, SendKey(input, 100, true, 0x1d, 0, 0x11));

        Assert.Equal(Gesture.Activity, SendKey(input, 200, false, 0x1d, 2, 0xa3));
        Assert.Equal(Gesture.Activity, SendKey(input, 210, false, 0x36, 0, 0xa1));
        Assert.Equal(Gesture.Activity, SendKey(input, 220, false, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Activity, SendKey(input, 1000, true, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Activity, SendKey(input, 1010, true, 0x36, 0, 0xa1));
        Assert.Equal(Gesture.Activity, SendKey(input, 1020, true, 0x1d, 2, 0xa3));

        Assert.Equal(Gesture.Activity, SendKey(input, 1100, false, 0x1d, 0, 0x11));
        Assert.Equal(Gesture.Activity, SendKey(input, 1110, false, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Activity, SendKey(input, 1160, true, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Activity, SendKey(input, 1170, true, 0x1d, 0, 0x11));

        Assert.Equal(Gesture.Activity, SendKey(input, 1200, false, 0x1d, 0, 0x11));
        Assert.Equal(Gesture.Activity, SendKey(input, 1210, false, 0x2a, 0, 0x10));
        Assert.Equal(Gesture.Activity, SendKey(input, 1220, false, 0x5b, 0, 0x5b));
        Assert.Equal(Gesture.Activity, SendKey(input, 1230, false, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Activity, SendKey(input, 1280, true, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Activity, SendKey(input, 1290, true, 0x5b, 0, 0x5b));
        Assert.Equal(Gesture.Activity, SendKey(input, 1300, true, 0x2a, 0, 0x10));
        Assert.Equal(Gesture.Activity, SendKey(input, 1310, true, 0x1d, 0, 0x11));
    }

    [Fact]
    public void RawInputCombinationAbortsWhenAnotherKeyJoinsOrInjectedInputArrives()
    {
        var input = new InputGestures();
        input.SelectHotkey(new Shortcut(Keys.Space, Keys.Control | Keys.Shift));
        SendKey(input, 0, false, 0x1d, 0, 0x11);
        SendKey(input, 10, false, 0x2a, 0, 0x10);
        Assert.Equal(Gesture.Activity, SendKey(input, 20, false, 0x39, 0, 0x20));
        Assert.Null(input.Keyboard(0, 0x39, 1, 0x20, 30));
        Assert.Null(input.Keyboard(1, 0x39, 1, 0xff, 31));
        Assert.Equal(Gesture.Activity, SendKey(input, 40, false, 0x1e, 0, 0x41));
        Assert.Equal(Gesture.Activity, SendKey(input, 80, true, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Activity, SendKey(input, 90, true, 0x1e, 0, 0x41));
        Assert.Equal(Gesture.Activity, SendKey(input, 100, true, 0x2a, 0, 0x10));
        Assert.Equal(Gesture.Activity, SendKey(input, 110, true, 0x1d, 0, 0x11));
    }

    [Fact]
    public void LongHoldBehaviorRemainsLimitedToRightControl()
    {
        var input = new InputGestures();
        Assert.Equal(Gesture.HoldStart, SendKey(input, 0, false, 0x1d, 2, 0x11));
        Assert.Equal(Gesture.HoldRelease, SendKey(input, 800, true, 0x1d, 2, 0x11));
        Assert.Equal(Gesture.HoldStart, SendKey(input, 900, false, 0x1d, 2, 0xa3));
        Assert.Equal(Gesture.Hotkey, SendKey(input, 1000, true, 0x1d, 2, 0xa3));

        input.SelectHotkey(new Shortcut(Keys.Space, Keys.Control | Keys.Shift));
        Assert.Equal(Gesture.Activity, SendKey(input, 1100, false, 0x1d, 0, 0x11));
        Assert.Equal(Gesture.Activity, SendKey(input, 1110, false, 0x2a, 0, 0x10));
        Assert.Equal(Gesture.Activity, SendKey(input, 1120, false, 0x39, 0, 0x20));
        Assert.Equal(Gesture.Activity, SendKey(input, 2000, true, 0x39, 0, 0x20));
        SendKey(input, 2010, true, 0x2a, 0, 0x10);
        SendKey(input, 2020, true, 0x1d, 0, 0x11);

        input.SelectHotkey(new Shortcut(Keys.F8));
        Assert.Equal(Gesture.Activity, SendKey(input, 2100, false, 0x42, 0, 0x77));
        Assert.Equal(Gesture.Activity, SendKey(input, 3000, true, 0x42, 0, 0x77));
        Assert.Equal(Gesture.Activity, SendKey(input, 3100, false, 0x42, 0, 0x77));
        Assert.Equal(Gesture.Hotkey, SendKey(input, 3150, true, 0x42, 0, 0x77));

        input.SelectHotkey(new Shortcut(Keys.RShiftKey));
        Assert.Equal(Gesture.Activity, SendKey(input, 3200, false, 0x36, 0, 0xa1));
        Assert.Equal(Gesture.Activity, SendKey(input, 4000, true, 0x36, 0, 0xa1));
    }

    [Fact]
    public void SelectingAnotherShortcutAbortsARightControlHoldAndInvalidSelectionThrows()
    {
        var input = new InputGestures();
        Assert.Equal(Gesture.HoldStart, SendKey(input, 0, false, 0x1d, 2, 0x11));
        Assert.Equal(Gesture.HoldAbort, input.SelectHotkey(new Shortcut(Keys.F8)));
        Assert.Equal(Gesture.Activity, SendKey(input, 50, true, 0x1d, 2, 0x11));

        input.SelectHotkey(Shortcut.ControlDefault);
        Assert.Equal(Gesture.HoldStart, SendKey(input, 100, false, 0x1d, 2, 0x11));
        Assert.Equal(Gesture.HoldAbort, input.SelectHotkey(Shortcut.ControlDefault));
        Assert.Equal(Gesture.Activity, SendKey(input, 150, true, 0x1d, 2, 0x11));
        Assert.Throws<ArgumentException>(() => input.SelectHotkey(new Shortcut(Keys.None)));
    }

    [Fact]
    public void RawInputIgnoresInjectedKeysAndPreservesMouseActivityAndAbort()
    {
        var input = new InputGestures();
        Assert.Null(input.Keyboard(0, 0x1d, 2, 0x11, 0));
        Assert.Null(input.Keyboard(1, 0x1d, 2, 0xff, 1));
        Assert.Equal(Gesture.HoldStart, SendKey(input, 10, false, 0x1d, 2, 0x11));
        Assert.Equal(Gesture.Activity, input.Mouse(1, 0, 4, -2));
        Assert.Equal(Gesture.HoldAbort, input.Mouse(1, 1, 0, 0));
        Assert.Equal(Gesture.Activity, SendKey(input, 20, true, 0x1d, 2, 0x11));
        Assert.Equal(Gesture.Activity, input.Mouse(1, 1, 0, 0));
        Assert.Null(input.Mouse(0, 1, 1, 1));
        Assert.Null(input.Mouse(1, 0, 0, 0));
    }

    [Fact]
    public void HookKeysCanonicalizesSidesAndReportsExactModifierState()
    {
        Assert.Equal(Keys.RControlKey, HookKeys.Canonical(0x11, 0x1d, 0x01));
        Assert.Equal(Keys.LControlKey, HookKeys.Canonical(0x11, 0x1d, 0x00));
        Assert.Equal(Keys.RMenu, HookKeys.Canonical(0x12, 0x38, 0x01));
        Assert.Equal(Keys.LMenu, HookKeys.Canonical(0x12, 0x38, 0x00));
        Assert.Equal(Keys.RShiftKey, HookKeys.Canonical(0x10, 0x36, 0x00));
        Assert.Equal(Keys.LShiftKey, HookKeys.Canonical(0x10, 0x2a, 0x00));
        Assert.Equal(Keys.RControlKey, HookKeys.Canonical(0xa3, 0x1d, 0x01));

        Assert.Equal((Keys.Control | Keys.Shift, false),
            HookKeys.ModifierState([Keys.LControlKey, Keys.RShiftKey, Keys.Space], Keys.Space));
        Assert.True(HookKeys.ModifierState([Keys.LControlKey, Keys.RControlKey, Keys.Space], Keys.Space).Extra);
        Assert.True(HookKeys.ModifierState([Keys.LWin, Keys.LControlKey, Keys.Space], Keys.Space).Extra);
        Assert.Equal((Keys.None, false), HookKeys.ModifierState([Keys.RMenu], Keys.RMenu));
    }

    [Fact]
    public void ShortcutPressInterceptsOnlyTheExactActiveFinalKey()
    {
        var events = new List<RightAlt>();
        var combo = new Shortcut(Keys.Space, Keys.Control | Keys.Shift);
        var press = new ShortcutPress(events.Add, combo);
        Assert.Equal(AltRoute.Pass, press.Route(0, Keys.Space, false, false, combo.Modifiers, false));
        Assert.Equal(AltRoute.Pass, press.Route(7, Keys.C, false, false, combo.Modifiers, false));
        Assert.Equal(AltRoute.Pass, press.Route(7, Keys.Space, false, false, Keys.Control, false));
        Assert.Equal(AltRoute.Pass, press.Route(7, Keys.Space, false, false, combo.Modifiers, true));
        Assert.Equal(AltRoute.Pass, press.Route(7, Keys.Space, false, true, combo.Modifiers, false));
        Assert.Equal(AltRoute.Consume, press.Route(7, Keys.Space, false, false, combo.Modifiers, false));
        Assert.Equal(AltRoute.Consume, press.Route(7, Keys.Space, false, false, combo.Modifiers, false));
        Assert.Equal(AltRoute.Pass, press.Route(7, Keys.C, false, false, Keys.None, false));
        Assert.Equal(AltRoute.Consume, press.Route(7, Keys.Space, true, false, combo.Modifiers, false));
        Assert.Equal(AltRoute.Pass, press.Route(7, Keys.Space, true, false, combo.Modifiers, false));
        Assert.Equal([new RightAlt(7, AltGesture.Press), new RightAlt(7, AltGesture.Tap)], events);
    }

    [Fact]
    public void SingleModifierHookPressTapsAloneAndForwardsChords()
    {
        var events = new List<RightAlt>();
        var tap = new ModifierPress(events.Add, Keys.RControlKey);
        Assert.Equal(AltRoute.Pass, tap.Route(7, Keys.RControlKey, false, false, true));
        Assert.Equal(AltRoute.Consume, tap.Route(7, Keys.RControlKey, false, false, false));
        Assert.Equal(AltRoute.Consume, tap.Route(7, Keys.RControlKey, false, false, false));
        Assert.Equal(AltRoute.Consume, tap.Route(7, Keys.RControlKey, true, false, false));
        Assert.Equal([new RightAlt(7, AltGesture.Press), new RightAlt(7, AltGesture.Tap)], events);

        events.Clear();
        var chord = new ModifierPress(events.Add, Keys.RControlKey);
        Assert.Equal(AltRoute.Consume, chord.Route(9, Keys.RControlKey, false, false, false));
        Assert.Equal(AltRoute.ForwardChord, chord.Route(9, Keys.C, false, false, false));
        Assert.Equal(AltRoute.Pass, chord.Route(9, Keys.C, true, false, false));
        Assert.Equal(AltRoute.Pass, chord.Route(9, Keys.RControlKey, true, false, false));
        Assert.Equal([new RightAlt(9, AltGesture.Press), new RightAlt(9, AltGesture.Chord)], events);
    }

    [Fact]
    public void RightAltHookExposesConfigurableDictation()
    {
        using var hook = new RightAltHook(_ => { });
        Assert.Equal(Shortcut.DictationDefault, hook.Dictation);
        var combo = new Shortcut(Keys.Space, Keys.Control | Keys.Shift);
        hook.Dictation = combo;
        Assert.Equal(combo, hook.Dictation);
        Assert.Throws<ArgumentException>(() => hook.Dictation = new Shortcut(Keys.None));
        Assert.Equal(combo, hook.Dictation);
    }

    [Fact]
    public void WindowsKeysMapsRightAltToChosenDictationWithoutInjecting()
    {
        var keys = new WindowsKeys();
        Assert.Equal(Shortcut.DictationDefault, keys.Dictation);
        var combo = new Shortcut(Keys.Space, Keys.Control | Keys.Shift);
        keys.Dictation = combo;
        Assert.Equal(combo, keys.Dictation);
        Assert.Equal(combo, WindowsKeys.Resolve(Key.RightAlt, keys.Dictation));
        Assert.Equal(new Shortcut(Keys.Enter), WindowsKeys.Resolve(Key.Enter, keys.Dictation));
        Assert.Equal(new Shortcut(Keys.Escape), WindowsKeys.Resolve(Key.Escape, keys.Dictation));
        Assert.Equal([
            new WindowsKeys.Stroke(Keys.LControlKey, false),
            new WindowsKeys.Stroke(Keys.LShiftKey, false),
            new WindowsKeys.Stroke(Keys.Space, false),
            new WindowsKeys.Stroke(Keys.Space, true),
            new WindowsKeys.Stroke(Keys.LShiftKey, true),
            new WindowsKeys.Stroke(Keys.LControlKey, true)
        ], WindowsKeys.TapPlan(keys.Dictation));
        Assert.Equal(new WindowsKeys.NativeKey(0xA5, 0x38, 0x0009), WindowsKeys.Describe(Keys.RMenu, false));
        Assert.Equal(new WindowsKeys.NativeKey(0xA5, 0x38, 0x000B), WindowsKeys.Describe(Keys.RMenu, true));
        Assert.Equal(new WindowsKeys.NativeKey(0x1B, 0, 0), WindowsKeys.Describe(Keys.Escape, false));
        Assert.Throws<ArgumentException>(() => keys.Dictation = new Shortcut(Keys.None));
        Assert.Equal(combo, keys.Dictation);
    }

    [Fact]
    public async Task WindowsKeysDictationReadsAndWritesAreAtomic()
    {
        var keys = new WindowsKeys();
        var first = Shortcut.ControlDefault;
        var second = new Shortcut(Keys.Space, Keys.Control | Keys.Shift);
        keys.Dictation = first;
        int failures = 0;
        var tasks = Enumerable.Range(0, 4).Select(index => Task.Run(() =>
        {
            for (int iteration = 0; iteration < 1000; iteration++)
            {
                keys.Dictation = (iteration + index) % 2 == 0 ? first : second;
                var seen = keys.Dictation;
                if (seen != first && seen != second) Interlocked.Increment(ref failures);
            }
        })).ToArray();
        await Task.WhenAll(tasks);
        Assert.Equal(0, failures);
    }

    private static Gesture? SendKey(InputGestures input, long now, bool up,
        ushort scan, ushort flags, ushort key) =>
        input.Keyboard(1, scan, (ushort)(flags | (up ? 1 : 0)), key, now);
}

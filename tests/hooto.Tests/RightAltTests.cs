using Hooto.Core;
using Hooto.Windows;

namespace Hooto.Tests;

public sealed class RightAltTests
{
    private const Keys RightAltKey = Keys.RMenu;
    private readonly List<RightAlt> events = [];

    [Fact]
    public void CaptureRequiresAnEnabledListeningTurn()
    {
        var state = new Snapshot(Phase.Listening, Mode.Universal, 7, false, new());
        Assert.Equal(0, RightAltHook.Target(state));
        state = state with { Preferences = new(AltTakeover: true) };
        Assert.Equal(7, RightAltHook.Target(state));
        foreach (var phase in new[] { Phase.Off, Phase.Fault, Phase.Starting, Phase.Finishing })
            Assert.Equal(0, RightAltHook.Target(state with { Phase = phase }));
    }

    [Fact]
    public void OnePhysicalTapEmitsOnePressAndOneTapAndNeverConsumesInjectedInput()
    {
        var key = new ModifierPress(events.Add, Keys.RMenu);
        Assert.Equal(AltRoute.Pass, key.Route(0, RightAltKey, false, false, false));
        Assert.Equal(AltRoute.Pass, key.Route(7, Keys.LMenu, false, false, false));
        Assert.Equal(AltRoute.Pass, key.Route(7, RightAltKey, false, false, true));
        Assert.Equal(AltRoute.Pass, key.Route(7, RightAltKey, true, false, false));
        Assert.Empty(events);
        Assert.Equal(AltRoute.Consume, key.Route(7, RightAltKey, false, false, false));
        Assert.Equal(AltRoute.Consume, key.Route(7, RightAltKey, false, false, false));
        Assert.Equal(AltRoute.Pass, key.Route(7, RightAltKey, false, true, false));
        Assert.Equal(AltRoute.Pass, key.Route(7, RightAltKey, true, true, false));
        Assert.Equal(AltRoute.Consume, key.Route(7, RightAltKey, true, false, false));
        Assert.Equal(AltRoute.Pass, key.Route(7, RightAltKey, true, false, false));
        Assert.Equal([new RightAlt(7, AltGesture.Press), new RightAlt(7, AltGesture.Tap)], events);
    }

    [Theory]
    [InlineData(0xa1)]
    [InlineData(0x20)]
    [InlineData(0x09)]
    public void ChordRestoresTheRightAltDownAndKeepsTheNativeKeyUps(int other)
    {
        var key = new ModifierPress(events.Add, Keys.RMenu);
        Assert.Equal(AltRoute.Consume, key.Route(7, RightAltKey, false, false, false));
        Assert.Equal(AltRoute.ForwardChord, key.Route(7, (Keys)other, false, false, false));
        Assert.Equal(AltRoute.Pass, key.Route(7, (Keys)other, true, false, false));
        Assert.Equal(AltRoute.Pass, key.Route(7, RightAltKey, true, false, false));
        Assert.Equal([new RightAlt(7, AltGesture.Press), new RightAlt(7, AltGesture.Chord)], events);
    }
}

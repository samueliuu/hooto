using Hooto.Windows;

namespace Hooto.Tests;

public sealed class BubbleDiscoveryTests
{
    private static readonly WindowId Existing = new(10, 20, 30);
    private static readonly WindowId Bubble = new(11, 21, 31);
    private static readonly WindowId Other = new(12, 22, 32);

    [Theory]
    [InlineData(0x80000000u, 0u, true)]
    [InlineData(0u, 0x08000000u, true)]
    [InlineData(0u, 0x80u, true)]
    [InlineData(0u, 8u, true)]
    [InlineData(0x00C00000u, 8u, false)]
    [InlineData(0u, 0u, false)]
    public void FloatingWindowFilterDoesNotNeedGeometryOrBrand(uint style, uint extended, bool accepted) =>
        Assert.Equal(accepted, WindowSurvey.IsFloating(style, extended));

    [Fact]
    public void OnlyANewStableWindowQualifiesAndOtherWindowsCannotReplaceIt()
    {
        var search = new BubbleDiscovery([Existing], null);
        Assert.Null(search.Observe([Existing], 0));
        Assert.Null(search.Observe([Existing, Bubble], 900));
        Assert.Equal(Bubble, search.Observe([Existing, Bubble], 1100));
        Assert.Equal(Bubble, search.Observe([Other, Bubble], 1200));
        Assert.Equal(Bubble, search.Observe([Other], 1400));
    }

    [Fact]
    public void TransientAndAmbiguousWindowsDoNotTriggerReady()
    {
        var search = new BubbleDiscovery([], null);
        Assert.Null(search.Observe([Other], 0));
        Assert.Null(search.Observe([], 30));
        Assert.Null(search.Observe([Other, Bubble], 50));
        Assert.Null(search.Observe([Bubble, Other], 300));
        Assert.Null(search.Observe([Bubble], 350));
        Assert.Equal(Bubble, search.Observe([Bubble], 550));
    }

    [Fact]
    public void ReuseRequiresFreshAppearanceAndTheSameOwner()
    {
        var search = new BubbleDiscovery([], Bubble);
        Assert.Null(search.Observe([], 0));
        Assert.Equal(Bubble, search.Observe([Other, Bubble], 40));
        var replacement = new WindowId(Bubble.Handle, 700, 900);
        var next = new BubbleDiscovery([], Bubble);
        Assert.Null(next.Observe([replacement], 50));
        Assert.Equal(replacement, next.Observe([replacement], 250));
        Assert.Null(new BubbleDiscovery([Bubble], Bubble).Observe([Bubble], 500));
    }

    [Fact]
    public void PreexistingWindowsAndShortLivedCandidatesDoNotAccumulateTime()
    {
        var search = new BubbleDiscovery([Existing], null);
        Assert.Null(search.Observe([Existing, Bubble], 0));
        Assert.Null(search.Observe([Existing], 40));
        Assert.Null(search.Observe([Existing, Bubble], 500));
        Assert.Equal(Bubble, search.Observe([Existing, Bubble], 700));
    }
}

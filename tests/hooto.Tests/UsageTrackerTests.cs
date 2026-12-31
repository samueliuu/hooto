using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Hooto.Tray;

namespace Hooto.Tests;

public sealed class UsageTrackerTests
{
    private static readonly DateTimeOffset UtcStart = new(2026, 1, 2, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StartsStandbyAndRecordsLocalTodaySegment()
    {
        using var temp = new TempDir();
        var clock = Clock(UtcStart);
        using var tracker = new UsageTracker(temp.File, clock);

        var initial = tracker.Read();
        Assert.Equal(TimeSpan.Zero, initial.Active);
        Assert.Equal(TimeSpan.Zero, initial.Standby);
        Assert.Equal(TimeSpan.Zero, initial.Current);
        Assert.Empty(initial.Today);

        clock.Advance(TimeSpan.FromSeconds(5));
        tracker.SetActive(false);
        Assert.False(File.Exists(temp.File));
        clock.Advance(TimeSpan.FromSeconds(5));
        var view = tracker.Read();
        Assert.Equal(TimeSpan.Zero, view.Active);
        Assert.Equal(TimeSpan.FromSeconds(10), view.Standby);
        Assert.Equal(TimeSpan.FromSeconds(10), view.Current);
        var span = Assert.Single(view.Today);
        Assert.Equal(Local(2026, 1, 2, 9, 0, 0), span.Start);
        Assert.Equal(Local(2026, 1, 2, 9, 0, 10), span.End);
        Assert.False(span.Active);
        Assert.Equal(DateTimeKind.Local, span.Start.Kind);
    }

    [Fact]
    public void TracksSwitchesAndKeepsSameStateRenewalsContinuous()
    {
        using var temp = new TempDir();
        var clock = Clock(UtcStart);
        using var tracker = new UsageTracker(temp.File, clock);

        clock.Advance(TimeSpan.FromSeconds(10));
        tracker.SetActive(true);
        clock.Advance(TimeSpan.FromSeconds(5));
        tracker.SetActive(true);
        clock.Advance(TimeSpan.FromSeconds(5));
        var view = tracker.Read();
        Assert.Equal(TimeSpan.FromSeconds(10), view.Active);
        Assert.Equal(TimeSpan.FromSeconds(10), view.Standby);
        Assert.Equal(TimeSpan.FromSeconds(10), view.Current);
        Assert.Equal(new[]
        {
            new UsageSpan(Local(2026, 1, 2, 9, 0, 0), Local(2026, 1, 2, 9, 0, 10), false),
            new UsageSpan(Local(2026, 1, 2, 9, 0, 10), Local(2026, 1, 2, 9, 0, 20), true)
        }, view.Today);

        tracker.SetActive(false);
        var switched = tracker.Read();
        Assert.Equal(TimeSpan.FromSeconds(10), switched.Active);
        Assert.Equal(TimeSpan.FromSeconds(10), switched.Standby);
        Assert.Equal(TimeSpan.Zero, switched.Current);
        Assert.Equal(2, switched.Today.Length);

        clock.Advance(TimeSpan.FromSeconds(3));
        tracker.SetActive(false);
        clock.Advance(TimeSpan.FromSeconds(2));
        var standby = tracker.Read();
        Assert.Equal(TimeSpan.FromSeconds(15), standby.Standby);
        Assert.Equal(TimeSpan.FromSeconds(5), standby.Current);
        Assert.Equal(3, standby.Today.Length);
        Assert.Equal(new UsageSpan(Local(2026, 1, 2, 9, 0, 20), Local(2026, 1, 2, 9, 0, 25), false), standby.Today[2]);
    }

    [Fact]
    public void SuspendAndResumeExcludeGapFromTotalsCurrentAndTimeline()
    {
        using var temp = new TempDir();
        var clock = Clock(UtcStart);
        using var tracker = new UsageTracker(temp.File, clock);

        clock.Advance(TimeSpan.FromSeconds(10));
        tracker.SetActive(true);
        clock.Advance(TimeSpan.FromSeconds(5));
        tracker.Suspend();
        tracker.Suspend();
        clock.Advance(TimeSpan.FromMinutes(1));
        var paused = tracker.Read();
        Assert.Equal(TimeSpan.FromSeconds(5), paused.Active);
        Assert.Equal(TimeSpan.FromSeconds(10), paused.Standby);
        Assert.Equal(TimeSpan.FromSeconds(5), paused.Current);
        Assert.Equal(2, paused.Today.Length);

        tracker.Resume();
        tracker.Resume();
        clock.Advance(TimeSpan.FromSeconds(5));
        var resumed = tracker.Read();
        Assert.Equal(TimeSpan.FromSeconds(10), resumed.Active);
        Assert.Equal(TimeSpan.FromSeconds(10), resumed.Standby);
        Assert.Equal(TimeSpan.FromSeconds(10), resumed.Current);
        Assert.Equal(new[]
        {
            new UsageSpan(Local(2026, 1, 2, 9, 0, 0), Local(2026, 1, 2, 9, 0, 10), false),
            new UsageSpan(Local(2026, 1, 2, 9, 0, 10), Local(2026, 1, 2, 9, 0, 15), true),
            new UsageSpan(Local(2026, 1, 2, 9, 1, 15), Local(2026, 1, 2, 9, 1, 20), true)
        }, resumed.Today);
    }

    [Fact]
    public void MidnightRolloverClipsTodayButKeepsLifetimeAndCurrent()
    {
        using var temp = new TempDir();
        var clock = Clock(new DateTimeOffset(2026, 1, 2, 15, 50, 0, TimeSpan.Zero));
        using var tracker = new UsageTracker(temp.File, clock);

        clock.Advance(TimeSpan.FromMinutes(5));
        tracker.SetActive(true);
        clock.Advance(TimeSpan.FromMinutes(10));
        var view = tracker.Read();
        Assert.Equal(TimeSpan.FromMinutes(10), view.Active);
        Assert.Equal(TimeSpan.FromMinutes(5), view.Standby);
        Assert.Equal(TimeSpan.FromMinutes(10), view.Current);
        Assert.Equal(new[]
        {
            new UsageSpan(Local(2026, 1, 3, 0, 0, 0), Local(2026, 1, 3, 0, 5, 0), true)
        }, view.Today);

        clock.Advance(TimeSpan.FromMinutes(5));
        var later = tracker.Read();
        Assert.Equal(TimeSpan.FromMinutes(15), later.Active);
        Assert.Equal(TimeSpan.FromMinutes(15), later.Current);
        Assert.Equal(new[]
        {
            new UsageSpan(Local(2026, 1, 3, 0, 0, 0), Local(2026, 1, 3, 0, 10, 0), true)
        }, later.Today);
    }

    [Fact]
    public void CheckpointPersistsAggregatesAndTodayWithoutOfflineGap()
    {
        using var temp = new TempDir();
        var clock = Clock(UtcStart);
        using var first = new UsageTracker(temp.File, clock);

        clock.Advance(TimeSpan.FromSeconds(10));
        first.SetActive(true);
        clock.Advance(TimeSpan.FromSeconds(5));
        first.Checkpoint();
        Assert.True(File.Exists(temp.File));
        Assert.False(File.Exists(temp.File + ".tmp"));
        using (var document = JsonDocument.Parse(File.ReadAllBytes(temp.File)))
        {
            var properties = document.RootElement.EnumerateObject().Select(property => property.Name).ToArray();
            Assert.Equal(new[] { "ActiveTicks", "StandbyTicks", "Today", "Spans" }, properties);
        }

        var copy = Path.Combine(temp.Path, "copy.json");
        File.Copy(temp.File, copy);
        clock.Advance(TimeSpan.FromMinutes(15));
        var later = Clock(new DateTimeOffset(2026, 1, 2, 1, 20, 0, TimeSpan.Zero));
        using var second = new UsageTracker(copy, later);

        var loaded = second.Read();
        Assert.Equal(TimeSpan.FromSeconds(5), loaded.Active);
        Assert.Equal(TimeSpan.FromSeconds(10), loaded.Standby);
        Assert.Equal(TimeSpan.Zero, loaded.Current);
        Assert.Equal(new[]
        {
            new UsageSpan(Local(2026, 1, 2, 9, 0, 0), Local(2026, 1, 2, 9, 0, 10), false),
            new UsageSpan(Local(2026, 1, 2, 9, 0, 10), Local(2026, 1, 2, 9, 0, 15), true)
        }, loaded.Today);

        later.Advance(TimeSpan.FromSeconds(5));
        var resumed = second.Read();
        Assert.Equal(TimeSpan.FromSeconds(5), resumed.Active);
        Assert.Equal(TimeSpan.FromSeconds(15), resumed.Standby);
        Assert.Equal(TimeSpan.FromSeconds(5), resumed.Current);
        Assert.Equal(3, resumed.Today.Length);
        Assert.Equal(new UsageSpan(Local(2026, 1, 2, 9, 20, 0), Local(2026, 1, 2, 9, 20, 5), false), resumed.Today[2]);
    }

    [Fact]
    public void DiscardsPersistedTodaySpansOnNewLocalDay()
    {
        using var temp = new TempDir();
        var day1 = Clock(UtcStart);
        using (var first = new UsageTracker(temp.File, day1))
        {
            day1.Advance(TimeSpan.FromMinutes(2));
            first.Checkpoint();
        }

        var day2 = Clock(new DateTimeOffset(2026, 1, 3, 1, 0, 0, TimeSpan.Zero));
        using var second = new UsageTracker(temp.File, day2);
        var loaded = second.Read();
        Assert.Equal(TimeSpan.FromMinutes(2), loaded.Standby);
        Assert.Equal(TimeSpan.Zero, loaded.Active);
        Assert.Empty(loaded.Today);

        day2.Advance(TimeSpan.FromMinutes(1));
        var next = second.Read();
        Assert.Equal(TimeSpan.FromMinutes(3), next.Standby);
        Assert.Equal(new[]
        {
            new UsageSpan(Local(2026, 1, 3, 9, 0, 0), Local(2026, 1, 3, 9, 1, 0), false)
        }, next.Today);
    }

    [Fact]
    public void CorruptStorageFallsBackAndIoFailureDoesNotThrow()
    {
        using var temp = new TempDir();
        File.WriteAllText(temp.File, "{ not valid json");
        var clock = Clock(UtcStart);
        using var corrupt = new UsageTracker(temp.File, clock);
        clock.Advance(TimeSpan.FromSeconds(5));
        var view = corrupt.Read();
        Assert.Equal(TimeSpan.FromSeconds(5), view.Standby);
        Assert.Equal(TimeSpan.Zero, view.Active);
        corrupt.Checkpoint();

        var blocker = Path.Combine(temp.Path, "blocker");
        File.WriteAllText(blocker, "x");
        var blockedFile = Path.Combine(blocker, "usage.json");
        var blockedClock = Clock(UtcStart);
        var blocked = new UsageTracker(blockedFile, blockedClock);
        blockedClock.Advance(TimeSpan.FromSeconds(4));
        blocked.SetActive(true);
        blockedClock.Advance(TimeSpan.FromSeconds(3));
        blocked.Checkpoint();
        blocked.Suspend();
        blocked.Resume();
        blocked.Dispose();
        var blockedView = blocked.Read();
        Assert.Equal(TimeSpan.FromSeconds(3), blockedView.Active);
        Assert.Equal(TimeSpan.FromSeconds(4), blockedView.Standby);
        Assert.Equal(TimeSpan.FromSeconds(3), blockedView.Current);
        Assert.False(Directory.Exists(blockedFile));
    }

    [Fact]
    public void DisposeStopsCountingAndIsIdempotent()
    {
        using var temp = new TempDir();
        var clock = Clock(UtcStart);
        var tracker = new UsageTracker(temp.File, clock);
        clock.Advance(TimeSpan.FromSeconds(10));
        tracker.SetActive(true);
        clock.Advance(TimeSpan.FromSeconds(5));
        tracker.Dispose();

        clock.Advance(TimeSpan.FromMinutes(5));
        tracker.Dispose();
        tracker.SetActive(false);
        tracker.Suspend();
        tracker.Resume();
        tracker.Checkpoint();
        var view = tracker.Read();
        Assert.Equal(TimeSpan.FromSeconds(5), view.Active);
        Assert.Equal(TimeSpan.FromSeconds(10), view.Standby);
        Assert.Equal(TimeSpan.FromSeconds(5), view.Current);
        Assert.Equal(2, view.Today.Length);
        Assert.Equal(Local(2026, 1, 2, 9, 0, 15), view.Today[1].End);
    }

    [Fact]
    public void BackwardClockStepDoesNotCreateOverlappingOrNegativeSpans()
    {
        using var temp = new TempDir();
        var clock = Clock(UtcStart);
        using var tracker = new UsageTracker(temp.File, clock);

        clock.Advance(TimeSpan.FromSeconds(10));
        tracker.SetActive(true);
        clock.Advance(TimeSpan.FromSeconds(10));
        tracker.SetActive(false);
        clock.AdjustTime(clock.GetUtcNow().AddSeconds(-15));
        tracker.SetActive(true);
        clock.Advance(TimeSpan.FromSeconds(20));

        var view = tracker.Read();
        Assert.Equal(3, view.Today.Length);
        for (int i = 0; i < view.Today.Length; i++)
        {
            Assert.True(view.Today[i].End >= view.Today[i].Start);
            if (i > 0) Assert.True(view.Today[i].Start >= view.Today[i - 1].End);
        }
        Assert.Equal(Local(2026, 1, 2, 9, 0, 20), view.Today[2].Start);
    }

    private static FakeTimeProvider Clock(DateTimeOffset utc)
    {
        var clock = new FakeTimeProvider(utc);
        clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("HootoTest+8", TimeSpan.FromHours(8), "HootoTest+8", "HootoTest+8"));
        return clock;
    }

    private static DateTime Local(int year, int month, int day, int hour, int minute, int second) =>
        new(year, month, day, hour, minute, second, DateTimeKind.Local);

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Hooto.Tests", Guid.NewGuid().ToString("N"));
        public string File => System.IO.Path.Combine(Path, "usage.json");

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}

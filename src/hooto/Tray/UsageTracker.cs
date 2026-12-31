using System.Security;
using System.Text.Json;

namespace Hooto.Tray;

internal sealed class UsageTracker : IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string file;
    private readonly TimeProvider clock;
    private readonly object gate = new();
    private readonly List<UsageSpan> today = [];
    private DateOnly todayDate;
    private TimeSpan activeTotal;
    private TimeSpan standbyTotal;
    private TimeSpan current;
    private bool active;
    private bool running = true;
    private bool disposed;
    private DateTimeOffset lastUtc;
    private DateTime lastLocal;
    private DateTime? openStart;

    public UsageTracker(string file, TimeProvider? clock = null)
    {
        this.file = file;
        this.clock = clock ?? TimeProvider.System;
        var now = Now();
        todayDate = DateOnly.FromDateTime(now.Local);
        lastUtc = now.Utc;
        lastLocal = now.Local;
        openStart = now.Local;
        var saved = Load();
        if (saved is null) return;
        activeTotal = TimeSpan.FromTicks(saved.ActiveTicks);
        standbyTotal = TimeSpan.FromTicks(saved.StandbyTicks);
        if (saved.Today == todayDate && saved.Spans is { Length: > 0 })
            LoadSpans(saved.Spans);
    }

    public void SetActive(bool value)
    {
        lock (gate)
        {
            if (disposed) return;
            var now = Now();
            Advance(now.Utc, now.Local);
            if (value == active) return;
            if (running) CloseOpen(now.Local);
            active = value;
            current = TimeSpan.Zero;
            if (running) openStart = now.Local;
            Save(View(now.Local));
        }
    }

    public UsageView Read()
    {
        lock (gate)
        {
            if (disposed) return View(lastLocal);
            var now = Now();
            Advance(now.Utc, now.Local);
            return View(now.Local);
        }
    }

    public void Checkpoint()
    {
        lock (gate)
        {
            if (disposed) return;
            var now = Now();
            Advance(now.Utc, now.Local);
            Save(View(now.Local));
        }
    }

    public void Suspend()
    {
        lock (gate)
        {
            if (disposed) return;
            var now = Now();
            Advance(now.Utc, now.Local);
            if (!running) return;
            CloseOpen(now.Local);
            running = false;
            Save(View(now.Local));
        }
    }

    public void Resume()
    {
        lock (gate)
        {
            if (disposed) return;
            var now = Now();
            Advance(now.Utc, now.Local);
            if (running) return;
            running = true;
            openStart = now.Local;
            Save(View(now.Local));
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            try
            {
                var now = Now();
                Advance(now.Utc, now.Local);
                if (running)
                {
                    CloseOpen(now.Local);
                    running = false;
                }
                Save(View(now.Local));
            }
            finally
            {
                disposed = true;
            }
        }
    }

    private (DateTimeOffset Utc, DateTime Local) Now()
    {
        var utc = clock.GetUtcNow();
        var local = TimeZoneInfo.ConvertTime(utc, clock.LocalTimeZone).DateTime;
        return (utc, DateTime.SpecifyKind(local, DateTimeKind.Local));
    }

    private void Advance(DateTimeOffset nowUtc, DateTime localNow)
    {
        var elapsed = nowUtc - lastUtc;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        if (running && elapsed > TimeSpan.Zero)
        {
            if (active) activeTotal += elapsed;
            else standbyTotal += elapsed;
            current += elapsed;
        }
        var date = DateOnly.FromDateTime(localNow);
        if (date != todayDate)
        {
            today.Clear();
            todayDate = date;
            if (running)
                openStart = elapsed > TimeSpan.Zero && localNow.Date > lastLocal.Date ? localNow.Date : localNow;
        }
        else if (running && openStart is { } open && localNow < open)
        {
            openStart = localNow;
        }
        if (running && openStart is null) openStart = localNow;
        lastUtc = nowUtc;
        lastLocal = localNow;
    }

    private void CloseOpen(DateTime localNow)
    {
        if (openStart is not { } open) return;
        var start = ClampStart(open);
        if (localNow > start && DateOnly.FromDateTime(start) == todayDate)
            today.Add(new UsageSpan(start, localNow, active));
        openStart = null;
    }

    private UsageView View(DateTime localNow)
    {
        UsageSpan[] spans;
        if (running && openStart is { } open && localNow > ClampStart(open) && DateOnly.FromDateTime(ClampStart(open)) == todayDate)
        {
            var start = ClampStart(open);
            spans = new UsageSpan[today.Count + 1];
            today.CopyTo(spans);
            spans[^1] = new UsageSpan(start, localNow, active);
        }
        else
        {
            spans = today.ToArray();
        }
        return new UsageView(activeTotal, standbyTotal, current, spans);
    }

    private DateTime ClampStart(DateTime start) =>
        today.Count > 0 && start < today[^1].End ? today[^1].End : start;

    private void LoadSpans(StoredSpan?[] spans)
    {
        var loaded = new List<UsageSpan>();
        foreach (var span in spans)
        {
            if (span is null || span.StartTicks < 0 || span.EndTicks <= span.StartTicks) continue;
            if (span.StartTicks > DateTime.MaxValue.Ticks || span.EndTicks > DateTime.MaxValue.Ticks) continue;
            var start = new DateTime(span.StartTicks, DateTimeKind.Local);
            var end = new DateTime(span.EndTicks, DateTimeKind.Local);
            if (DateOnly.FromDateTime(start) != todayDate || DateOnly.FromDateTime(end) != todayDate) continue;
            loaded.Add(new UsageSpan(start, end, span.Active));
        }
        loaded.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        today.AddRange(loaded);
    }

    private StoredUsage? Load()
    {
        try
        {
            if (!File.Exists(file)) return null;
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length == 0) return null;
            var saved = JsonSerializer.Deserialize<StoredUsage>(bytes, Json);
            if (saved is null || saved.ActiveTicks < 0 || saved.StandbyTicks < 0) return null;
            return saved;
        }
        catch (Exception e) when (IsIoFailure(e))
        {
            return null;
        }
    }

    private void Save(UsageView view)
    {
        string? temp = null;
        try
        {
            var stored = new StoredUsage
            {
                ActiveTicks = view.Active.Ticks,
                StandbyTicks = view.Standby.Ticks,
                Today = todayDate,
                Spans = view.Today.Select(static span => new StoredSpan
                {
                    StartTicks = span.Start.Ticks,
                    EndTicks = span.End.Ticks,
                    Active = span.Active
                }).ToArray()
            };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(stored, Json);
            var directory = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            temp = file + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, file, overwrite: true);
            temp = null;
        }
        catch (Exception e) when (IsIoFailure(e))
        {
        }
        finally
        {
            if (temp is not null) TryDelete(temp);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (IsIoFailure(e))
        {
        }
    }

    private static bool IsIoFailure(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException or JsonException;

    private sealed class StoredUsage
    {
        public long ActiveTicks { get; set; }
        public long StandbyTicks { get; set; }
        public DateOnly Today { get; set; }
        public StoredSpan?[]? Spans { get; set; }
    }

    private sealed class StoredSpan
    {
        public long StartTicks { get; set; }
        public long EndTicks { get; set; }
        public bool Active { get; set; }
    }
}

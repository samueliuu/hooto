using System.Diagnostics;
using Hooto.Settings;

namespace Hooto.Lighting;

// The tray publishes intent only. Native surfaces and graphics resources belong
// to one STA, so Present and driver initialization cannot hold up the hotkeys.
internal sealed class GlowHost(Func<double> readLevel) : IDisposable
{
    private readonly object gate = new();
    private Thread? worker;
    private Pace? pace;
    private long session;
    private double animationOrigin = -1;
    private GlowOptions options = new(Enabled: false);
    private bool visible, disposed;

    internal void Update(bool automatic, bool shown, GlowOptions value)
    {
        lock (gate)
        {
            if (disposed) return;
            long previous = session;
            if (!automatic) { session = 0; animationOrigin = -1; }
            else if (session == 0) { session = Stopwatch.GetTimestamp(); animationOrigin = -1; }
            bool show = automatic && value.Enabled && shown;
            bool changed = previous != session || visible != show || options != value;
            options = value;
            visible = show;
            if (value.Enabled && worker == null)
            {
                worker = new Thread(Run) { IsBackground = true, Name = "hooto glow" };
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
            }
            if (changed)
            {
                Monitor.Pulse(gate);
                pace?.Interrupt();
            }
        }
    }

    private void Run()
    {
        using var wave = new WaveOutput(Glass.Create, screen => new SoftwareWave(screen));
        long lastSession = 0;
        Rectangle bounds = default;
        while (true)
        {
            bool enabled;
            long start;
            lock (gate)
            {
                if (disposed) return;
                enabled = options.Enabled;
                start = session;
            }
            if (!enabled)
            {
                wave.Release();
                bounds = default;
                lock (gate)
                {
                    while (!options.Enabled && !disposed) Monitor.Wait(gate);
                    if (disposed) return;
                }
                continue;
            }

            try
            {
                // Warm up while idle, but don't restart a failed device on a manual pause.
                var screen = Screen.PrimaryScreen!.Bounds;
                if (start == 0 || start != lastSession || screen != bounds)
                    wave.Prepare(bounds = screen);
                lock (gate)
                {
                    while (!visible && !disposed && options.Enabled && session == start) Monitor.Wait(gate);
                    if (disposed) return;
                    if (!options.Enabled || !visible || (start != 0 && session != start)) continue;
                    lastSession = start = session;
                }
                screen = Screen.PrimaryScreen!.Bounds;
                if (screen != bounds) wave.Prepare(bounds = screen);
                Render(start, screen, wave);
            }
            catch (Exception error)
            {
                // A broken display must never end a dictation or cause a busy retry.
                wave.Release();
                Trace.TraceWarning("Glow unavailable: {0}", error.Message);
                lock (gate)
                    while (!disposed && options.Enabled && session == start) Monitor.Wait(gate);
            }
            finally { wave.Hide(); }
        }
    }

    private bool Current(long start, out GlowOptions value)
    {
        lock (gate)
        {
            value = options;
            return !disposed && visible && session == start;
        }
    }

    private void Render(long start, Rectangle screen, WaveOutput wave)
    {
        using var lamp = new Beacon(screen);
        using var timer = new Pace();
        double origin;
        lock (gate)
        {
            if (session != start || !visible || disposed) return;
            pace = timer;
            if (animationOrigin < 0) animationOrigin = Stopwatch.GetElapsedTime(start).TotalSeconds;
            origin = animationOrigin;
        }
        try
        {
            double last = 0, next = 0, level = 0;
            int tint = -1;
            while (true)
            {
                Application.DoEvents();
                double t = Stopwatch.GetElapsedTime(start).TotalSeconds - origin;
                if (!Current(start, out _)) return;
                if (!timer.Due(next - t)) continue;
                t = Stopwatch.GetElapsedTime(start).TotalSeconds - origin;
                if (!Current(start, out var value)) return;
                double target = readLevel();
                level += (target - level) * (1 - Math.Exp(-(t - last) / (target > level ? .042 : .21)));
                last = t;
                if (value.Rgb != tint) lamp.Tint(tint = value.Rgb);

                var motion = GlowMotion.At(t, value.Style, level);
                wave.Draw(motion, tint);
                if (!Current(start, out _)) return;
                wave.Show();
                lamp.Set(motion.Lamp, t, motion.TopPulse);
                double step = 1.0 / wave.FrameRate;
                next += step;
                if (next <= t) next = t + step;
            }
        }
        finally
        {
            lock (gate) pace = null;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Monitor.Pulse(gate);
            pace?.Interrupt();
        }
        worker?.Join(500);
    }
}

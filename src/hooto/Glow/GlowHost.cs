using System.Diagnostics;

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
    private int color;
    private bool visible, enabled, disposed;

    internal void Update(bool automatic, bool enabled, bool shown, int rgb)
    {
        lock (gate)
        {
            if (disposed) return;
            if (!automatic) { session = 0; animationOrigin = -1; }
            else if (session == 0) { session = Stopwatch.GetTimestamp(); animationOrigin = -1; }
            bool show = automatic && enabled && shown;
            bool changed = visible != show || color != rgb || this.enabled != enabled;
            color = rgb;
            visible = show;
            this.enabled = enabled;
            if (enabled && worker == null)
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
        Glow? gpu = null;
        Glass? glass = null;
        try
        {
            while (true)
            {
                bool feature;
                lock (gate) { if (disposed) return; feature = enabled; }
                if (!feature)
                {
                    glass?.Dispose(); glass = null;
                    gpu?.Dispose(); gpu = null;
                    lock (gate)
                    {
                        while (!enabled && !disposed) Monitor.Wait(gate);
                        if (disposed) return;
                    }
                    continue;
                }
                Prepare(ref gpu, ref glass);
                long start;
                lock (gate)
                {
                    while (!visible && !disposed && enabled) Monitor.Wait(gate);
                    if (disposed) return;
                    if (!enabled) continue;
                    start = session;
                }
                try { Render(start, ref gpu, ref glass); }
                catch (Exception error)
                {
                    // A broken display must never end a dictation or cause a busy retry.
                    Trace.TraceWarning("Glow unavailable: {0}", error.Message);
                    lock (gate)
                        while (!disposed && visible && enabled && session == start) Monitor.Wait(gate);
                }
                finally
                {
                    // A failed or interrupted session must never leave the surface visible.
                    if (glass is { Visible: true }) glass.Hide();
                }
            }
        }
        finally
        {
            glass?.Dispose();
            gpu?.Dispose();
        }
    }

    private bool Current(long start, out int rgb)
    {
        lock (gate)
        {
            rgb = color;
            return !disposed && visible && session == start;
        }
    }

    // Build the full-screen surface while idle so the entrance can start on the
    // first frame after the hotkey instead of waiting for driver and shader setup.
    private static void Prepare(ref Glow? gpu, ref Glass? glass)
    {
        var bounds = Screen.PrimaryScreen!.Bounds;
        if (gpu != null && glass != null && glass.Bounds == bounds) return;
        glass?.Dispose(); glass = null;
        gpu?.Dispose(); gpu = null;
        try
        {
            var form = new Glass(bounds);
            var renderer = new Glow();
            try
            {
                if (!Native.SetLayeredWindowAttributes(form.Handle, 0, 255, 2))
                    throw new System.ComponentModel.Win32Exception();
                renderer.Start(form.Handle, form.Width, form.Height);
            }
            catch
            {
                renderer.Dispose();
                form.Dispose();
                throw;
            }
            gpu = renderer;
            glass = form;
        }
        catch (Exception error)
        {
            Trace.TraceWarning("Using top light only: {0}", error.Message);
        }
    }

    private void Render(long start, ref Glow? gpu, ref Glass? glass)
    {
        if (gpu != null && glass != null && glass.Bounds != Screen.PrimaryScreen!.Bounds)
            Prepare(ref gpu, ref glass);
        using var lamp = new Beacon(Screen.PrimaryScreen!.Bounds);
        using var pace = new Pace();
        lock (gate) { this.pace = pace; }
        try
        {
            double origin, last = 0, next = 0, level = 0;
            lock (gate)
            {
                if (animationOrigin < 0) animationOrigin = Stopwatch.GetElapsedTime(start).TotalSeconds;
                origin = animationOrigin;
            }
            int tint = -1;
            bool Frame(out double t)
            {
                int rgb;
                while (true)
                {
                    Application.DoEvents();
                    t = Stopwatch.GetElapsedTime(start).TotalSeconds - origin;
                    if (!Current(start, out rgb)) return false;
                    if (!pace.Due(next - t)) continue;
                    t = Stopwatch.GetElapsedTime(start).TotalSeconds - origin;
                    if (!Current(start, out rgb)) return false;
                    next += 1.0 / 60;
                    if (next <= t) next = t + 1.0 / 60;
                    double target = readLevel();
                    level += (target - level) * (1 - Math.Exp(-(t - last) / (target > level ? .042 : .21)));
                    last = t;
                    if (rgb != tint) lamp.Tint(tint = rgb);
                    return true;
                }
            }

            // The surface was prepared on this thread before the session began, so
            // the entrance starts on the first frame; keep the clock guard in case a
            // session arrives while preparation is still finishing.
            if (gpu != null && glass != null && Stopwatch.GetElapsedTime(start).TotalSeconds - origin < GlowFrame.SteadySeconds)
            {
                bool failed = false, steady = false;
                try
                {
                    int previous = -1;
                    while (Frame(out double t))
                    {
                        if (t >= GlowFrame.SteadySeconds) { steady = true; break; }
                        if (previous != tint) gpu.Style(previous = tint);
                        gpu.Draw(t);
                        if (!glass.Visible && Current(start, out _)) glass.Show();
                        lamp.Set(GlowFrame.LampBlend(t), t, level);
                    }
                }
                catch (Exception error)
                {
                    failed = true;
                    Trace.TraceWarning("Using top light only: {0}", error.Message);
                }
                finally
                {
                    if (failed || steady)
                    {
                        // Release the full-screen composition surface once the top light takes over.
                        glass.Hide(); glass.Dispose(); glass = null;
                        gpu.Dispose(); gpu = null;
                    }
                    else if (glass.Visible)
                    {
                        // Hide immediately; keep the prepared surface for the next dictation.
                        glass.Hide();
                    }
                }
            }
            if (gpu != null && glass != null && Stopwatch.GetElapsedTime(start).TotalSeconds - origin >= GlowFrame.SteadySeconds)
            {
                glass.Hide(); glass.Dispose(); glass = null;
                gpu.Dispose(); gpu = null;
            }
            while (Frame(out double time))
            {
                // A session hidden before the handoff and shown again goes back
                // through the entrance branch with the same animation clock.
                if (gpu != null && glass != null) break;
                lamp.Set(1, time, level);
            }
        }
        finally
        {
            lock (gate) { if (ReferenceEquals(this.pace, pace)) this.pace = null; }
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

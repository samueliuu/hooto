using System.Diagnostics;

namespace Hooto.Lighting;

internal interface IWaveSurface : IDisposable
{
    bool Visible { get; }
    void Draw(GlowMotion motion, int rgb);
    void Show();
    void Hide();
}

// Frame rate follows the available hardware, even after the wave surface is released.
internal sealed class WaveOutput(Func<Rectangle, IWaveSurface> hardware,
    Func<Rectangle, IWaveSurface> software) : IDisposable
{
    private IWaveSurface? surface;
    private Rectangle bounds;
    private bool fallback;

    public int FrameRate => fallback ? 30 : 60;

    public void Prepare(Rectangle screen)
    {
        if (screen == bounds && surface != null && !fallback) return;
        Release();
        bounds = screen;
        fallback = false;
        try { surface = hardware(bounds); }
        catch (Exception error) { FallBack(error); }
    }

    public void Draw(GlowMotion motion, int rgb)
    {
        if (motion.Lamp >= 1)
        {
            Release();
            return;
        }
        if (!fallback)
        {
            try
            {
                surface ??= hardware(bounds);
                surface.Draw(motion, rgb);
                return;
            }
            catch (Exception error) { FallBack(error); }
        }
        surface ??= software(bounds);
        surface.Draw(motion, rgb);
    }

    private void FallBack(Exception error)
    {
        Trace.TraceWarning("Using software glow: {0}", error.Message);
        fallback = true;
        Release();
    }

    public void Show()
    {
        if (surface is { Visible: false }) surface.Show();
    }

    public void Hide()
    {
        if (surface is { Visible: true }) surface.Hide();
    }

    public void Release()
    {
        var old = surface;
        surface = null;
        old?.Dispose();
    }

    public void Dispose() => Release();
}

using Hooto.Settings;

namespace Hooto.Lighting;

// One clock for both renderers. Only the shrinking style slows the edge gradients.
internal readonly record struct GlowMotion(double Seconds, double Travel, float Gather, float Narrow,
    float Lamp, float Voice)
{
    const double Settle = 15, Handoff = 25, Steady = 30;
    public static GlowMotion At(double seconds, GlowStyle style, double level = 0)
    {
        float voice = (float)Math.Clamp(level, 0, 1) * Ramp((seconds - 1.15) / .5);
        if (style == GlowStyle.FullEdge)
            return new(seconds, seconds, 0, 0, 0, voice);

        double u = Math.Clamp((seconds - Settle) / (Handoff - Settle), 0, 1);
        double travel = Math.Min(seconds, Settle) + (Handoff - Settle) * (u - u * u * u + .5 * u * u * u * u);
        return new(seconds, travel, Ramp(u), Ramp((u - .45) / .55),
            Ramp((seconds - Handoff) / (Steady - Handoff)), voice);
    }

    public static float Ramp(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return (float)(x * x * (3 - 2 * x));
    }

    public double Entry => Math.Clamp(Seconds / 1.15, 0, 1);
    public float Front(double radius) => (float)((1 - Math.Pow(1 - Entry, 2.4)) * radius * .2);
    public float WaveAlpha => .74f * Ramp(Entry / .10) * (1 - Ramp((Entry - .58) / .42));
    public float EdgePulse => Voice * (1 - Gather);
    public float TopPulse => Voice * Gather;
    public float Boost => 1 + .2f * (1 - Ramp((Entry - .45) / .55)) + .22f * EdgePulse;
    public float HaloWidth => 26.5f * (1 + .45f * EdgePulse);
    public float CoreWidth => 8 * (1 + .32f * EdgePulse);
    public float TopDepth => (11 - 6.05f * Narrow) * (1 + .8f * TopPulse);
    public static double Radius(int w, int h) =>
        Math.Sqrt(Math.Pow(Math.Max(w * .36 - 140, 0), 2) + Math.Pow(h * 1.04, 2)) + 40.8;
}

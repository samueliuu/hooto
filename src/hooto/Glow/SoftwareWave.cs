namespace Hooto.Lighting;

// Independent of the GPU shader path and graphics driver. Use the same reduced canvas as
// the shader and only rasterize the edge strips once the entry has passed.
internal sealed class SoftwareWave : LayeredSurface, IWaveSurface
{
    readonly int[] canvas, row;
    readonly double radius;
    readonly int width, height;
    const int Border = 24;
    bool edgesOnly;

    public SoftwareWave(Rectangle screen) : base(screen, "hooto · software glow")
    {
        width = (screen.Width + 4) / 5;
        height = (screen.Height + 4) / 5;
        radius = GlowMotion.Radius(screen.Width, screen.Height);
        canvas = new int[width * height];
        row = new int[width];
    }

    public unsafe void Draw(GlowMotion motion, int rgb)
    {
        Rasterize(canvas, width, height, radius, motion, rgb);
        var output = new Span<int>((void*)Bits, place.Width * place.Height);
        bool strips = motion.Entry >= 1 && Math.Min(width, height) > 2 * Border;
        if (strips && !edgesOnly) output.Clear();
        edgesOnly = strips;
        Expand(output, place.Width, place.Height, strips);
        Present((int)Math.Round(255 * (1 - motion.Lamp)));
    }

    // Five screen pixels per sample. Interpolate vertically only once per column,
    // then expand the row horizontally without a full-size intermediate bitmap.
    void Expand(Span<int> output, int w, int h, bool strips)
    {
        const int margin = Border * 5;
        for (int y = 0; y < h; ++y)
        {
            int upper = Math.Max(0, (y - 2) / 5), lower = Math.Min(height - 1, (y + 3) / 5);
            int weight = (y + 3) % 5 * 51;
            for (int x = 0; x < width; ++x)
                row[x] = Blend(canvas[upper * width + x], canvas[lower * width + x], weight);

            bool sides = strips && y >= margin && y < h - margin;
            var line = output.Slice(y * w, w);
            for (int x = 0; x < w; ++x)
            {
                if (sides && x == margin) x = w - margin;
                int left = Math.Max(0, (x - 2) / 5), right = Math.Min(width - 1, (x + 3) / 5);
                line[x] = Blend(row[left], row[right], (x + 3) % 5 * 51);
            }
        }
    }

    // Blend the red/blue and alpha/green pairs of a premultiplied pixel.
    static int Blend(int a, int b, int weight)
    {
        if (a == b) return a;
        const int mask = 0x00ff00ff;
        int rb = (a & mask) * (256 - weight) + (b & mask) * weight;
        int ag = ((a >>> 8) & mask) * (256 - weight) + ((b >>> 8) & mask) * weight;
        return (rb >>> 8 & mask) | (ag & ~mask);
    }

    internal static void Rasterize(Span<int> pixels, int w, int h, double radius, GlowMotion m, int rgb)
    {
        pixels.Clear();
        float front = m.Front(radius), amplitude = m.WaveAlpha, boost = m.Boost;
        float haloWidth = m.HaloWidth / 2, coreWidth = m.CoreWidth / 2;
        float spread = 1.6f - 1.398f * m.Narrow;
        float topDepth = m.TopDepth;
        bool entering = m.Entry < 1;
        for (int y = 0; y < h; ++y)
        {
            float py = y + .5f, edgeY = Math.Min(py, h - py);
            float halo = Flow((py + m.Travel * 60) / h) * boost;
            float core = Flow((py - m.Travel * 80) / h) * boost;
            float settle = GlowMotion.Ramp(m.Gather * 1.55 - .55 * (1 - py / h));
            float top = .56f * (1 - GlowMotion.Ramp(py / topDepth));
            for (int x = 0; x < w; ++x)
            {
                if (!entering && edgeY > Border && x == Border && w > 2 * Border)
                    x = w - Border;
                float px = x + .5f, edgeX = Math.Min(px, w - px);
                float a = halo * Ring(edgeX, edgeY, 19.8f, haloWidth);
                float b = core * Ring(edgeX, edgeY, 4.2f, coreWidth);
                float alpha = b + a * (1 - b);
                float white = 0;
                if (entering)
                {
                    // The same flattened expanding front and two travelling ripples as Entrance.hlsl.
                    float dx = px - w * .5f, dy = py - h * 1.04f;
                    float vx = Math.Max(Math.Abs(dx) * .72f - 28, 0);
                    float len = MathF.Sqrt(vx * vx + dy * dy);
                    float slope = MathF.Sqrt(.72f * .72f * vx * vx + dy * dy) / len;
                    float time = (float)m.Seconds;
                    float bend = .6f * MathF.Sin(dx * .031f + time * 1.3f)
                        + .4f * MathF.Sin(dx * .0655f - time * 1.7f + 1.9f);
                    float d = (len - front) / slope + 2.8f * bend;
                    alpha *= 1 - GlowMotion.Ramp((d + 4.76f) / 8.16f);
                    float band = amplitude * (.55f + .45f * a) *
                        (d >= 0 ? 1 - GlowMotion.Ramp(d / 6.8f) : MathF.Pow(Math.Max(0, 1 + d / 24), 2.2f));
                    white = band * (.3f + .4f * MathF.Exp(-d * d / 16));
                    alpha = band + alpha * (1 - band);
                }
                if (top > 0 || settle > 0)
                {
                    float taper = 1 - GlowMotion.Ramp((Math.Abs(2 * px / w - 1) / spread - .42f) / .58f);
                    alpha += (top * taper - alpha) * settle;
                }
                pixels[y * w + x] = Pixel(rgb, alpha, white);
            }
        }
    }

    static float Ring(float x, float y, float radius, float halfWidth)
    {
        float d = Math.Min(x, y);
        if (x < radius && y < radius)
            d = radius - MathF.Sqrt((radius - x) * (radius - x) + (radius - y) * (radius - y));
        return 1 - GlowMotion.Ramp(Math.Abs(d) / halfWidth);
    }

    static float Flow(double phase) => .8f * (float)GlowMotion.Ramp(2 * Math.Abs(phase - Math.Floor(phase) - .5));

    static int Pixel(int rgb, float a, float white)
    {
        int Channel(int c) => (int)(c * a + (255 - c) * white + .5f);
        return ((int)(255 * a + .5f) << 24) | (Channel(rgb >> 16) << 16)
            | (Channel(rgb >> 8 & 255) << 8) | Channel(rgb & 255);
    }
}

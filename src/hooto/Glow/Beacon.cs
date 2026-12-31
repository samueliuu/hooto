namespace Hooto.Lighting;

sealed unsafe class Beacon : LayeredSurface
{
    int previous = -1, oldShape = -1;
    readonly int[] fog = new int[4097], rim = new int[4097], squares;
    readonly int screenH;
    int painted;

    public Beacon(Rectangle screen) : base(Area(screen), "hooto · breath")
    {
        screenH = screen.Height;
        squares = new int[place.Width / 2];
    }

    static Rectangle Area(Rectangle screen)
    {
        int w = (int)(screen.Width * .66) & ~1;
        return new Rectangle(screen.Left + (screen.Width - w) / 2, screen.Top, w, (int)Math.Ceiling(screen.Height * .15));
    }
    public void Tint(int rgb)
    {
        previous = oldShape = -1;
        for (int i = 0; i <= 4096; i++)
        {
            double r = 1 - i / 4096.0;
            int Pixel(double a, double white)
            {
                int C(int shift)
                {
                    double core = ((rgb >> shift) & 255) * (1 - white) + 255 * white;
                    return (int)Math.Round(a * core);
                }
                return ((int)Math.Round(a * 255) << 24) | (C(16) << 16) | (C(8) << 8) | C(0);
            }
            double alpha = .69 * r * r;
            fog[i] = Pixel(alpha, .045 * r * r);
            rim[i] = Pixel(.31 * r * r, .63 * r * r * r);
        }
    }
    // A fixed top highlight and one feathered arc. Scale the arc vertically with voice.
    void PaintArc(double depth, double spread)
    {
        int w = place.Width, half = w / 2;
        int rows = Math.Min(place.Height, (int)Math.Ceiling(depth));
        var dst = (int*)Bits;
        if (rows < painted) new Span<int>(dst + rows * w, (painted - rows) * w).Clear();
        painted = rows;
        for (int x = 0; x < half; x++)
        {
            double u = (x + .5) / (half * spread);
            squares[x] = (int)Math.Min(4096, 4096 * u * u);
        }
        for (int y = 0; y < rows; y++)
        {
            int v = (int)(4096 * Math.Pow(y / depth, 1.65));
            var center = dst + y * w + half;
            for (int x = 0; x < half; x++)
            {
                int index = Math.Min(4096, squares[x] + v);
                center[-x - 1] = center[x] = fog[index];
            }
            if (y < 7)
            {
                for (int x = 0; x < half; x++)
                {
                    int index = Math.Min(4096, squares[x] * 2 + y * y * 92);
                    center[-x - 1] = center[x] += rim[index];
                }
            }
        }
    }
    static double Breath(double time)
    {
        // The tails settle near the dim baseline before the next swell.
        const double period = 4.0, sigma = .60;
        double x = (time % period - period / 2) / sigma;
        return Math.Exp(-.5 * x * x);
    }
    public void Set(double opacity, double time = 0, double voice = 0)
    {
        double v = Math.Clamp(voice, 0, 1);
        double breath = Breath(time);
        double idle = .021 + .024 * breath;
        double depth = screenH * (idle + (.12 - idle) * v);
        double spread = (.75 + .12 * breath) * (1 - v) + v;
        double brightness = (.68 + .2 * breath) * (1 - v) + .97 * v;
        int alpha = (int)Math.Round(255 * Math.Clamp(opacity * brightness, 0, 1));
        int shape = (int)Math.Round(depth * 4) * 2048 + (int)(spread * 1800);
        if (alpha == 0) { if (Visible) Hide(); previous = 0; return; }
        if (alpha == previous && shape == oldShape) return;
        if (shape != oldShape) PaintArc(depth, spread);
        previous = alpha; oldShape = shape;
        Present(alpha);
        if (!Visible) Show();
    }
}

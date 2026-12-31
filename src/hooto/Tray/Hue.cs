using System.Drawing.Drawing2D;

// A uniformly sampled hue in OKLCH. Keep L fixed, fit chroma into the sRGB gamut.
namespace Hooto.Tray;

internal static class Hue
{
    const double Lightness = .61, Chroma = .15;
    public static int Draw(int current)
    {
        int next;
        do next = At(Random.Shared.NextDouble() * 360); while (next == current);
        return next;
    }
    public static int At(double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        static double Cube(double v) => v * v * v;
        static int Encode(double v) => (int)Math.Round(255 * (v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - .055));
        double lo = 0, hi = Chroma, c = Chroma;
        int rgb = 0;
        for (int i = 0; i < 16; i++)
        {
            double a = c * cos, b = c * sin;
            double l = Cube(Lightness + .3963377774 * a + .2158037573 * b);
            double m = Cube(Lightness - .1055613458 * a - .0638541728 * b);
            double s = Cube(Lightness - .0894841775 * a - 1.291485548 * b);
            double red = 4.0767416621 * l - 3.3077115913 * m + .2309699292 * s;
            double green = -1.2684380046 * l + 2.6097574011 * m - .3413193965 * s;
            double blue = -.0041960863 * l - .7034186147 * m + 1.707614701 * s;
            if (red is >= 0 and <= 1 && green is >= 0 and <= 1 && blue is >= 0 and <= 1)
            {
                rgb = (Encode(red) << 16) | (Encode(green) << 8) | Encode(blue);
                if (i == 0) break;
                lo = c;
            }
            else hi = c;
            c = (lo + hi) / 2;
        }
        return rgb;
    }
    public static Bitmap Ring()
    {
        const int size = 128;
        var bitmap = new Bitmap(size, size);
        var palette = Enumerable.Range(0, 720).Select(i => Color.FromArgb(unchecked((int)0xff000000) | At(i * .5))).ToArray();
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            double dx = x - 63.5, dy = y - 63.5;
            double r = Math.Sqrt(dx * dx + dy * dy);
            if (r >= 44 && r < 63) bitmap.SetPixel(x, y, palette[(int)((Math.Atan2(dy, dx) / Math.PI + 1) * 360) % 720]);
        }
        return bitmap;
    }
}

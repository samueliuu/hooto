using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Hooto.Lighting;

sealed unsafe class Beacon : Form
{
    [DllImport("user32", SetLastError = true)] static extern bool UpdateLayeredWindow(nint h, nint dc, ref Point dest, ref Size sz, nint src, ref Point from, uint key, ref uint blend, uint mode);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] static extern nint CreateDIBSection(nint dc, int* info, uint type, out nint bits, nint section, uint offset);
    readonly nint dc, image, old, bits;
    readonly Rectangle place;
    int previous = -1, oldShape = -1;
    readonly int[] fog = new int[4097], rim = new int[4097], squares;
    readonly int screenH;
    int painted;
    bool disposed;
    public Beacon(Rectangle screen)
    {
        int w = (int)(screen.Width * .66) & ~1;
        screenH = screen.Height; squares = new int[w / 2];
        place = new Rectangle(screen.Left + (screen.Width - w) / 2, screen.Top, w, (int)Math.Ceiling(screenH * .15));
        StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false; TopMost = true; FormBorderStyle = FormBorderStyle.None; Bounds = place;
        Text = "hooto · breath";
        dc = CreateCompatibleDC(0);
        int* header = stackalloc int[] { 40, w, -place.Height, 0x00200001, 0, 0, 0, 0, 0, 0, 0 };
        image = CreateDIBSection(dc, header, 0, out bits, 0, 0);
        if (dc == 0 || image == 0) { var error = new Win32Exception(); Dispose(); throw error; }
        old = SelectObject(dc, image);
    }
    protected override bool ShowWithoutActivation => true;
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) Native.RestoreTopmost(Handle);
    }
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x080800A0; return p; } }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = -1; return; }
        base.WndProc(ref m);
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
        var dst = (int*)bits;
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
        var dest = place.Location; var size = place.Size; var from = Point.Empty;
        uint blend = 0x01000000u | ((uint)alpha << 16);
        if (!UpdateLayeredWindow(Handle, 0, ref dest, ref size, dc, ref from, 0, ref blend, 2)) throw new Win32Exception();
        if (!Visible) Show();
    }
    protected override void Dispose(bool disposing)
    {
        if (!disposed) { disposed = true; SelectObject(dc, old); DeleteObject(image); DeleteDC(dc); }
        base.Dispose(disposing);
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Hooto.Tray;

internal enum FaceState { Off, On, Fault }

internal sealed class Face : IDisposable
{
    private const int Scale = 4;
    private const int Canvas = 64 * Scale;
    private const int Center = Canvas / 2;
    private const double LookSeg = 1.6;
    private const double LookMove = 0.42;
    private const double FrameStep = 0.08;
    private const double CycleSeconds = 38.4; // LCM of 12.8s gaze, 4.8s blink and 1.2s breath.
    private const int MaxCacheSize = 128;

    private static readonly (double X, double Y)[] LookDirs =
        [(0, 0), (-7.5, 0), (7.5, 0), (0, -4.5), (0, 4.5), (0, 0), (-6.5, 3), (6.5, -3)];

    private static readonly Brush HaloBrush = new SolidBrush(Color.FromArgb(96, 255, 86, 96));
    private static readonly Brush BodyBrush = new SolidBrush(Color.FromArgb(255, 230, 0, 18));
    private static readonly Brush OffBrush = new SolidBrush(Color.FromArgb(255, 0, 0, 0));
    private static readonly Brush FaultBrush = new SolidBrush(Color.FromArgb(255, 193, 7));
    private static readonly Brush EyeBrush = new SolidBrush(Color.FromArgb(255, 255, 255, 255));
    private static readonly Brush MarkBrush = new SolidBrush(Color.FromArgb(255, 0, 0, 0));

    private readonly Dictionary<PoseKey, Icon> cache = new();
    private readonly Queue<PoseKey> order = new();
    private bool disposed;

    private readonly record struct PoseKey(FaceState State, int Rx, int Ry, int Dx, int Dy, int EyeRy);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);

    public Icon Frame(FaceState state, double seconds)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        double t = seconds % CycleSeconds;
        if (t < 0) t += CycleSeconds;
        t = Math.Floor(t / FrameStep) * FrameStep;

        PoseKey key = KeyFor(state, t);
        if (cache.TryGetValue(key, out var cached))
            return cached;

        var icon = Render(key);
        cache.Add(key, icon);
        order.Enqueue(key);
        while (cache.Count > MaxCacheSize)
        {
            var oldest = order.Dequeue();
            if (cache.Remove(oldest, out var evicted))
                evicted.Dispose();
        }
        return icon;
    }

    internal void DrawStill(Graphics g, FaceState state, Rectangle bounds) =>
        Draw(g, state, state == FaceState.On ? 3.84 : 0.8, bounds, halo: false);

    internal void Draw(Graphics g, FaceState state, double seconds, Rectangle bounds, bool halo = true)
    {
        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(bounds.X - .5f, bounds.Y - .5f);
        g.ScaleTransform(bounds.Width / (float)Canvas, bounds.Height / (float)Canvas);
        Paint(g, KeyFor(state, seconds), halo);
        g.Restore(saved);
    }

    private static void Paint(Graphics g, PoseKey key, bool halo = true)
    {
        if (key.State == FaceState.On)
        {
            if (halo)
                FillEllipse(g, HaloBrush, Center, Center, key.Rx + (int)(4.2 * Scale), key.Ry + (int)(4.2 * Scale));
            FillEllipse(g, BodyBrush, Center, Center, key.Rx, key.Ry);
            int py = Center + key.Dy;
            foreach (int sign in new[] { -1, 1 })
                FillEllipse(g, EyeBrush, Center + sign * (int)(9.0 * Scale) + key.Dx, py, (int)(5.8 * Scale), key.EyeRy);
        }
        else if (key.State == FaceState.Off)
        {
            int outer = (int)(31 * Scale);
            using var path = RoundedRect(Center - outer, Center - outer, outer * 2, outer * 2, (int)(8.5 * Scale));
            g.FillPath(OffBrush, path);
            int py = Center + key.Dy;
            foreach (int sign in new[] { -1, 1 })
                FillEllipse(g, EyeBrush, Center + sign * (int)(13 * Scale) + key.Dx, py, (int)(7 * Scale), key.EyeRy);
        }
        else
        {
            int outer = (int)(31 * Scale);
            using var box = RoundedRect(Center - outer, Center - outer, outer * 2, outer * 2, (int)(8.5 * Scale));
            g.FillPath(FaultBrush, box);
            using var bar = RoundedRect(Center - 12, 52, 24, 112, 10);
            g.FillPath(MarkBrush, bar);
            FillEllipse(g, MarkBrush, Center, 194, 13, 13);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var icon in cache.Values)
            icon.Dispose();
        cache.Clear();
        order.Clear();
    }

    private static PoseKey KeyFor(FaceState state, double t)
    {
        if (state == FaceState.Fault)
            return new PoseKey(state, 0, 0, 0, 0, 0);

        var (dx, dy, open) = EyeGaze(t);
        if (state == FaceState.On)
        {
            double q = Math.Sin(t * 2.0 * Math.PI / 1.2);
            int rx = (int)(25.0 * (1.0 + 0.08 * q) * Scale);
            int ry = (int)(25.0 * (1.0 - 0.08 * q) * Scale);
            return new PoseKey(state, rx, ry, (int)(dx * 0.7 * Scale),
                (int)(dy * 0.65 * Scale), Math.Max((int)(1.4 * Scale), (int)(7.5 * open * Scale)));
        }

        return new PoseKey(state, 0, 0, (int)(dx * Scale), (int)(dy * Scale),
            Math.Max((int)(1.7 * Scale), (int)(9 * open * Scale)));
    }

    private static (double Dx, double Dy, double Open) EyeGaze(double t)
    {
        int n = LookDirs.Length;
        int idx = (int)(t / LookSeg) % n;
        double frac = t % LookSeg;
        var prev = LookDirs[(idx - 1 + n) % n];
        var cur = LookDirs[idx];
        double dx, dy;
        if (frac < LookMove)
        {
            double k = frac / LookMove;
            k = k * k * (3 - 2 * k);
            dx = prev.X + (cur.X - prev.X) * k;
            dy = prev.Y + (cur.Y - prev.Y) * k;
        }
        else
        {
            dx = cur.X;
            dy = cur.Y;
        }

        double bt = (t + 2.1) % 4.8;
        double open = bt < 0.22 ? 1.0 - 0.86 * Math.Sin(Math.PI * bt / 0.22) : 1.0;
        return (dx, dy, open);
    }

    private static Icon Render(PoseKey key)
    {
        using var large = new Bitmap(Canvas, Canvas, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(large))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            Paint(g, key);
        }

        using var bitmap = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(large, 0, 0, 64, 64);
        }

        nint hicon = bitmap.GetHicon();
        try
        {
            using var wrapper = Icon.FromHandle(hicon);
            return (Icon)wrapper.Clone();
        }
        finally
        {
            DestroyIcon(hicon);
        }
    }

    private static void FillEllipse(Graphics g, Brush brush, int cx, int cy, int rx, int ry) =>
        g.FillEllipse(brush, cx - rx, cy - ry, rx * 2, ry * 2);

    private static GraphicsPath RoundedRect(int x, int y, int width, int height, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + width - d, y, d, d, 270, 90);
        path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
        path.AddArc(x, y + height - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

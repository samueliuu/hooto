using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Hooto.Tray;

// An HRGN has only on/off pixels. Clip just inside the outline and composite
// the fractional edge and shadow in one click-through, non-activating layer.
// The real window retains normal text editing, focus, and hit testing.
internal sealed class WindowEdge : NativeWindow, IDisposable
{
    private readonly Control owner;
    private readonly bool menu;
    private readonly int radius;
    private Size rendered;
    private Color surface;
    private int margin;

    internal WindowEdge(Control owner, bool menu = false)
    {
        this.owner = owner;
        this.menu = menu;
        radius = menu ? 11 : 15;
        owner.VisibleChanged += Update;
        owner.LocationChanged += Update;
        owner.SizeChanged += Update;
        owner.BackColorChanged += Update;
        owner.HandleDestroyed += Detach;
    }

    private void Update(object? sender, EventArgs args)
    {
        if (!owner.IsHandleCreated || !owner.Visible ||
            owner is Form { WindowState: FormWindowState.Minimized })
        {
            if (Handle != 0) ShowWindow(Handle, 0);
            return;
        }
        if (owner.Width < 40 || owner.Height < 40) return;
        if (Handle == 0)
        {
            CreateHandle(new CreateParams
            {
                Parent = owner.Handle,
                Style = unchecked((int)0x80000000), // WS_POPUP
                ExStyle = 0x80000 | 0x80 | 0x20 | 0x8000000 // layered, tool window, transparent, no activate
            });
        }
        if (rendered != owner.Size || surface != owner.BackColor)
        {
            var scale = owner.DeviceDpi / 96f;
            margin = (int)Math.Ceiling((menu ? 32 : 46) * scale);
            using var bitmap = Render(owner.Size, owner.BackColor, menu, scale, margin);
            if (!Upload(bitmap)) return;
            rendered = owner.Size;
            surface = owner.BackColor;
            using var shape = new GraphicsPath();
            float inset = Math.Max(1.5f, scale);
            float diameter = 2 * (radius * scale - inset);
            shape.AddRoundedRectangle(new RectangleF(inset,inset,rendered.Width-2*inset,rendered.Height-2*inset),
                new SizeF(diameter,diameter));
            var previous = owner.Region;
            owner.Region = new Region(shape);
            previous?.Dispose();
        }
        SetWindowPos(Handle, 0, owner.Left-margin, owner.Top-margin, 0, 0, 0x255); // show without resizing, activating or moving the owner in z-order
    }

    internal static Bitmap Render(Size size, Color background, bool menu, float scale, int pad)
    {
        bool dark = background.GetBrightness() < .5f;
        var edge = Palette.For(dark).Stroke;
        var bitmap = new Bitmap(size.Width + pad*2, size.Height + pad*2, PixelFormat.Format32bppPArgb);
        var pixels = new int[bitmap.Width * bitmap.Height];
        float radius = (menu ? 11 : 15) * scale;
        float w = size.Width*.5f - radius, h = size.Height*.5f - radius;
        float sigma = (menu ? 12.5f : 18) * scale;
        float shift = (menu ? 9 : 14) * scale;
        float spread = (menu ? 7 : 13) * scale;
        static float Distance(float x,float y) => x <= 0 || y <= 0 ? Math.Max(x,y) : MathF.Sqrt(x*x+y*y);
        static float Falloff(float d,float sigma) => 1f / (1 + MathF.Exp(1.75f*d/sigma));
        for (int y=0;y<bitmap.Height;y++)
        {
            float dy = y+.5f-pad-size.Height*.5f;
            float ay = Math.Abs(dy)-h;
            for (int x=0;x<bitmap.Width;x++)
            {
                float ax = Math.Abs(x+.5f-pad-size.Width*.5f)-w;
                float d = Distance(ax,ay)-radius;
                if (d < -Math.Max(3,scale*2.5f)) continue;
                float cover = Math.Clamp(.5f-d,0,1);
                float fill = Math.Clamp(.5f-scale-d,0,1);
                float shadow = 0;
                if (cover < 1)
                {
                    float far = Distance(ax,Math.Abs(dy-shift)-h)-radius+spread;
                    float near = Distance(ax,Math.Abs(dy-2*scale)-h)-radius;
                    shadow = (1-cover) * ((dark ? .46f : .22f)*Falloff(far,sigma)
                        + (dark ? .17f : .065f)*Falloff(near,3*scale));
                }
                int a = (int)MathF.Round(255*(cover+shadow));
                if (a == 0) continue;
                int Channel(int body,int border,int tint) =>
                    (int)MathF.Round(fill*body + (cover-fill)*border + shadow*(dark ? 0 : tint));
                pixels[y*bitmap.Width+x] = a<<24 | Channel(background.R,edge.R,20)<<16 |
                    Channel(background.G,edge.G,22)<<8 | Channel(background.B,edge.B,40);
            }
        }
        var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        try { Marshal.Copy(pixels,0,data.Scan0,pixels.Length); }
        finally { bitmap.UnlockBits(data); }
        return bitmap;
    }

    private bool Upload(Bitmap bitmap)
    {
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) return false;
        var image = bitmap.GetHbitmap(Color.FromArgb(0));
        var previous = SelectObject(dc,image);
        try
        {
            var point = new Point(owner.Left-margin,owner.Top-margin);
            var size = bitmap.Size;
            var zero = Point.Empty;
            uint blend = 0x01FF0000; // AC_SRC_OVER, opacity 255, AC_SRC_ALPHA
            return UpdateLayeredWindow(Handle,0,ref point,ref size,dc,ref zero,0,ref blend,2);
        }
        finally
        {
            SelectObject(dc,previous);
            DeleteObject(image);
            DeleteDC(dc);
        }
    }

    private void Detach(object? sender, EventArgs args)
    {
        rendered = Size.Empty;
        if (Handle != 0) DestroyHandle();
    }

    public void Dispose()
    {
        owner.VisibleChanged -= Update;
        owner.LocationChanged -= Update;
        owner.SizeChanged -= Update;
        owner.BackColorChanged -= Update;
        owner.HandleDestroyed -= Detach;
        Detach(null,EventArgs.Empty);
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window,nint after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window,int command);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint window,nint target,ref Point position,
        ref Size size,nint source,ref Point origin,uint key,ref uint blend,uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
}

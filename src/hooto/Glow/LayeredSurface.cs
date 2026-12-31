using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Hooto.Lighting;

abstract unsafe class LayeredSurface : Form
{
    [DllImport("user32", SetLastError = true)] static extern bool UpdateLayeredWindow(nint h, nint dc, ref Point dest, ref Size sz, nint src, ref Point from, uint key, ref uint blend, uint mode);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] static extern nint CreateDIBSection(nint dc, int* info, uint type, out nint bits, nint section, uint offset);
    readonly nint dc, image, old, bits;
    protected readonly Rectangle place;
    protected nint Bits => bits;

    bool disposed;

    protected LayeredSurface(Rectangle area, string title)
    {
        place = area;
        StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false; TopMost = true; FormBorderStyle = FormBorderStyle.None; Bounds = place;
        Text = title;
        dc = CreateCompatibleDC(0);
        int* header = stackalloc int[] { 40, place.Width, -place.Height, 0x00200001, 0, 0, 0, 0, 0, 0, 0 };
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
    protected void Present(int alpha)
    {
        var dest = place.Location; var size = place.Size; var from = Point.Empty;
        uint blend = 0x01000000u | ((uint)alpha << 16);
        if (!UpdateLayeredWindow(Handle, 0, ref dest, ref size, dc, ref from, 0, ref blend, 2)) throw new Win32Exception();
    }
    protected override void Dispose(bool disposing)
    {
        if (!disposed) { disposed = true; SelectObject(dc, old); DeleteObject(image); DeleteDC(dc); }
        base.Dispose(disposing);
    }
}

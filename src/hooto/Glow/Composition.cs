using System.ComponentModel;
using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using System.Drawing;
using Rectangle = System.Drawing.Rectangle;

namespace Hooto.Lighting;

static class Native
{
    [DllImport("user32")] public static extern bool SetLayeredWindowAttributes(nint hwnd, uint cr, byte alpha, uint flags);
    [DllImport("user32")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);

    // WinForms can report TopMost even when the visible window lacks WS_EX_TOPMOST.
    public static void RestoreTopmost(nint hwnd)
    {
        const int HWND_TOPMOST = -1;
        const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
    }
}
sealed unsafe class Glow : IDisposable
{

    readonly GlowFrame frame = new();
    ID3D11Texture2D* source;
    ID3D11Texture2D* back;
    readonly List<nint> owned = new();
    ID3D11DeviceContext* ctx;
    IDXGISwapChain1* swap;
    int width, height;
    T* Own<T>(T* p) where T : unmanaged { owned.Add((nint)p); return p; }
    static void Check(HRESULT result) { Marshal.ThrowExceptionForHR(result.Value); }
    public void Start(nint hwnd, int w, int h)
    {
        width = (w + 4) / 5; height = (h + 4) / 5;
        ID3D11Device* dev; ID3D11DeviceContext* context;
        Check(D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, default, 32, null, 0, 7, &dev, null, &context));
        Own(dev); ctx = Own(context);
        IDXGIDevice* dx; Guid id = typeof(IDXGIDevice).GUID;
        Check(dev->QueryInterface(&id, (void**)&dx)); Own(dx);
        IDXGIFactory2* factory; id = typeof(IDXGIFactory2).GUID;
        Check(CreateDXGIFactory2(0, &id, (void**)&factory)); Own(factory);
        DXGI_SWAP_CHAIN_DESC1 desc = new()
        {
            Width = (uint)width,
            Height = (uint)height,
            Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDesc = new() { Count = 1 },
            BufferUsage = 32,
            BufferCount = 2,
            SwapEffect = DXGI_SWAP_EFFECT.DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL,
            AlphaMode = DXGI_ALPHA_MODE.DXGI_ALPHA_MODE_PREMULTIPLIED
        };
        IDXGISwapChain1* chain;
        Check(factory->CreateSwapChainForComposition((IUnknown*)dev, &desc, null, &chain)); swap = Own(chain);
        ID3D11Texture2D* bmp; id = typeof(ID3D11Texture2D).GUID;
        Check(swap->GetBuffer(0, &id, (void**)&bmp)); Own(bmp);
        back = bmp;
        D3D11_TEXTURE2D_DESC td = new()
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = desc.Format,
            SampleDesc = desc.SampleDesc,
            BindFlags = 40
        };
        ID3D11Texture2D* tex;
        Check(dev->CreateTexture2D(&td, null, &tex)); source = Own(tex);
        frame.Begin(dev, tex, width, height, w, h, GlowFrame.DefaultShaderSource());
        IDCompositionDevice* composition; id = typeof(IDCompositionDevice).GUID;
        Check(DCompositionCreateDevice(dx, &id, (void**)&composition)); Own(composition);
        IDCompositionTarget* window;
        Check(composition->CreateTargetForHwnd((HWND)hwnd, true, &window)); Own(window);
        IDCompositionVisual* visual;
        Check(composition->CreateVisual(&visual)); Own(visual);
        Check(visual->SetContent((IUnknown*)swap));
        Check(visual->SetBitmapInterpolationMode(DCOMPOSITION_BITMAP_INTERPOLATION_MODE.DCOMPOSITION_BITMAP_INTERPOLATION_MODE_LINEAR));
        float* matrix = stackalloc float[6] { (float)w / width, 0, 0, (float)h / height, 0, 0 };
        Check(visual->SetTransform((D2D_MATRIX_3X2_F*)matrix));
        Check(window->SetRoot(visual)); Check(composition->Commit());
    }
    public void Draw(GlowMotion motion)
    {
        frame.Render(motion);
        ctx->CopyResource((ID3D11Resource*)back, (ID3D11Resource*)source);
        Check(swap->Present(1, 0));
    }
    public void Style(int color) => frame.ApplyTint(color);
    public void Dispose()
    {
        frame.Dispose();
        if (ctx != null) ctx->ClearState();
        for (int i = owned.Count - 1; i >= 0; i--) ((IUnknown*)owned[i])->Release();
        owned.Clear(); ctx = null;
    }
}
sealed class Glass : Form, IWaveSurface
{
    readonly Glow renderer = new();
    int tint = -1;

    public Glass(Rectangle rect)
    {
        ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None; Text = "hooto · glow surface";
        AutoScaleMode = AutoScaleMode.None; StartPosition = FormStartPosition.Manual; Bounds = rect; TopMost = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque, true);
    }
    public static Glass Create(Rectangle bounds)
    {
        var form = new Glass(bounds);
        try
        {
            if (!Native.SetLayeredWindowAttributes(form.Handle, 0, 255, 2))
                throw new Win32Exception();
            form.renderer.Start(form.Handle, form.Width, form.Height);
            return form;
        }
        catch
        {
            form.Dispose();
            throw;
        }
    }
    public void Draw(GlowMotion motion, int rgb)
    {
        if (tint != rgb) renderer.Style(tint = rgb);
        renderer.Draw(motion);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) renderer.Dispose();
        base.Dispose(disposing);
    }
    protected override void OnPaint(PaintEventArgs e) { }
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x082800A0; return p; } }
    protected override bool ShowWithoutActivation => true;
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) Native.RestoreTopmost(Handle);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = -1; return; }
        base.WndProc(ref m);
    }
}
sealed unsafe class Pace : IDisposable
{
    [DllImport("kernel32", SetLastError = true)] static extern nint CreateWaitableTimerExW(nint security, nint name, uint flags, uint access);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetWaitableTimer(nint h, ref long time, int period, nint callback, nint ctx, bool resume);
    [DllImport("kernel32", SetLastError = true)] static extern nint CreateEventW(nint security, bool manual, bool initial, nint name);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetEvent(nint handle);
    [DllImport("user32")] static extern uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint ms, uint mask, uint flags);
    [DllImport("kernel32")] static extern bool CloseHandle(nint handle);
    nint handle = CreateWaitableTimerExW(0, 0, 2, 0x100002);
    nint wake = CreateEventW(0, false, false, 0);
    public Pace()
    {
        if (handle == 0) handle = CreateWaitableTimerExW(0, 0, 0, 0x100002);
        if (handle == 0 || wake == 0)
        {
            if (handle != 0) CloseHandle(handle);
            if (wake != 0) CloseHandle(wake);
            throw new Win32Exception();
        }
    }
    public void Interrupt() => SetEvent(wake);
    public bool Due(double remaining)
    {
        if (remaining <= 0) return true;
        long ticks = -Math.Max(1, (long)(remaining * 10000000));
        if (!SetWaitableTimer(handle, ref ticks, 0, 0, 0, false)) throw new Win32Exception();
        nint* handles = stackalloc nint[2] { handle, wake };
        uint r = MsgWaitForMultipleObjectsEx(2, handles, 100, 0x4ff, 4);
        if (r == uint.MaxValue) throw new Win32Exception();
        return r == 0;
    }
    public void Dispose() { CloseHandle(handle); CloseHandle(wake); }
}

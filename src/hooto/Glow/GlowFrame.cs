using System.Runtime.InteropServices;

namespace Hooto.Lighting;

sealed unsafe class GlowFrame : IDisposable
{
    ID3D11DeviceContext* ctx;
    void* vs, ps, cbuf, rtv, rsState;
    int width, height;
    double sweepRadius;

    float haloRadius = 19.8f, coreBlur = 2.0f, coreRadius = 4.2f;
    readonly float[] haloTint = new float[4], coreTint = new float[4], nearC = new float[4], midC = new float[4], farC = new float[4];

    static byte[] Resource(string name)
    {
        using var stream = typeof(GlowFrame).Assembly.GetManifestResourceStream("Hooto.Lighting." + name)
            ?? throw new InvalidDataException("Missing entrance shader " + name);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    public void Begin(ID3D11Device* d, ID3D11Texture2D* image, int w, int h, int screenW, int screenH)
    {
        width = w; height = h;
        sweepRadius = GlowMotion.Radius(screenW, screenH);
        ID3D11DeviceContext* ctxLocal = null;
        d->GetImmediateContext(&ctxLocal);
        ctx = ctxLocal;

        var vsBytes = Resource("EntranceVS.cso");
        var psBytes = Resource("EntrancePS.cso");
        void* vsLocal = null;
        fixed (byte* p = vsBytes) Check(d->CreateVertexShader(p, (nuint)vsBytes.Length, null, &vsLocal));
        vs = vsLocal;
        void* psLocal = null;
        fixed (byte* p = psBytes) Check(d->CreatePixelShader(p, (nuint)psBytes.Length, null, &psLocal));
        ps = psLocal;

        var bd = new D3D11_BUFFER_DESC { ByteWidth = 13 * 16, Usage = Dx.D3D11_USAGE_DYNAMIC, BindFlags = Dx.D3D11_BIND_CONSTANT_BUFFER, CPUAccessFlags = Dx.D3D11_CPU_ACCESS_WRITE };
        void* cbLocal = null; Check(d->CreateBuffer(&bd, null, &cbLocal)); cbuf = cbLocal;
        void* rtvLocal = null; Check(d->CreateRenderTargetView(image, null, &rtvLocal)); rtv = rtvLocal;
        var rd = new D3D11_RASTERIZER_DESC { FillMode = Dx.D3D11_FILL_MODE_SOLID, CullMode = Dx.D3D11_CULL_NONE, DepthClipEnable = 1 };
        void* rsLocal = null; Check(d->CreateRasterizerState(&rd, &rsLocal)); rsState = rsLocal;
    }

    public void ApplyTint(int rgb)
    {
        const float unit = .1f;
        haloRadius = 198 * unit; coreBlur = 20 * unit; coreRadius = 42 * unit;
        float r = (rgb >> 16) / 255f, g = ((rgb >> 8) & 255) / 255f, b = (rgb & 255) / 255f;
        haloTint[0] = r; haloTint[1] = g; haloTint[2] = b; haloTint[3] = 1f;
        coreTint[0] = r; coreTint[1] = g; coreTint[2] = b; coreTint[3] = 1f;
        int Lighten(int color, int amount) => ((color >> 16 & 255) + ((255 - (color >> 16 & 255)) * amount / 100)) << 16
            | ((color >> 8 & 255) + ((255 - (color >> 8 & 255)) * amount / 100)) << 8
            | ((color & 255) + ((255 - (color & 255)) * amount / 100));
        void Fill(float[] dst, int c) { dst[0] = (c >> 16) / 255f; dst[1] = ((c >> 8) & 255) / 255f; dst[2] = (c & 255) / 255f; dst[3] = 1f; }
        Fill(nearC, rgb); Fill(midC, Lighten(rgb, 20)); Fill(farC, Lighten(rgb, 40));
    }

    public void Render(GlowMotion motion)
    {
        float haloWidth = motion.HaloWidth, coreWidth = motion.CoreWidth, topDepth = motion.TopDepth;
        double travel = motion.Travel;
        float hFlow = (float)(travel * 60 % height);
        float cFlow = (float)((height - travel * 80 % height) % height);

        Span<float> c = stackalloc float[52];
        c[0] = width; c[1] = height; c[2] = haloWidth; c[3] = 0;
        c[4] = haloRadius; c[5] = 1; c[6] = hFlow; c[7] = coreWidth;
        c[8] = coreBlur; c[9] = coreRadius; c[10] = 1; c[11] = cFlow;
        for (int i = 0; i < 4; i++) {
            c[12 + i] = haloTint[i]; c[16 + i] = coreTint[i];
            c[28 + i] = nearC[i]; c[32 + i] = midC[i]; c[36 + i] = farC[i];
        }
        c[20] = .5f * width; c[21] = 1.04f * height; c[22] = motion.Front(sweepRadius); c[23] = motion.WaveAlpha;
        c[24] = 6.8f; c[25] = 24; c[26] = 2.8f; c[27] = (float)Math.Min(motion.Seconds, 1.15);
        c[40] = .72f; c[41] = 28; c[42] = 5; c[43] = motion.Entry < 1 ? 1 : 0;
        c[44] = motion.Boost; c[45] = 0f; c[46] = topDepth; c[47] = 0;
        c[48] = motion.Gather; c[49] = motion.Narrow; c[50] = motion.Lamp; c[51] = 1;

        ctx->OMSetRenderTargets(rtv);
        var vp = new D3D11_VIEWPORT { Width = width, Height = height, MaxDepth = 1 };
        ctx->RSSetViewports(&vp);
        ctx->RSSetState(rsState);
        D3D11_MAPPED_SUBRESOURCE map;
        Check(ctx->Map(cbuf, 0, Dx.D3D11_MAP_WRITE_DISCARD, 0, &map));
        fixed (float* cp = c) Buffer.MemoryCopy(cp, map.pData, 208, 208);
        ctx->Unmap(cbuf, 0);
        void* cbp = cbuf;
        ctx->VSSetConstantBuffers(0, 1, &cbp);
        ctx->PSSetConstantBuffers(0, 1, &cbp);
        ctx->VSSetShader(vs);
        ctx->PSSetShader(ps);
        ctx->IASetInputLayout(null);
        ctx->IASetPrimitiveTopology(Dx.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        ctx->Draw(3, 0);
        ctx->OMSetRenderTargetsNone();
    }

    public void Dispose()
    {
        if (ctx != null) { ctx->OMSetRenderTargetsNone(); ctx->ClearState(); }
        foreach (var p in new[] { vs, ps, cbuf, rtv, rsState }) if (p != null) ReleaseObj(p);
        vs = ps = cbuf = rtv = rsState = null;
        if (ctx != null) { ctx->Release(); ctx = null; }
    }

    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    static void ReleaseObj(void* p) { ((delegate* unmanaged[Stdcall]<void*, uint>)((nint*)((nint*)p)[0])[2])(p); }
}


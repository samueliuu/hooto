using System.Runtime.InteropServices;

namespace Hooto.Lighting;

static class Dx
{
    public const int D3D_DRIVER_TYPE_HARDWARE = 1;
    public const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    public const uint D3D11_SDK_VERSION = 7;
    public const uint DXGI_USAGE_RENDER_TARGET_OUTPUT = 0x20;
    public const uint D3D11_BIND_RENDER_TARGET = 0x20;
    public const uint D3D11_BIND_SHADER_RESOURCE = 0x08;
    public const uint D3D11_BIND_CONSTANT_BUFFER = 4;
    public const uint D3D11_CPU_ACCESS_WRITE = 0x10000;
    public const int D3D11_USAGE_DYNAMIC = 2;
    public const int D3D11_MAP_WRITE_DISCARD = 4;
    public const int DXGI_FORMAT_B8G8R8A8_UNORM = 87;
    public const int DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL = 3;
    public const int DXGI_ALPHA_MODE_PREMULTIPLIED = 1;
    public const int DCOMPOSITION_BITMAP_INTERPOLATION_MODE_LINEAR = 1;
    public const int D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST = 4;
    public const int D3D11_CULL_NONE = 1;
    public const int D3D11_FILL_MODE_SOLID = 3;
}

[StructLayout(LayoutKind.Sequential)]
struct DXGI_SAMPLE_DESC { public uint Count, Quality; }

[StructLayout(LayoutKind.Sequential)]
struct DXGI_SWAP_CHAIN_DESC1
{
    public uint Width, Height;
    public int Format, Stereo;
    public DXGI_SAMPLE_DESC SampleDesc;
    public uint BufferUsage, BufferCount;
    public int Scaling, SwapEffect, AlphaMode;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
struct D3D11_TEXTURE2D_DESC
{
    public uint Width, Height, MipLevels, ArraySize;
    public int Format;
    public DXGI_SAMPLE_DESC SampleDesc;
    public int Usage;
    public uint BindFlags, CPUAccessFlags, MiscFlags;
}

[StructLayout(LayoutKind.Sequential)]
unsafe struct D3D11_SUBRESOURCE_DATA { public void* pSysMem; public uint SysMemPitch, SysMemSlicePitch; }

[StructLayout(LayoutKind.Sequential)]
unsafe struct D3D11_MAPPED_SUBRESOURCE { public void* pData; public uint RowPitch, DepthPitch; }

[StructLayout(LayoutKind.Sequential)]
struct D3D11_BUFFER_DESC { public uint ByteWidth, Usage, BindFlags, CPUAccessFlags, MiscFlags, StructureByteStride; }

[StructLayout(LayoutKind.Sequential)]
struct D3D11_VIEWPORT { public float TopLeftX, TopLeftY, Width, Height, MinDepth, MaxDepth; }

[StructLayout(LayoutKind.Sequential)]
struct D3D11_RASTERIZER_DESC
{
    public int FillMode, CullMode, FrontCounterClockwise, DepthBias;
    public float DepthBiasClamp, SlopeScaledDepthBias;
    public int DepthClipEnable, ScissorEnable, MultisampleEnable, AntialiasedLineEnable;
}

unsafe struct IUnknown
{
    public nint* Vtbl;
    public uint Release() { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, uint>)Vtbl[2])(self); }
}

[Guid("dc8e63f3-d12b-4952-b47b-5e45026a862d")]
unsafe struct ID3D11Resource { public nint* Vtbl; }

[Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c")]
unsafe struct ID3D11Texture2D { public nint* Vtbl; }

[Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c")]
unsafe struct IDXGIDevice { public nint* Vtbl; }

[Guid("790a45f7-0d42-4876-983a-0a55cfe6f4aa")]
unsafe struct IDXGISwapChain1
{
    public nint* Vtbl;
    public int Present(uint syncInterval, uint flags) { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, uint, uint, int>)Vtbl[8])(self, syncInterval, flags); }
    public int GetBuffer(uint buffer, Guid* iid, void** surface) { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, uint, Guid*, void**, int>)Vtbl[9])(self, buffer, iid, surface); }
}

[Guid("50c83a1c-e072-4c48-87b0-3630fa36a6d0")]
unsafe struct IDXGIFactory2
{
    public nint* Vtbl;
    public int CreateSwapChainForComposition(IUnknown* device, DXGI_SWAP_CHAIN_DESC1* desc, void* restrictToOutput, IDXGISwapChain1** swapChain)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, IUnknown*, DXGI_SWAP_CHAIN_DESC1*, void*, IDXGISwapChain1**, int>)Vtbl[24])(self, device, desc, restrictToOutput, swapChain); }
}

[Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140")]
unsafe struct ID3D11Device
{
    public nint* Vtbl;
    public int QueryInterface(Guid* iid, void** ppv) { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)Vtbl[0])(self, iid, ppv); }
    public int CreateTexture2D(D3D11_TEXTURE2D_DESC* desc, D3D11_SUBRESOURCE_DATA* initialData, ID3D11Texture2D** texture)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, D3D11_TEXTURE2D_DESC*, D3D11_SUBRESOURCE_DATA*, ID3D11Texture2D**, int>)Vtbl[5])(self, desc, initialData, texture); }
    public int CreateBuffer(D3D11_BUFFER_DESC* desc, D3D11_SUBRESOURCE_DATA* initialData, void** buffer)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, D3D11_BUFFER_DESC*, D3D11_SUBRESOURCE_DATA*, void**, int>)Vtbl[3])(self, desc, initialData, buffer); }
    public int CreateRenderTargetView(void* resource, void* desc, void** view)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, void*, void*, void**, int>)Vtbl[9])(self, resource, desc, view); }
    public int CreateVertexShader(void* code, nuint size, void* linkage, void** shader)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, void*, nuint, void*, void**, int>)Vtbl[12])(self, code, size, linkage, shader); }
    public int CreatePixelShader(void* code, nuint size, void* linkage, void** shader)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, void*, nuint, void*, void**, int>)Vtbl[15])(self, code, size, linkage, shader); }
    public int CreateRasterizerState(D3D11_RASTERIZER_DESC* desc, void** state)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, D3D11_RASTERIZER_DESC*, void**, int>)Vtbl[22])(self, desc, state); }
    public void GetImmediateContext(ID3D11DeviceContext** ctx) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, void*, void>)Vtbl[40])(self, (void**)ctx); }
}

[Guid("c0bfa96c-e089-44fb-8eaf-26f8796190da")]
unsafe struct ID3D11DeviceContext
{
    public nint* Vtbl;
    public void Release() { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, uint>)Vtbl[2])(self); }
    public void VSSetConstantBuffers(uint start, uint count, void** buffers) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Vtbl[7])(self, start, count, buffers); }
    public void PSSetConstantBuffers(uint start, uint count, void** buffers) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Vtbl[16])(self, start, count, buffers); }
    public void PSSetShader(void* shader) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, void*, void*, uint, void>)Vtbl[9])(self, shader, null, 0); }
    public void VSSetShader(void* shader) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, void*, void*, uint, void>)Vtbl[11])(self, shader, null, 0); }
    public void IASetInputLayout(void* layout) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, void*, void>)Vtbl[17])(self, layout); }
    public void IASetPrimitiveTopology(int topology) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, int, void>)Vtbl[24])(self, topology); }
    public void OMSetRenderTargets(void* rtv) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, uint, void**, void*, void>)Vtbl[33])(self, 1, &rtv, null); }
    public void OMSetRenderTargetsNone() { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, uint, void*, void*, void>)Vtbl[33])(self, 0, null, null); }
    public void RSSetState(void* state) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, void*, void>)Vtbl[43])(self, state); }
    public void RSSetViewports(D3D11_VIEWPORT* vp) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, uint, D3D11_VIEWPORT*, void>)Vtbl[44])(self, 1, vp); }
    public void CopyResource(ID3D11Resource* dst, ID3D11Resource* src) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, ID3D11Resource*, ID3D11Resource*, void>)Vtbl[47])(self, dst, src); }
    public void ClearState() { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, void>)Vtbl[110])(self); }
    public void Draw(uint count, uint start) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, uint, uint, void>)Vtbl[13])(self, count, start); }
    public int Map(void* resource, uint subresource, int mapType, uint flags, D3D11_MAPPED_SUBRESOURCE* mapped)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, void*, uint, int, uint, D3D11_MAPPED_SUBRESOURCE*, int>)Vtbl[14])(self, resource, subresource, mapType, flags, mapped); }
    public void Unmap(void* resource, uint subresource) { fixed (void* self = &this) ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)Vtbl[15])(self, resource, subresource); }
}

[Guid("c37ea93a-e7aa-450d-b16f-9746cb0407f3")]
unsafe struct IDCompositionDevice
{
    public nint* Vtbl;
    public int Commit() { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, int>)Vtbl[3])(self); }
    public int CreateTargetForHwnd(nint hwnd, int topmost, IDCompositionTarget** target)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, nint, int, IDCompositionTarget**, int>)Vtbl[6])(self, hwnd, topmost, target); }
    public int CreateVisual(IDCompositionVisual** visual)
    { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, IDCompositionVisual**, int>)Vtbl[7])(self, visual); }
}

[Guid("eacdd04c-117e-4e17-88f4-d1b12b0e3d89")]
unsafe struct IDCompositionTarget
{
    public nint* Vtbl;
    public int SetRoot(IDCompositionVisual* visual) { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, IDCompositionVisual*, int>)Vtbl[3])(self, visual); }
}

[Guid("4d93059d-097b-4651-9a60-f0f25116e2f3")]
unsafe struct IDCompositionVisual
{
    public nint* Vtbl;
    public int SetTransform(float* matrix) { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, float*, int>)Vtbl[8])(self, matrix); }
    public int SetBitmapInterpolationMode(int mode) { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, int, int>)Vtbl[11])(self, mode); }
    public int SetContent(IUnknown* content) { fixed (void* self = &this) return ((delegate* unmanaged[Stdcall]<void*, IUnknown*, int>)Vtbl[15])(self, content); }
}

static unsafe class DxApi
{
    [DllImport("d3d11.dll", EntryPoint = "D3D11CreateDevice", ExactSpelling = true)]
    public static extern int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, int* featureLevels, uint featureLevelsCount, uint sdkVersion, ID3D11Device** device, int* featureLevel, ID3D11DeviceContext** context);

    [DllImport("dxgi.dll", EntryPoint = "CreateDXGIFactory2", ExactSpelling = true)]
    public static extern int CreateDXGIFactory2(uint flags, Guid* riid, void** factory);

    [DllImport("dcomp.dll", EntryPoint = "DCompositionCreateDevice", ExactSpelling = true)]
    public static extern int DCompositionCreateDevice(IDXGIDevice* dxgiDevice, Guid* iid, void** device);
}


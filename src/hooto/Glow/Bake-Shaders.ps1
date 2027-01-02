# Regenerates EntranceVS.cso and EntrancePS.cso (Shader Model 4.0) from Entrance.hlsl.
# Run manually after editing Entrance.hlsl. Builds and end users only load the precompiled .cso bytes.
$ErrorActionPreference = 'Stop'
$temp = Join-Path ([IO.Path]::GetTempPath()) ("hooto-shader-bake-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  </PropertyGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $temp 'Bake.csproj') -Encoding utf8
    @'
using System.Runtime.InteropServices;
using System.Text;

string hlslPath = args[0], vsOut = args[1], psOut = args[2];
var source = Encoding.UTF8.GetBytes(File.ReadAllText(hlslPath));

byte[] RunCompile(string entry, string target)
{
    nint code = 0, err = 0;
    nint ep = Marshal.StringToHGlobalAnsi(entry), tg = Marshal.StringToHGlobalAnsi(target);
    try
    {
        int hr;
        unsafe { fixed (byte* p = source) hr = D3DCompile(p, (nuint)source.Length, null, null, null, ep, tg, 0, 0, &code, &err); }
        if (hr < 0)
        {
            string msg = err != 0 ? Marshal.PtrToStringAnsi(GetPtr(err))! : $"0x{hr:x8}";
            throw new Exception("Compile failed: " + msg);
        }
        var bytes = new byte[(int)GetSize(code)];
        unsafe { new ReadOnlySpan<byte>((void*)GetPtr(code), bytes.Length).CopyTo(bytes); }
        Rel(code);
        if (err != 0) Rel(err);
        return bytes;
    }
    finally { Marshal.FreeHGlobal(ep); Marshal.FreeHGlobal(tg); }
}
static unsafe nint GetPtr(nint b) => ((delegate* unmanaged[Stdcall]<nint, nint>)((nint*)(*(nint*)b))[3])(b);
static unsafe nuint GetSize(nint b) => ((delegate* unmanaged[Stdcall]<nint, nuint>)((nint*)(*(nint*)b))[4])(b);
static unsafe uint Rel(nint b) => ((delegate* unmanaged[Stdcall]<nint, uint>)((nint*)(*(nint*)b))[2])(b);

File.WriteAllBytes(vsOut, RunCompile("VSMain", "vs_4_0"));
File.WriteAllBytes(psOut, RunCompile("PSMain", "ps_4_0"));

[DllImport("d3dcompiler_47.dll", EntryPoint = "D3DCompile")]
static extern unsafe int D3DCompile(byte* src, nuint size, string? name, void* defines, void* include, nint entry, nint target, uint flags1, uint flags2, nint* code, nint* errors);
'@ | Set-Content -LiteralPath (Join-Path $temp 'Program.cs') -Encoding utf8
    $dotnet = Join-Path $PSScriptRoot '../../../.local/dotnet/dotnet.exe'
    if (!(Test-Path $dotnet)) { $dotnet = 'dotnet' }
    & $dotnet run --project (Join-Path $temp 'Bake.csproj') -- (Join-Path $PSScriptRoot 'Entrance.hlsl') (Join-Path $PSScriptRoot 'EntranceVS.cso') (Join-Path $PSScriptRoot 'EntrancePS.cso')
    if ($LASTEXITCODE -ne 0) { throw 'Shader compilation failed' }
} finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}

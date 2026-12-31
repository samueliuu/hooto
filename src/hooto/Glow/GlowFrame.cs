using System.Runtime.InteropServices;
using System.Text;
using TerraFX.Interop.DirectX;

namespace Hooto.Lighting;

sealed unsafe class GlowFrame : IDisposable
{
    const string Lib = "av_libglesv2.dll";
    const int BufferEnd = 0x3038;
    nint device, display, surface, context;
    uint program;
    int surfaceWidth, surfaceHeight;
    double sweepRadius;
    static void Require(bool ok, string stage)
    {
        if (!ok) throw new Exception($"{stage}: EGL {EGL_GetError():x}, GL {glGetError():x}");
    }
    uint Compile(uint kind, byte[] bytes)
    {
        var shader = glCreateShader(kind);
        int n = bytes.Length;
        fixed (byte* data = bytes) { byte* ptr = data; glShaderSource(shader, 1, &ptr, &n); }
        glCompileShader(shader);
        int state; glGetShaderiv(shader, 0x8b81, &state);
        if (state == 0)
        {
            byte* msg = stackalloc byte[4096]; glGetShaderInfoLog(shader, 4096, null, msg);
            throw new Exception(Marshal.PtrToStringUTF8((nint)msg));
        }
        return shader;
    }
    public static string DefaultShaderSource()
    {
        using var stream = typeof(GlowFrame).Assembly.GetManifestResourceStream("Hooto.Lighting.Entrance.frag")
            ?? throw new InvalidDataException("Missing entrance shader");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    public void Begin(ID3D11Device* d, ID3D11Texture2D* image, int w, int h, int screenW, int screenH, string source)
    {
        var bytes = Encoding.UTF8.GetBytes(source);
        surfaceWidth = w;
        surfaceHeight = h;
        sweepRadius = Math.Sqrt(Math.Pow(Math.Max(screenW * .36 - 140, 0), 2) + Math.Pow(screenH * 1.04, 2)) + 40.8;
        device = EGL_CreateDeviceANGLE(0x33A1, (nint)d, 0); Require(device != 0, "device");
        display = EGL_GetPlatformDisplayEXT(0x313F, device, null); Require(display != 0, "display");
        Require(EGL_Initialize(display, null, null) != 0, "initialize");
        int* req = stackalloc int[] { 0x3033, 1, 0x3040, 4, 0x3024, 8, 0x3023, 8, 0x3022, 8, 0x3021, 8, 0x3031, 0, BufferEnd };
        nint config; int count;
        Require(EGL_ChooseConfig(display, req, &config, 1, &count) != 0 && count > 0, "choose config");
        int* attr = stackalloc int[] { 0x3098, 2, BufferEnd };
        context = EGL_CreateContext(display, config, 0, attr); Require(context != 0, "create context");
        int* pb = stackalloc int[] { 0x3057, w, 0x3056, h, BufferEnd };
        surface = EGL_CreatePbufferFromClientBuffer(display, 0x33A3, (nint)image, config, pb); Require(surface != 0, "pbuffer");
        Require(EGL_MakeCurrent(display, surface, surface, context) != 0, "make current");
        uint vs = Compile(0x8b31, Encoding.ASCII.GetBytes("attribute vec2 point; void main(){gl_Position=vec4(point,0.,1.);}"));
        uint fs = Compile(0x8b30, bytes);
        program = glCreateProgram();
        glAttachShader(program, vs); glAttachShader(program, fs);
        glBindAttribLocation(program, 0, "point"); glLinkProgram(program);
        int ok; glGetProgramiv(program, 0x8b82, &ok); Require(ok != 0, "link");
        glDeleteShader(vs); glDeleteShader(fs); glUseProgram(program);
        uint mesh; glGenBuffers(1, &mesh); glBindBuffer(0x8892, mesh);
        float* points = stackalloc float[] { -1, -1, 3, -1, -1, 3 };
        glBufferData(0x8892, 24, (nint)points, 0x88e4);
        glVertexAttribPointer(0, 2, 0x1406, 0, 0, (nint)0); glEnableVertexAttribArray(0);
        glViewport(0, 0, w, h);
        int Uniform(string name)
        {
            int slot = glGetUniformLocation(program, "u" + name);
            if (slot < 0) throw new Exception("Missing " + name);
            return slot;
        }
        glUniform2f(Uniform("Viewport"), w, h);
        glUniform1f(Uniform("HaloFade"), 1); glUniform1f(Uniform("CoreFade"), 1);
        glUniform1f(Uniform("HaloBlur"), 0);
        settleSlot = Uniform("Settle");
        haloFlowSlot = Uniform("HaloFlow"); coreFlowSlot = Uniform("CoreFlow");
        waveOriginSlot = Uniform("WaveOrigin"); waveShapeSlot = Uniform("WaveShape"); waveAxisSlot = Uniform("WaveAxis");
        edgeBoostSlot = Uniform("EdgeBoost"); veilSlot = Uniform("Veil");
        Require(glGetError() == 0, "setup parameters");
    }
    public void ApplyTint(int rgb)
    {
        const float unit = .1f;
        int Uniform(string key) => glGetUniformLocation(program, "u" + key);
        glUniform1f(Uniform("HaloWidth"), 265 * unit);
        glUniform1f(Uniform("HaloRadius"), 198 * unit);
        glUniform1f(Uniform("CoreWidth"), 80 * unit);
        glUniform1f(Uniform("CoreBlur"), 20 * unit);
        glUniform1f(Uniform("CoreRadius"), 42 * unit);
        foreach (string name in new[] { "HaloTint", "CoreTint" })
            glUniform4f(Uniform(name), (rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
        int Lighten(int color, int amount) => ((color >> 16 & 255) + ((255 - (color >> 16 & 255)) * amount / 100)) << 16
            | ((color >> 8 & 255) + ((255 - (color >> 8 & 255)) * amount / 100)) << 8
            | ((color & 255) + ((255 - (color & 255)) * amount / 100));
        int near = rgb;
        int mid = Lighten(rgb, 20);
        int far = Lighten(rgb, 40);
        glUniform4f(Uniform("WaveNear"), (near >> 16) / 255f, ((near >> 8) & 255) / 255f, (near & 255) / 255f, 1f);
        glUniform4f(Uniform("WaveMid"), (mid >> 16) / 255f, ((mid >> 8) & 255) / 255f, (mid & 255) / 255f, 1f);
        glUniform4f(Uniform("WaveFar"), (far >> 16) / 255f, ((far >> 8) & 255) / 255f, (far & 255) / 255f, 1f);
    }
    int settleSlot, haloFlowSlot, coreFlowSlot, waveOriginSlot, waveShapeSlot, waveAxisSlot, edgeBoostSlot, veilSlot;
    public static float Ramp(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return (float)(x * x * (3 - 2 * x));
    }
    public const double SettleSeconds = 15, HandoffSeconds = 25, SteadySeconds = 30;
    public static float LampBlend(double sec) => Ramp((sec - HandoffSeconds) / (SteadySeconds - HandoffSeconds));
    public void Render(double sec, float opacity = 1)
    {
        double t = Math.Clamp(sec / 1.15, 0, 1);
        double u = Math.Clamp((sec - SettleSeconds) / (HandoffSeconds - SettleSeconds), 0, 1);
        double travel = Math.Min(sec, SettleSeconds) + (HandoffSeconds - SettleSeconds) * (u - u * u * u + .5 * u * u * u * u);
        glUniform1f(haloFlowSlot, (float)(travel * 60 % surfaceHeight));
        glUniform1f(coreFlowSlot, (float)((surfaceHeight - travel * 80 % surfaceHeight) % surfaceHeight));
        float front = (float)((1 - Math.Pow(1 - t, 2.4)) * sweepRadius * .2);
        glUniform4f(waveOriginSlot, .5f * surfaceWidth, 1.04f * surfaceHeight, front, .74f * Ramp(t / .10) * (1 - Ramp((t - .58) / .42)));
        glUniform4f(waveShapeSlot, 6.8f, 24, 2.8f, (float)Math.Min(sec, 1.15));
        glUniform4f(waveAxisSlot, .72f, 28, 5, t < 1 ? 1 : 0);
        glUniform1f(edgeBoostSlot, 1 + .2f * (1 - Ramp((t - .45) / .55)));
        glUniform1f(veilSlot, 0f); // Keep the desktop undimmed beneath the entrance wave.
        glUniform4f(settleSlot, Ramp(u), Ramp((u - .45) / .55), LampBlend(sec), opacity);
        glDrawArrays(4, 0, 3);
        glFlush();
    }
    public void Dispose()
    {
        if (display != 0)
        {
            EGL_MakeCurrent(display, 0, 0, 0);
            if (surface != 0) EGL_DestroySurface(display, surface);
            if (context != 0) EGL_DestroyContext(display, context);
            EGL_Terminate(display);
        }
        if (device != 0) EGL_ReleaseDeviceANGLE(device);
    }
    [DllImport(Lib, ExactSpelling = true)] static extern nint EGL_CreateDeviceANGLE(int type, nint dev, nint attrs);
    [DllImport(Lib, ExactSpelling = true)] static extern nint EGL_GetPlatformDisplayEXT(int platform, nint native, int* attrs);
    [DllImport(Lib, ExactSpelling = true)] static extern int EGL_Initialize(nint display, int* major, int* minor);
    [DllImport(Lib, ExactSpelling = true)] static extern int EGL_ChooseConfig(nint display, int* attrs, nint* config, int limit, int* count);
    [DllImport(Lib, ExactSpelling = true)] static extern nint EGL_CreateContext(nint d, nint cfg, nint share, int* attrs);
    [DllImport(Lib, ExactSpelling = true)] static extern nint EGL_CreatePbufferFromClientBuffer(nint d, int type, nint tex, nint cfg, int* attrs);
    [DllImport(Lib, ExactSpelling = true)] static extern int EGL_MakeCurrent(nint d, nint draw, nint read, nint ctx);
    [DllImport(Lib, ExactSpelling = true)] static extern int EGL_GetError();
    [DllImport(Lib, ExactSpelling = true)] static extern int EGL_ReleaseDeviceANGLE(nint device);
    [DllImport(Lib, ExactSpelling = true)] static extern int EGL_Terminate(nint display);
    [DllImport(Lib, ExactSpelling = true)] static extern int EGL_DestroyContext(nint d, nint c);
    [DllImport(Lib, ExactSpelling = true)] static extern int EGL_DestroySurface(nint d, nint s);
    [DllImport(Lib, ExactSpelling = true)] static extern uint glCreateShader(uint type);
    [DllImport(Lib, ExactSpelling = true)] static extern void glShaderSource(uint shader, int count, byte** data, int* sizes);
    [DllImport(Lib, ExactSpelling = true)] static extern void glCompileShader(uint shader);
    [DllImport(Lib, ExactSpelling = true)] static extern void glGetShaderiv(uint shader, uint name, int* v);
    [DllImport(Lib, ExactSpelling = true)] static extern void glGetShaderInfoLog(uint shader, int size, int* n, byte* p);
    [DllImport(Lib, ExactSpelling = true)] static extern void glDeleteShader(uint shader);
    [DllImport(Lib, ExactSpelling = true)] static extern uint glCreateProgram();
    [DllImport(Lib, ExactSpelling = true)] static extern void glAttachShader(uint program, uint shader);
    [DllImport(Lib, ExactSpelling = true)] static extern void glBindAttribLocation(uint p, uint location, string name);
    [DllImport(Lib, ExactSpelling = true)] static extern void glLinkProgram(uint p);
    [DllImport(Lib, ExactSpelling = true)] static extern void glUseProgram(uint p);
    [DllImport(Lib, ExactSpelling = true)] static extern void glGetProgramiv(uint p, uint name, int* v);
    [DllImport(Lib, ExactSpelling = true)] static extern void glGenBuffers(int n, uint* id);
    [DllImport(Lib, ExactSpelling = true)] static extern void glBindBuffer(uint target, uint id);
    [DllImport(Lib, ExactSpelling = true)] static extern void glBufferData(uint target, nint size, nint data, uint usage);
    [DllImport(Lib, ExactSpelling = true)] static extern void glVertexAttribPointer(uint loc, int size, uint type, byte normal, int stride, nint addr);
    [DllImport(Lib, ExactSpelling = true)] static extern void glEnableVertexAttribArray(uint location);
    [DllImport(Lib, ExactSpelling = true)] static extern void glViewport(int x, int y, int w, int h);
    [DllImport(Lib, ExactSpelling = true)] static extern int glGetUniformLocation(uint p, string name);
    [DllImport(Lib, ExactSpelling = true)] static extern void glUniform1f(int i, float x);
    [DllImport(Lib, ExactSpelling = true)] static extern void glUniform2f(int i, float x, float y);
    [DllImport(Lib, ExactSpelling = true)] static extern void glUniform4f(int i, float x, float y, float z, float w);
    [DllImport(Lib, ExactSpelling = true)] static extern void glDrawArrays(uint mode, int first, int count);
    [DllImport(Lib, ExactSpelling = true)] static extern void glFlush();
    [DllImport(Lib, ExactSpelling = true)] static extern uint glGetError();
}

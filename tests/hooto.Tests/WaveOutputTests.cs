using Hooto.Lighting;
using Hooto.Settings;

namespace Hooto.Tests;

public sealed class WaveOutputTests
{
    private sealed class Surface : IWaveSurface
    {
        public bool Visible { get; private set; }
        public bool Disposed { get; private set; }
        public bool Fail { get; set; }
        public GlowMotion? Last { get; private set; }
        public int Color { get; private set; }
        public void Draw(GlowMotion motion, int rgb)
        {
            Assert.False(Disposed);
            if (Fail) throw new InvalidOperationException("device lost");
            Last = motion;
            Color = rgb;
        }
        public void Show() => Visible = true;
        public void Hide() => Visible = false;
        public void Dispose() { Hide(); Disposed = true; }
    }

    [Theory]
    [InlineData(true, false, 60)]
    [InlineData(true, true, 60)]
    [InlineData(false, false, 30)]
    [InlineData(false, true, 30)]
    public void StyleIsIndependentOfHardware(bool hardware, bool full, int fps)
    {
        var style = full ? GlowStyle.FullEdge : GlowStyle.TopPulse;
        var wave = new Surface();
        using var output = new WaveOutput(_ => hardware ? wave : throw new NotSupportedException(),
            _ => !hardware ? wave : throw new InvalidOperationException());
        output.Prepare(new Rectangle(0, 0, 1920, 1080));
        foreach (double time in new[] { .5, 12, 20, 27, 30, 100 })
        {
            var frame = GlowMotion.At(time, style, .7);
            output.Draw(frame, 0x123456);
            output.Show();
            Assert.Equal(fps, output.FrameRate);
            Assert.Equal(full || time < 30, wave.Visible);
            Assert.Equal(!full && time >= 30, wave.Disposed);
            if (wave.Visible) Assert.Equal(frame, wave.Last);
        }
    }

    [Fact]
    public void DeviceLossContinuesSameFrameThroughHideAndStyleChanges()
    {
        var device = new Surface();
        var replacement = new Surface();
        int attempts = 0;
        using var output = new WaveOutput(_ => { ++attempts; return device; }, _ => replacement = new Surface());
        output.Prepare(new Rectangle(0, 0, 1920, 1080));
        output.Draw(GlowMotion.At(2, GlowStyle.FullEdge), 0);
        output.Show();
        device.Fail = true;
        var active = GlowMotion.At(72, GlowStyle.FullEdge, .8);
        output.Draw(active, 0x112233);
        output.Show();
        Assert.True(device.Disposed);
        Assert.True(replacement.Visible);
        Assert.Equal(active, replacement.Last);
        Assert.Equal(0x112233, replacement.Color);
        output.Hide();
        Assert.False(replacement.Visible);
        output.Draw(GlowMotion.At(75, GlowStyle.TopPulse), 0);
        Assert.True(replacement.Disposed);
        output.Draw(GlowMotion.At(76, GlowStyle.FullEdge), 0xabcdef);
        output.Show();
        Assert.True(replacement.Visible);
        Assert.Equal(76, replacement.Last!.Value.Seconds);
        Assert.Equal(0xabcdef, replacement.Color);
        Assert.Equal(30, output.FrameRate);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void SoftwareWaveMovesOnEveryEdgeAndRespondsToVoice()
    {
        const int w = 384, h = 216;
        int[] Image(double time, double level)
        {
            var pixels = new int[w * h];
            SoftwareWave.Rasterize(pixels, w, h, GlowMotion.Radius(w * 5, h * 5),
                GlowMotion.At(time, GlowStyle.FullEdge, level), 0x00997e);
            return pixels;
        }
        var quiet = Image(60, 0);
        var loud = Image(60, 1);
        var sequence = Enumerable.Range(1, 10).Select(i => Image(60 + i / 10.0, 0)).ToArray();
        Assert.Equal(0, loud[(h / 2) * w + w / 2]);
        foreach (var i in new[] { w / 2, (h - 1) * w + w / 2, w * (h / 2), w * (h / 2 + 1) - 1 })
        {
            Assert.True((loud[i] >>> 24) > (quiet[i] >>> 24));
            Assert.True(sequence.Select(frame => frame[i] >>> 24).Distinct().Count() > 3);
        }
        Assert.Contains(Image(.3, 0).Skip(w * 40).Take(w * (h - 80)), pixel => pixel != 0);
    }
}

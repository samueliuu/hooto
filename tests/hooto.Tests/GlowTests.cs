using Hooto.Audio;
using Hooto.Lighting;
using Hooto.Settings;

namespace Hooto.Tests;

public sealed class GlowTests
{
    [Fact]
    public void ExistingSettingsPickTealAndTurningOffPreservesTheRandomColor()
    {
        var dir = Directory.CreateTempSubdirectory("hooto-glow-");
        var file = Path.Combine(dir.FullName, "settings.json");
        File.WriteAllText(file, """{"Mode":"Universal","Preferences":{"AltTakeover":true},"Theme":"Dark"}""");
        var store = new SettingsStore(file);
        var original = store.Load();
        Assert.True(original.Preferences.AltTakeover);
        Assert.True(original.Glow.Enabled);
        Assert.Equal(0x00997E, original.Glow.Rgb);
        Assert.Equal(GlowStyle.TopPulse, original.Glow.Style);
        var changed = original with { Glow = new GlowOptions(false, 5, 0x518782, GlowStyle.FullEdge) };
        store.Save(changed);
        var result = store.Load();
        Assert.Equal(changed, result);
        Assert.Equal(0x518782, result.Glow.Rgb);
        Assert.Equal(0x00997E, (result.Glow with { Enabled = true, Selected = 6 }).Rgb);
    }

    [Fact]
    public void LegacyCustomRgbIsIgnoredAndNotSerializedOnSave()
    {
        var dir = Directory.CreateTempSubdirectory("hooto-glow-legacy-");
        var file = Path.Combine(dir.FullName, "settings.json");
        File.WriteAllText(file, """{"Mode":"Universal","Preferences":{"AltTakeover":true},"Glow":{"Enabled":false,"Selected":5,"RandomRgb":5343106,"CustomRgb":8463188}}""");
        var store = new SettingsStore(file);
        var loaded = store.Load();
        Assert.Equal(new GlowOptions(false, 5, 0x518782), loaded.Glow);
        Assert.Equal(0x518782, loaded.Glow.Rgb);
        Assert.True(loaded.Preferences.AltTakeover);

        store.Save(loaded);
        Assert.DoesNotContain("CustomRgb", File.ReadAllText(file));
        Assert.Equal(loaded, store.Load());
    }

    [Fact]
    public void UnknownStyleDoesNotResetOtherPreferences()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("hooto-glow-").FullName, "settings.json");
        File.WriteAllText(file, """{"Mode":"Universal","Preferences":{},"Glow":{"Style":"future","Selected":2,"Enabled":false}}""");
        Assert.Equal(new GlowOptions(false, 2), new SettingsStore(file).Load().Glow);
    }

    [Fact]
    public void TopLightTakesOverGradually()
    {
        static GlowMotion At(double time) => GlowMotion.At(time, GlowStyle.TopPulse, 1);
        Assert.Equal(0f, At(15).Gather);
        Assert.Equal(1f, At(15).EdgePulse);
        Assert.Equal(.5f, At(20).EdgePulse);
        Assert.Equal(.5f, At(20).TopPulse);
        Assert.Equal(0f, At(25).EdgePulse);
        Assert.Equal(1f, At(25).TopPulse);
        Assert.Equal(0f, At(25).Lamp);
        Assert.Equal(.5f, At(27.5).Lamp);
        Assert.Equal(1f, At(30).Lamp);
        Assert.Equal(1f, At(7200).Lamp);
    }

    [Fact]
    public void WaveRemainsInMotionAndReactsWithoutReplayingEntry()
    {
        foreach (var t in new[] { 0, .5, 1.15, 2, 15 })
            Assert.Equal(GlowMotion.At(t, GlowStyle.TopPulse, 1), GlowMotion.At(t, GlowStyle.FullEdge, 1));
        Assert.Equal(0, GlowMotion.At(1, GlowStyle.FullEdge, 1).Voice);
        foreach (var t in new[] { 20, 27, 30, 90, 7200 })
        {
            var quiet = GlowMotion.At(t, GlowStyle.FullEdge);
            var loud = GlowMotion.At(t, GlowStyle.FullEdge, 1);
            Assert.Equal(t, loud.Travel);
            Assert.Equal(0, loud.Gather);
            Assert.Equal(0, loud.Lamp);
            Assert.Equal(0, loud.WaveAlpha);
            Assert.True(loud.HaloWidth > quiet.HaloWidth && loud.Boost > quiet.Boost);
            Assert.Equal(loud.Travel, quiet.Travel);
        }
    }

    [Fact]
    public void VoiceStrengthIgnoresNoiseAndDecaysAfterSpeech()
    {
        int release = 0;
        var frame = new short[512];
        Array.Fill(frame, (short)1000);
        Assert.Equal(0, VoiceMonitor.Strength(frame, .1, ref release));
        double soft = VoiceMonitor.Strength(frame, .9, ref release);
        Array.Fill(frame, (short)9000);
        double loud = VoiceMonitor.Strength(frame, .9, ref release);
        Assert.True(soft > 0 && loud > soft && loud <= 1);
        for (int i = 0; i < 6; ++i)
        {
            var next = VoiceMonitor.Strength(frame, 0, ref release);
            Assert.True(next < loud);
            loud = next;
        }
        Assert.Equal(0, loud);
    }
}

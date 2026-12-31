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
        var changed = original with { Glow = new GlowOptions(false, 5, 0x518782) };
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
    public void TopLightTakesOverGradually()
    {
        Assert.Equal(0f, GlowFrame.LampBlend(25));
        Assert.Equal(.5f, GlowFrame.LampBlend(27.5));
        Assert.Equal(1f, GlowFrame.LampBlend(30));
        Assert.Equal(1f, GlowFrame.LampBlend(7200));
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

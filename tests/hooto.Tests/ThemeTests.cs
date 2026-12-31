using System.Text.Json;
using Hooto.Core;
using Hooto.Settings;

namespace Hooto.Tests;

public sealed class ThemeTests
{
    [Theory]
    [InlineData(nameof(AppTheme.System))]
    [InlineData(nameof(AppTheme.Light))]
    [InlineData(nameof(AppTheme.Dark))]
    public void ThemePersistsAsStringAndRoundTrips(string themeName)
    {
        var theme = Enum.Parse<AppTheme>(themeName);
        string path = NewPath();
        var store = new SettingsStore(path);
        var saved = Options.Default with { Theme = theme };

        store.Save(saved);

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(JsonValueKind.String, document.RootElement.GetProperty("Theme").ValueKind);
        Assert.Equal(theme.ToString(), document.RootElement.GetProperty("Theme").GetString());
        Assert.Equal(saved, store.Load());
    }

    [Fact]
    public void OldFileWithoutThemeDefaultsToSystemAndKeepsPreferences()
    {
        string path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            {
              "Mode": "Hex",
              "Preferences": {
                "Yolo": false,
                "Sounds": false,
                "SilenceSeconds": 7,
                "IdleMinutes": 25,
                "AltTakeover": true
              },
              "AutoListen": true,
              "Hotkey": "Pause",
              "Chinese": false
            }
            """);

        var loaded = new SettingsStore(path).Load();

        Assert.Equal(AppTheme.System, loaded.Theme);
        Assert.Equal(new Options(Mode.Hex, new Preferences(false, false, 7, 25, true),
            AutoListen: true, Hotkey: Hotkey.Pause, Chinese: false), loaded);
    }

    [Theory]
    [InlineData("\"Sepia\"")]
    [InlineData("\"99\"")]
    [InlineData("99")]
    [InlineData("null")]
    public void UnknownThemeFallsBackToSystemWithoutLosingPreferences(string themeJson)
    {
        string path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $$"""
            {
              "Mode": "Hex",
              "Preferences": {
                "Yolo": false,
                "Sounds": false,
                "SilenceSeconds": 7,
                "IdleMinutes": 25,
                "AltTakeover": true
              },
              "AutoListen": true,
              "Hotkey": "Pause",
              "Chinese": false,
              "Theme": {{themeJson}}
            }
            """);

        var loaded = new SettingsStore(path).Load();

        Assert.Equal(AppTheme.System, loaded.Theme);
        Assert.Equal(new Options(Mode.Hex, new Preferences(false, false, 7, 25, true),
            AutoListen: true, Hotkey: Hotkey.Pause, Chinese: false), loaded);
    }

    [Theory]
    [InlineData(nameof(AppTheme.System), false, false)]
    [InlineData(nameof(AppTheme.System), true, true)]
    [InlineData(nameof(AppTheme.Light), false, false)]
    [InlineData(nameof(AppTheme.Light), true, false)]
    [InlineData(nameof(AppTheme.Dark), false, true)]
    [InlineData(nameof(AppTheme.Dark), true, true)]
    public void IsDarkFollowsThemeAndSystemSetting(string themeName, bool systemDark, bool expected)
    {
        var theme = Enum.Parse<AppTheme>(themeName);
        var options = Options.Default with { Theme = theme };

        Assert.Equal(expected, options.IsDark(systemDark));
    }

    private static string NewPath() =>
        Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "settings.json");
}

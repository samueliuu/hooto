using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using Hooto.Core;

namespace Hooto.Settings;

internal enum Hotkey { RightCtrl, RightShift, Pause }
internal enum AppTheme { System, Light, Dark }
internal enum MouseKey { None, Middle, X1, X2 }

internal sealed record Options(Mode Mode, Preferences Preferences, bool AutoListen = false,
    Hotkey Hotkey = Hotkey.RightCtrl, bool Chinese = true,
    Shortcut? ControlKey = null, Shortcut? DictationKey = null, AppTheme Theme = AppTheme.System)
{
    public static Options Default => new(Mode.Universal, new Preferences());
    public GlowOptions Glow { get; init; } = new();
    public MouseKey MouseKey { get; init; } = MouseKey.None;
    public bool AutoUpdate { get; init; } = true;
    public bool StartupInitialized { get; init; }
    public string? PendingUpdateVersion { get; init; }
    public bool PendingResumeListening { get; init; }
    public string? FailedUpdateVersion { get; init; }
    internal Shortcut Control => ControlKey ?? Shortcut.FromLegacy(Hotkey);
    internal Shortcut Dictation => DictationKey ?? Shortcut.DictationDefault;
    internal bool IsDark(bool systemDark) => Theme switch
    {
        AppTheme.Light => false,
        AppTheme.Dark => true,
        _ => systemDark
    };

    internal Options Bind(bool control, Shortcut key) => control
        ? this with { ControlKey = key, Hotkey = Hotkey.RightCtrl }
        : this with { DictationKey = key };
}

internal sealed class SettingsStore(string file, string? legacy = null)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<Mode>(), new JsonStringEnumConverter<Hotkey>(),
            new JsonStringEnumConverter<Keys>(), new NamedEnumConverter<AppTheme>(), new NamedEnumConverter<MouseKey>(),
            new NamedEnumConverter<GlowStyle>() }
    };

    internal static string Local =>
        Environment.GetEnvironmentVariable("HOOTO_LOCALAPPDATA") is { Length: > 0 } custom
            ? custom
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static bool IsTestEnvironment =>
        Environment.GetEnvironmentVariable("HOOTO_TEST_HOME") is { Length: > 0 };
    internal static string Folder
    {
        get
        {
            if (Environment.GetEnvironmentVariable("HOOTO_TEST_HOME") is { Length: > 0 } testHome) return testHome;
            return Path.Combine(Local, Updates.ManagedUpdate.IsManagedInstall ? "hooto" : "hooto-dev");
        }
    }
    internal static SettingsStore ForUser() => new(Path.Combine(Folder, "settings.json"));

    private sealed class NamedEnumConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String)
            {
                reader.Skip();
                return default;
            }

            string? name = reader.GetString();
            return name is not null
                && Enum.TryParse<T>(name, ignoreCase: true, out var value)
                && Enum.IsDefined(value)
                && string.Equals(value.ToString(), name, StringComparison.OrdinalIgnoreCase)
                ? value
                : default;
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }

    internal Options Load()
    {
        string? source = File.Exists(file) ? file : legacy;
        if (source is null || !File.Exists(source)) return Options.Default;
        try
        {
            var settings = JsonSerializer.Deserialize<Options>(File.ReadAllBytes(source), Json);
            if (settings?.Preferences is null || !Enum.IsDefined(settings.Mode)) return Options.Default;
            settings.Preferences.Validate();
            if (settings.Glow is null) settings = settings with { Glow = new() };
            if (!Enum.IsDefined(settings.Hotkey)) settings = settings with { Hotkey = Hotkey.RightCtrl };
            if (!settings.Control.IsValid || !settings.Dictation.IsValid || settings.Control.Conflicts(settings.Dictation))
                settings = settings with { Hotkey = Hotkey.RightCtrl, ControlKey = null, DictationKey = null };
            return settings;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Options.Default;
        }
    }

    internal void Save(Options value)
    {
        value.Preferences.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(value, Json));
        File.Move(file + ".tmp", file, overwrite: true);
    }
}

internal static class Startup
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string Name =>
        Environment.GetEnvironmentVariable("HOOTO_RUN_VALUE_NAME") is { Length: > 0 } custom
            ? custom
            : "hooto";
    private static bool? memoryEnabled;

    private static bool Isolated =>
        SettingsStore.IsTestEnvironment ||
        (!Updates.ManagedUpdate.IsManagedInstall && Name == "hooto");

    internal static bool Enabled
    {
        get
        {
            if (Isolated) return memoryEnabled ?? false;
            using var key = Registry.CurrentUser.OpenSubKey(Run);
            return key?.GetValue(Name) is string;
        }
        set
        {
            if (Isolated)
            {
                memoryEnabled = value;
                return;
            }
            using var key = Registry.CurrentUser.CreateSubKey(Run);
            if (value) key.SetValue(Name, $"\"{Environment.ProcessPath ?? Application.ExecutablePath}\"");
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

}

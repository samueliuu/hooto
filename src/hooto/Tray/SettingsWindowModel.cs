using Hooto.Core;
using Hooto.Settings;

namespace Hooto.Tray;

internal sealed record SettingsView(Options Options, bool Chinese, bool Startup, FaceState Face,
    string ControlKey, string DictationKey, bool CanHold, UsageView Usage, bool Dark = false,
    string? UpdateStatus = null);
internal sealed record SettingsActions(Action<Signal> Post, Action<bool> Login, Action<bool> AutoListen,
    Action<bool> Language, Action<bool, bool> Shortcut, Action CheckUpdate, Action<AppTheme> Theme,
    Action<GlowOptions>? Glow = null, Action<MouseKey>? MouseControl = null, Action<bool>? AutoUpdate = null);

using System.Diagnostics;
using System.Media;
using Microsoft.Win32;
using Hooto.Core;
using Hooto.Runtime;
using Hooto.Settings;
using Shortcut = Hooto.Settings.Shortcut;
using Hooto.Windows;

namespace Hooto.Tray;

internal sealed partial class TrayApp : ApplicationContext
{
    private readonly SettingsStore store = SettingsStore.ForUser();
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly Face face = new();
    private readonly NotifyIcon icon = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 80 };
    private readonly Dictionary<Cue, SoundPlayer> players = [];
    private readonly TrayMenu menu;
    private readonly RawInputWindow raw;
    private readonly MouseControlHook mouse;
    private readonly RightAltHook alt;
    private readonly Controller controller;
    private readonly Lighting.GlowHost glow;
    private readonly WindowsKeys keyboard = new();
    private readonly UsageTracker usage = new(Path.Combine(SettingsStore.Folder, "usage.json"));
    private SettingsWindow? settings;
    private long nextRefresh;
    private long nextSave = 60000;
    private bool recordingShortcut;
    private bool startup;
    private bool systemDark = ReadSystemDark();
    private bool Dark => options.IsDark(systemDark);
    private Options options;
    internal Options Options => options;

    internal void ConfirmStartupUpdate()
    {
        string? pending = options.PendingUpdateVersion;
        if (string.IsNullOrEmpty(pending)) return;
        bool success = Updates.ManagedUpdate.IsUpgradeSuccess(pending, Updates.Release.Current);
        Save(options with
        {
            PendingUpdateVersion = null,
            PendingResumeListening = false,
            FailedUpdateVersion = success ? null : pending
        });
        if (success) _ = ReportUpdatedAsync();
    }

    private async Task ReportUpdatedAsync()
    {
        await Task.Delay(1500);
        ShowUpdatedBalloon();
    }

    internal void PrepareCloseForUpdate()
    {
        timer.Stop();
        settings?.Hide();
        icon.Visible = false;
        appearance = FaceState.Off;
        UpdateGlow();
        if (options.Preferences.Sounds && players.TryGetValue(Cue.Closed, out var player))
        {
            try { player.PlaySync(); }
            catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException) { }
        }
    }
    private Phase phase;
    private bool manual;
    private bool recovering;
    private bool closing;
    private FaceState appearance = FaceState.Off;
    private bool quitting;
    private bool disposed;

    internal TrayApp(SynchronizationContext ui)
    {
        options = store.Load();
        RecordingWindows.RestoreAfterInterruption();
        keyboard.Dictation = options.Dictation;
        controller = DesktopController.Create(options.Mode, options.Preferences,
            TimeSpan.FromMilliseconds(SystemInformation.DoubleClickTime),
            (state, sound) => ui.Post(_ => Apply(state, sound), null), keyboard);
        glow = new(() => controller.VoiceLevel);
        void OnControl(Gesture gesture)
        {
            if (!recordingShortcut) Post(new User(gesture));
        }
        var controls = new ControlGestures(OnControl);
        raw = new RawInputWindow(controls.Keyboard);
        mouse = new MouseControlHook(controls.Mouse);
        try { mouse.Select(options.MouseKey); }
        catch (System.ComponentModel.Win32Exception e)
        {
            controller.Diagnostics?.Report($"MouseControl {FaultLog.Code(e)}");
            options = options with { MouseKey = MouseKey.None };
        }
        alt = new RightAltHook(Post) { Dictation = options.Dictation };
        raw.SelectHotkey(options.Control);
        menu = new TrayMenu(face,
            () => new MenuState(options.Chinese, appearance, options.Control.Label(options.Chinese), usage.Read().Current, Dark, elapsed.Elapsed.TotalSeconds, recovering),
            () => Post(new User(Gesture.TrayToggle)), ShowSettings, Quit);
        icon.ContextMenuStrip = menu;
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Post(new User(Gesture.TrayToggle));
        };
        foreach (var cue in Enum.GetValues<Cue>())
        {
            var player = new SoundPlayer(Path.Combine(AppContext.BaseDirectory, "Tray", "Sounds", $"{cue}.wav"));
            try { player.Load(); players.Add(cue, player); }
            catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException)
            {
                player.Dispose();
            }
        }
        SystemEvents.PowerModeChanged += PowerChanged;
        SystemEvents.UserPreferenceChanged += PreferenceChanged;
        timer.Tick += (_, _) =>
        {
            RefreshIcon();
            PollUpdates();
            if (elapsed.ElapsedMilliseconds >= nextRefresh && settings is { Visible: true })
                RefreshSettings();
            if (elapsed.ElapsedMilliseconds >= nextSave)
            {
                nextSave = elapsed.ElapsedMilliseconds + 60000;
                usage.Checkpoint();
            }
        };
        RefreshIcon();
        icon.Visible = true;
        timer.Start();
        UpdateGlow();
        bool resumed = options.PendingResumeListening &&
            Updates.ManagedUpdate.IsUpgradeSuccess(options.PendingUpdateVersion, Updates.Release.Current);
        if (resumed) Post(new User(Gesture.Hotkey));
        else if (options.AutoListen) Post(new User(Gesture.AutoStart));
    }

    private void Post(Signal signal)
    {
        if (!quitting) controller.Post(signal);
    }

    private void Quit()
    {
        if (quitting) return;
        quitting = true;
        UpdateGlow();
        controller.Post(new User(Gesture.Exit));
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) usage.Suspend();
        if (e.Mode == PowerModes.Resume) usage.Resume();
    }

    private static bool ReadSystemDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception e) when (StorageFailure(e)) { return false; }
    }

    private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs args)
    {
        if (disposed || quitting) return;
        bool previous = Dark;
        systemDark = ReadSystemDark();
        if (Dark == previous) return;
        RefreshSettings();
        menu.RefreshState();
    }

    private string Text(string zh, string en) => options.Chinese ? zh : en;

    private SettingsView View() => new(options, options.Chinese, startup, appearance,
        options.Control.Label(options.Chinese), options.Dictation.Label(options.Chinese),
        options.Control == Shortcut.ControlDefault, usage.Read(), Dark, UpdateStatus);

    internal void ShowSettings()
    {
        if (quitting) return;
        try { startup = Startup.Enabled; }
        catch (Exception e) when (StorageFailure(e)) { ShowFault("ReadStartup", e); }
        if (settings is null || settings.IsDisposed)
        {
            settings = new SettingsWindow(View(), new SettingsActions(Post, ChangeStartup,
                value => Save(options with { AutoListen = value }),
                value => Save(options with { Chinese = value }), ChangeShortcut,
                CheckUpdates,
                theme => { Save(options with { Theme = theme }); menu.RefreshState(); },
                value => Save(options with { Glow = value }), ChangeMouseControl, SetAutoUpdate));
            settings.FormClosed += (_, _) => settings = null;
            settings.StartPosition = FormStartPosition.CenterScreen;
            settings.AnimateFace(elapsed.Elapsed.TotalSeconds);
            settings.Show();
        }
        if (settings.WindowState == FormWindowState.Minimized) settings.WindowState = FormWindowState.Normal;
        RefreshSettings();
        settings.Activate();
    }

    private void RefreshSettings()
    {
        nextRefresh = elapsed.ElapsedMilliseconds + 1000;
        if (settings is { IsDisposed: false }) settings.RefreshState(View());
    }

    private void Notice(string message)
    {
        using var dialog = new SettingsDialog(options.Chinese, Dark, null, message, canCancel: false);
        dialog.ShowDialog(settings);
    }

    private bool CanChangeShortcut()
    {
        if (recovering || phase is not (Phase.Off or Phase.Fault))
        {
            Notice(Text("请先停止听写，再修改快捷键。","Stop dictation before changing shortcuts."));
            return false;
        }
        return true;
    }

    private void ChangeMouseControl(MouseKey key)
    {
        if (options.MouseKey == key || !CanChangeShortcut()) return;
        try { mouse.Select(key); }
        catch (System.ComponentModel.Win32Exception e)
        {
            controller.Diagnostics?.Report($"MouseControl {FaultLog.Code(e)}");
            Notice(Text("无法设置鼠标按键。","Could not set the mouse button."));
            return;
        }
        Save(options with { MouseKey = key });
    }

    private void ChangeShortcut(bool control, bool reset)
    {
        if (!CanChangeShortcut()) return;
        Shortcut key = control ? Shortcut.ControlDefault : Shortcut.DictationDefault;
        Shortcut other = control ? options.Dictation : options.Control;
        if (!reset)
        {
            recordingShortcut = true;
            try
            {
                using var dialog = new ShortcutDialog(options.Chinese, other, Dark);
                if (dialog.ShowDialog(settings) != DialogResult.OK || dialog.Value == null) return;
                key = dialog.Value;
            }
            finally { recordingShortcut = false; }
        }
        if (key.Conflicts(other))
        {
            Notice(Text("两个快捷键不能冲突。","Choose two different shortcuts."));
            return;
        }
        Save(options.Bind(control, key));
        raw.SelectHotkey(options.Control);
        alt.Dictation = keyboard.Dictation = options.Dictation;
    }

    private static bool StorageFailure(Exception e) =>
        e is UnauthorizedAccessException or System.Security.SecurityException or IOException;

    private void ChangeStartup(bool enable)
    {
        try { Startup.Enabled = enable; startup = Startup.Enabled; }
        catch (Exception e) when (StorageFailure(e))
        {
            Notice(Text("无法修改开机启动设置。","Could not change the startup setting."));
        }
        RefreshSettings();
    }

    private void Save(Options value)
    {
        if (options == value) return;
        options = value;
        try { store.Save(value); }
        catch (Exception e) when (StorageFailure(e)) { ShowFault("SaveSettings", e); }
        UpdateGlow();
        RefreshSettings();
    }

    internal void EnsureStartupDefault()
    {
        if (options.StartupInitialized) return;
        try
        {
            if (!Startup.Enabled) Startup.Enabled = true;
            options = options with { StartupInitialized = true };
            store.Save(options);
            startup = Startup.Enabled;
        }
        catch (Exception e) when (StorageFailure(e)) { ShowFault("SaveSettings", e); }
    }

    internal void ShowUpdatedBalloon()
    {
        if (disposed || quitting || !icon.Visible) return;
        icon.BalloonTipTitle = "hooto";
        icon.BalloonTipText = Text($"已更新到 v{Updates.Release.Current}", $"Updated to v{Updates.Release.Current}");
        icon.BalloonTipIcon = ToolTipIcon.Info;
        try { icon.ShowBalloonTip(3000); }
        catch (Exception e) when (StorageFailure(e)) { }
    }

    private void ShowFault(string source, Exception error)
    {
        appearance = FaceState.Fault;
        controller.Diagnostics?.Report($"{phase} {source} {FaultLog.Code(error)}");
    }

    private void UpdateGlow() => glow.Update(!quitting && appearance == FaceState.On,
        !manual && !closing, options.Glow);

    internal static FaceState Appearance(Phase phase, FaceState previous) => phase switch
    {
        Phase.Fault => FaceState.Fault,
        Phase.Off => FaceState.Off,
        Phase.Listening => FaceState.On,
        _ => previous == FaceState.On ? FaceState.On : FaceState.Off
    };

    internal static FaceState Appearance(Snapshot state, FaceState previous) => state switch
    {
        { Phase: Phase.Fault } or { Recovering: true } => FaceState.Fault,
        { StandbyPending: true } => FaceState.Off,
        _ => Appearance(state.Phase, previous)
    };

    private async void Apply(Snapshot state, Cue? sound)
    {
        if (disposed) return;
        phase = state.Phase;
        if (phase != Phase.Finishing) manual = state.Manual;
        recovering = state.Recovering;
        closing = state.Closing;
        appearance = Appearance(state, appearance);
        if (!alt.Update(state)) ShowFault("TakeoverHook", new System.ComponentModel.Win32Exception());
        Save(options with { Mode = state.Mode, Preferences = state.Preferences });
        usage.SetActive(appearance == FaceState.On);
        RefreshIcon();
        RefreshSettings();
        if (!quitting && sound is { } cue && players.TryGetValue(cue, out var player))
        {
            try { player.Play(); }
            catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException)
            {
                ShowFault("PlaySound", e);
            }
        }
        UpdateGlow();
        if (state.Exiting)
        {
            await controller.DisposeAsync();
            ExitThread();
        }
    }

    private void RefreshIcon()
    {
        raw.FlushActivity(recovering || phase is Phase.Starting or Phase.Listening or Phase.Finishing);
        var seconds = elapsed.Elapsed.TotalSeconds;
        var frame = face.Frame(appearance, seconds);
        if (!ReferenceEquals(icon.Icon, frame))
        {
            icon.Icon = frame;
            settings?.AnimateFace(seconds);
        }
        if (menu.Visible) menu.RefreshState();
        string text = appearance switch
        {
            FaceState.Fault when recovering => Text("hooto · 正在恢复", "hooto: recovering…"),
            FaceState.Fault => Text("hooto · 异常", "hooto: error"),
            FaceState.Off => Text("hooto · 待机", "hooto: standby"),
            _ when manual => Text("hooto · 手动接管", "hooto: manual"),
            _ => phase == Phase.Finishing ? Text("hooto · 识别中", "hooto: transcribing…")
                : Text("hooto · 听写中", "hooto: listening")
        };
        if (icon.Text != text) icon.Text = text;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            updateCancellation.Cancel();
            updateCancellation.Dispose();
            updateClient.Dispose();
            SystemEvents.PowerModeChanged -= PowerChanged;
            SystemEvents.UserPreferenceChanged -= PreferenceChanged;
            timer.Dispose();
            glow.Dispose();
            settings?.Dispose();
            usage.Dispose();
            alt.Dispose();
            mouse.Dispose();
            raw.Dispose();
            icon.Visible = false;
            icon.Dispose();
            menu.Dispose();
            face.Dispose();
            foreach (var player in players.Values) player.Dispose();
        }
        base.Dispose(disposing);
    }
}

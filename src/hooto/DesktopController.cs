using Hooto.Audio;
using Hooto.Core;
using Hooto.Input;
using Hooto.Runtime;
using Hooto.Settings;
using Hooto.Windows;

namespace Hooto;

public static class DesktopController
{
    public static Controller Create(Mode mode, Preferences preferences, TimeSpan doubleClick,
        Action<Snapshot, Cue?> publish) => Create(mode, preferences, doubleClick, publish, new WindowsKeys());

    internal static Controller Create(Mode mode, Preferences preferences, TimeSpan doubleClick,
        Action<Snapshot, Cue?> publish, IKeyboard keys)
    {
        var ui = SynchronizationContext.Current ??
            throw new InvalidOperationException("Create on the running Windows Forms message loop.");
        Controller? controller = null;
        var windows = new RecordingWindows(ui);
        var input = new InputDriver(signal => controller!.Post(signal), keys,
            windows.OpenAsync, HexClient.Connect);
        controller = new Controller(mode, preferences, doubleClick, input, publish, microphone: new VoiceMonitor())
        {
            Diagnostics = new FaultLog(Path.Combine(SettingsStore.Folder, "faults.log"))
        };
        return controller;
    }
}

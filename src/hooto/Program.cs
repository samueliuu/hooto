using Hooto.Tray;
using Hooto.Updates;

namespace Hooto;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool managed = ManagedUpdate.IsManagedInstall;
        using var instance = new Mutex(false, managed ? @"Local\hooto.instance" : @"Local\hooto.dev", out bool first);
        if (!first) return 0;
        ApplicationConfiguration.Initialize();
        using var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        using var app = new TrayApp(ui);
        if (managed)
        {
            app.EnsureStartupDefault();
            app.ConfirmStartupUpdate();
            Releases.CleanupStale(TimeSpan.FromHours(1));
            _ = Releases.CleanupAfterStartupAsync();
        }
        if (args.Contains("--settings")) ui.Post(_ => app.ShowSettings(), null);
        Application.Run(app);
        return 0;
    }
}

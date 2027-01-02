using Hooto.Tray;
using Hooto.Updates;
using Hooto.Settings;

namespace Hooto;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--apply-update", var pidText, var signal, var workDir, var managedRoot] &&
            int.TryParse(pidText, out int pid) && Guid.TryParseExact(signal, "N", out _))
        {
            return ManagedUpdate.RunHelper(pid, signal, workDir, managedRoot);
        }
        bool managed = ManagedUpdate.IsManagedInstall;
        using var instance = new Mutex(false, managed ? @"Local\hooto.instance" : @"Local\hooto.dev", out bool first);
        if (!first) return 0;
        ApplicationConfiguration.Initialize();
        using var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        using var app = new TrayApp(ui);
        if (managed)
        {
            ManagedUpdate.SweepStaleWork(TimeSpan.FromMinutes(15));
            app.EnsureStartupDefault();
        }
        if (args.Length >= 1 && args[0] == "--update-failed") app.DeferAutoUpdateAfterRollback();
        if (args.Contains("--settings")) ui.Post(_ => app.ShowSettings(), null);
        if (args is ["--updated" or "--update-failed", var id] && Guid.TryParseExact(id, "N", out _))
        {
            ui.Post(async _ =>
            {
                await Task.Delay(2000);
                if (app.IsQuitting) return;
                if (args[0] == "--updated")
                {
                    if (EventWaitHandle.TryOpenExisting(ManagedUpdate.SignalName(id), out var ready))
                        using (ready) ready.Set();
                }
                ui.Post(_ =>
                {
                    app.ShowUpdateResultBubble(args[0] == "--updated");
                }, null);
            }, null);
        }
        Application.Run(app);
        return 0;
    }

}

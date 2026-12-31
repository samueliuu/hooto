using Hooto.Tray;
using Hooto.Updates;

namespace Hooto;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--apply-update", var process, var signal])
        {
            if (int.TryParse(process, out int pid) && Guid.TryParseExact(signal, "N", out _))
            {
                try { PortableUpdate.RunHelper(pid, signal); }
                catch (PortableUpdate.RollbackFailure error)
                {
                    Environment.ExitCode = 1;
                    ApplicationConfiguration.Initialize();
                    TrayApp.ShowIncompleteRollback(error.Backup);
                }
                catch (Exception) { Environment.ExitCode = 1; }
            }
            return;
        }
        // Share the single-instance guard with v0.4 during upgrades.
        using var instance = new Mutex(false, @"Local\Sayso.Desktop", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        using var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        using var app = new TrayApp(ui);
        if (args.Contains("--settings")) ui.Post(_ => app.ShowSettings(), null);
        if (args is ["--updated" or "--update-failed", var id, var folder] &&
            Guid.TryParseExact(folder, "N", out _))
        {
            ui.Post(async state =>
            {
                if (args[0] == "--updated" && Guid.TryParseExact(id, "N", out _) &&
                    EventWaitHandle.TryOpenExisting(PortableUpdate.SignalName(id), out var ready))
                {
                    using (ready) ready.Set();
                }
                else if (args[0] == "--update-failed") app.ShowRollback();
                else return;
                await Task.Delay(3000);
                await Task.Run(() => PortableUpdate.Discard(Path.Combine(PortableUpdate.Cache, folder)));
            }, null);
        }
        Application.Run(app);
    }
}

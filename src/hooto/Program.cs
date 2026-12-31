using Hooto.Tray;

namespace Hooto;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Share the single-instance guard with v0.4 during upgrades.
        using var instance = new Mutex(false, @"Local\Sayso.Desktop", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        using var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        using var app = new TrayApp(ui);
        if (args.Contains("--settings")) ui.Post(_ => app.ShowSettings(), null);
        Application.Run(app);
    }
}

using Hooto.Updates;
using System.Diagnostics;

namespace Hooto.Settings;

internal static class SettingsStore
{
    internal static string Folder => Environment.GetEnvironmentVariable("HOOTO_TEST_HOME")
        ?? throw new InvalidOperationException("No test directory");
}

internal static class Program
{
    private static async Task Main(string[] args)
    {
        if (args.Length == 0)
        {
            foreach (var scenario in new[] { "success", "rollback", "busy" })
                await Check(scenario);
            return;
        }

        string home = SettingsStore.Folder;
        string result = Path.Combine(home, "result");
        switch (args)
        {
            case ["--apply-update", var pid, var id]:
                try { PortableUpdate.RunHelper(int.Parse(pid), id); }
                catch (IOException) when (File.Exists(Path.Combine(home, "rollback"))) { }
                finally { File.WriteAllText(Path.Combine(home, "finished"), "done"); }
                break;
            case ["--updated", var signal, _]:
                if (File.Exists(Path.Combine(home, "rollback"))) return;
                using (var ready = EventWaitHandle.OpenExisting(PortableUpdate.SignalName(signal))) ready.Set();
                File.WriteAllText(result, "success");
                break;
            case ["--update-failed", "--settings", _]:
                File.WriteAllText(result, "rollback");
                break;
            case ["--parent", var stage, var scenario]:
                bool ok = await PortableUpdate.HandOff(stage, () => Task.FromResult(scenario != "busy"));
                if (!ok)
                {
                    if (!File.Exists(Path.Combine(home, "finished")))
                        throw new IOException("The cancelled helper did not exit before control returned.");
                    File.WriteAllText(result, "busy");
                }
                break;
            default: throw new ArgumentException();
        }
    }

    private static async Task Check(string scenario)
    {
        string home = Path.Combine(AppContext.BaseDirectory, "runs", Guid.NewGuid().ToString("N"));
        string target = Path.Combine(home, "便携版 hooto");
        string stage = Path.Combine(home, "updates", Guid.NewGuid().ToString("N"), "hooto");
        foreach (var folder in new[] { target, stage })
        {
            Directory.CreateDirectory(folder);
            foreach (string name in new[] { "hooto.exe", "hooto.dll", "hooto.deps.json", "hooto.runtimeconfig.json" })
                File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(folder, name));
            File.WriteAllText(Path.Combine(folder, "version"), folder == target ? "old" : "new");
        }
        File.WriteAllText(Path.Combine(home, scenario), "");
        File.WriteAllText(Path.Combine(target, "personal.txt"), "mine");
        var start = new ProcessStartInfo(Path.Combine(target, "hooto.exe"))
        {
            WorkingDirectory = target, UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "--parent", stage, scenario },
            Environment = { ["HOOTO_TEST_HOME"] = home }
        };
        using var parent = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await parent.WaitForExitAsync(timeout.Token);
        if (parent.ExitCode != 0) throw new IOException($"Parent failed in {scenario}");
        string result = Path.Combine(home, "result");
        var clock = Stopwatch.StartNew();
        while (!File.Exists(result) || !File.Exists(Path.Combine(home, "finished")))
            await Task.Delay(50, timeout.Token);
        if (scenario == "busy" && clock.Elapsed > TimeSpan.FromSeconds(5))
            throw new TimeoutException("The cancelled helper was still holding staged files.");
        if (File.ReadAllText(result) != scenario ||
            File.ReadAllText(Path.Combine(target, "version")) != (scenario == "success" ? "new" : "old") ||
            File.ReadAllText(Path.Combine(target, "personal.txt")) != "mine")
            throw new IOException($"Unexpected outcome in {scenario}");
        Console.WriteLine($"{scenario} passed ({clock.ElapsedMilliseconds} ms after parent exit)");
    }
}

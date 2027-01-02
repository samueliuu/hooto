using System.Diagnostics;
using Hooto.Updates;

namespace Hooto.Settings
{
    internal static class SettingsStore
    {
        internal static string Local =>
            Environment.GetEnvironmentVariable("HOOTO_LOCALAPPDATA") is { Length: > 0 } custom
                ? custom
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    }
}

namespace Hooto.UpdateCheckTests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                foreach (string scenario in new[] { "success", "install-fail", "crash-on-start", "busy" })
                    Check(scenario).GetAwaiter().GetResult();
                return 0;
            }

            string? home = Environment.GetEnvironmentVariable("HOOTO_TEST_HOME");
            switch (args)
            {
                case ["--apply-update", var pid, var id, var workDir, var managedRoot]:
                    if (!string.IsNullOrEmpty(home))
                        File.WriteAllText(Path.Combine(home, "workdir.txt"), workDir);
                    int code = ManagedUpdate.RunHelper(int.Parse(pid), id, workDir, managedRoot);
                    if (!string.IsNullOrEmpty(home))
                        File.WriteAllText(Path.Combine(home, "finished"), code.ToString());
                    return code;

                case ["--updated", var id]:
                    if (Environment.GetEnvironmentVariable("HOOTO_TEST_UPDATE_SCENARIO") == "crash-on-start")
                        return 2;
                    using (var ready = EventWaitHandle.OpenExisting(ManagedUpdate.SignalName(id))) ready.Set();
                    File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "confirmed.flag"), "confirmed");
                    return 0;

                case ["--update-failed", _]:
                    File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "rollback.flag"), "rolled back");
                    return 0;

                case ["--parent", var installerPath, var currentDir, var managedRoot, var scenario, var parentHome]:
                    Environment.SetEnvironmentVariable("HOOTO_TEST_UPDATE_SCENARIO", scenario);
                    Environment.SetEnvironmentVariable("HOOTO_TEST_CONFIRM_TIMEOUT_MS", "2500");
                    bool ok = ManagedUpdate.HandOff(installerPath, currentDir, managedRoot,
                        () => Task.FromResult(scenario != "busy")).GetAwaiter().GetResult();
                    if (!ok)
                    {
                        File.WriteAllText(Path.Combine(parentHome, "result"), scenario);
                        return scenario == "busy" ? 0 : 3;
                    }
                    return scenario == "busy" ? 3 : 0;

                default:
                    throw new ArgumentException("Unexpected arguments: " + string.Join(" ", args));
            }
        }

        private static async Task Check(string scenario)
        {
            string home = Path.Combine(Path.GetTempPath(), "hooto-upcheck-" + Guid.NewGuid().ToString("N"));
            string managedRoot = Path.Combine(home, "Programs", "hooto");
            string currentDir = Path.Combine(managedRoot, "current");
            Process? parent = null;
            try
            {
                Directory.CreateDirectory(currentDir);
                foreach (string name in new[] { "hooto.exe", "hooto.dll", "hooto.deps.json", "hooto.runtimeconfig.json" })
                    File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(currentDir, name));
                File.WriteAllText(Path.Combine(currentDir, "version.txt"), "old");
                File.WriteAllText(Path.Combine(currentDir, "app-code.dll"), "original");
                File.WriteAllText(Path.Combine(currentDir, "personal.txt"), "mine");
                File.WriteAllText(Path.Combine(managedRoot, "unins000.dat"), "uninstaller-old");
                string fakeSetup = Path.Combine(home, "fake-setup.exe");
                File.WriteAllBytes(fakeSetup, [1, 2, 3, 4]);

                var start = new ProcessStartInfo(Path.Combine(currentDir, "hooto.exe"))
                {
                    WorkingDirectory = currentDir,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                foreach (string arg in new[] { "--parent", fakeSetup, currentDir, managedRoot, scenario, home })
                    start.ArgumentList.Add(arg);
                start.Environment["HOOTO_TEST_HOME"] = home;
                start.Environment["HOOTO_TEST_UPDATE_SCENARIO"] = scenario;
                start.Environment["HOOTO_TEST_CONFIRM_TIMEOUT_MS"] = "2500";

                var clock = Stopwatch.StartNew();
                parent = Process.Start(start) ?? throw new IOException($"Failed to start parent for {scenario}");
                using (var parentTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    await parent.WaitForExitAsync(parentTimeout.Token);
                if (parent.ExitCode != 0)
                    throw new IOException($"Parent failed in {scenario} with exit code {parent.ExitCode}");

                string workDirMarker = Path.Combine(home, "workdir.txt");
                await WaitForAsync(() => File.Exists(workDirMarker), TimeSpan.FromSeconds(5), scenario);
                string workDir = File.ReadAllText(workDirMarker).Trim();

                if (scenario == "busy")
                {
                    string resultPath = Path.Combine(home, "result");
                    Require(File.ReadAllText(resultPath) == "busy", "Busy scenario did not record busy result.");
                    RequireOldState(currentDir, managedRoot, expectRollbackFlag: false);
                }
                else if (scenario == "success")
                {
                    string finishedPath = Path.Combine(home, "finished");
                    await WaitForAsync(() =>
                        File.Exists(Path.Combine(currentDir, "confirmed.flag")) &&
                        File.Exists(finishedPath), TimeSpan.FromSeconds(20), scenario);
                    Require(File.ReadAllText(finishedPath) == "0", "Helper did not return 0 on success.");
                    Require(File.ReadAllText(Path.Combine(currentDir, "version.txt")) == "new", "version.txt not updated.");
                    Require(File.Exists(Path.Combine(currentDir, "new-only.dll")), "new-only.dll missing.");
                    Require(File.ReadAllText(Path.Combine(currentDir, "app-code.dll")) == "updated", "app-code.dll not updated.");
                    Require(File.ReadAllText(Path.Combine(currentDir, "personal.txt")) == "mine", "personal.txt lost.");
                    Require(File.ReadAllText(Path.Combine(managedRoot, "unins000.dat")) == "uninstaller-old", "unins000.dat changed.");
                    Require(!File.Exists(Path.Combine(currentDir, "rollback.flag")), "Unexpected rollback.flag.");
                }
                else
                {
                    string rollbackFlag = Path.Combine(currentDir, "rollback.flag");
                    string finishedPath = Path.Combine(home, "finished");
                    await WaitForAsync(() => File.Exists(rollbackFlag) && File.Exists(finishedPath),
                        TimeSpan.FromSeconds(20), scenario);
                    Require(File.ReadAllText(finishedPath) == "1", "Helper did not return 1 on rollback.");
                    Require(File.ReadAllText(rollbackFlag) == "rolled back", "rollback.flag not written by --update-failed.");
                    RequireOldState(currentDir, managedRoot, expectRollbackFlag: true);
                }

                await WaitForAsync(() => !Directory.Exists(workDir) ||
                    !Directory.Exists(Path.Combine(workDir, "backup")), TimeSpan.FromSeconds(10), scenario);
                await WaitForAsync(() => !Directory.Exists(workDir), TimeSpan.FromSeconds(10), scenario);
                Console.WriteLine($"{scenario} passed ({clock.ElapsedMilliseconds} ms)");
            }
            finally
            {
                if (parent is not null)
                {
                    try { if (!parent.HasExited) parent.Kill(entireProcessTree: true); } catch { }
                    parent.Dispose();
                }
                try { if (Directory.Exists(home)) Directory.Delete(home, recursive: true); } catch { }
            }
        }

        private static void RequireOldState(string currentDir, string managedRoot, bool expectRollbackFlag)
        {
            Require(File.ReadAllText(Path.Combine(currentDir, "version.txt")) == "old", "version.txt changed.");
            Require(File.ReadAllText(Path.Combine(currentDir, "app-code.dll")) == "original", "app-code.dll not original.");
            Require(!File.Exists(Path.Combine(currentDir, "new-only.dll")), "new-only.dll should not exist.");
            Require(File.ReadAllText(Path.Combine(currentDir, "personal.txt")) == "mine", "personal.txt changed.");
            Require(File.ReadAllText(Path.Combine(managedRoot, "unins000.dat")) == "uninstaller-old", "unins000.dat changed.");
            Require(File.Exists(Path.Combine(currentDir, "rollback.flag")) == expectRollbackFlag, "rollback.flag mismatch.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new IOException(message);
        }

        private static async Task WaitForAsync(Func<bool> condition, TimeSpan timeout, string scenario)
        {
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                if (clock.Elapsed > timeout) throw new TimeoutException($"Timed out waiting in {scenario}");
                await Task.Delay(100);
            }
        }
    }
}

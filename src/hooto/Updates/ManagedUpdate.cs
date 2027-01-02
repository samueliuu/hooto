using System.Diagnostics;
using System.Runtime.InteropServices;
using Hooto.Settings;

namespace Hooto.Updates;

internal static class ManagedUpdate
{
    internal static string ManagedRoot =>
        Environment.GetEnvironmentVariable("HOOTO_INSTALL_ROOT") is { Length: > 0 } rootOverride
            ? rootOverride : Path.Combine(SettingsStore.Local, "Programs", "hooto");
    internal static string CurrentFolder => Path.Combine(ManagedRoot, "current");

    internal static bool IsManagedInstall
    {
        get
        {
            string baseDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
            string expected = Path.TrimEndingDirectorySeparator(Path.GetFullPath(CurrentFolder));
            return baseDir.Equals(expected, StringComparison.OrdinalIgnoreCase) ||
                baseDir.StartsWith(expected + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static bool CanAutoRestart(bool autoUpdate, bool atRest, bool quitting, TimeSpan idleFor) =>
        autoUpdate && atRest && !quitting && idleFor >= TimeSpan.FromSeconds(5);

    internal static TimeSpan IdleTime
    {
        get
        {
            if (double.TryParse(Environment.GetEnvironmentVariable("HOOTO_TEST_IDLE_SECONDS"), out double seconds))
                return TimeSpan.FromSeconds(seconds);
            var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
            uint elapsed = unchecked((uint)Environment.TickCount - info.dwTime);
            return TimeSpan.FromMilliseconds(elapsed);
        }
    }

    internal static string SignalName(string id) => @"Local\hooto-update-" + id;

    internal static async Task<bool> HandOff(string installerPath, Func<Task<bool>> canExit) =>
        await HandOff(installerPath, CurrentFolder, ManagedRoot, canExit);

    internal static async Task<bool> HandOff(string installerPath, string currentDir, string managedRoot,
        Func<Task<bool>> canExit)
    {
        if (!File.Exists(installerPath) || !Directory.Exists(currentDir)) return false;
        string id = Guid.NewGuid().ToString("N");
        string workDir = Path.Combine(Path.GetTempPath(), "hooto-apply-" + id);
        string helperDir = Path.Combine(workDir, "helper");
        try
        {
            Directory.CreateDirectory(workDir);
            string setupCopy = Path.Combine(workDir, "setup.exe");
            File.Copy(installerPath, setupCopy, overwrite: true);

            CopyTree(AppContext.BaseDirectory, helperDir);
            File.WriteAllText(Path.Combine(workDir, "target.txt"), currentDir);

            using var cancelEvent = new EventWaitHandle(false, EventResetMode.ManualReset, SignalName(id) + "-cancel");
            var info = new ProcessStartInfo(Path.Combine(helperDir, "hooto.exe"))
            {
                WorkingDirectory = helperDir,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            info.ArgumentList.Add("--apply-update");
            info.ArgumentList.Add(Environment.ProcessId.ToString());
            info.ArgumentList.Add(id);
            info.ArgumentList.Add(workDir);
            info.ArgumentList.Add(managedRoot);
            using var helper = Process.Start(info) ?? throw new IOException();

            using var started = new EventWaitHandle(false, EventResetMode.ManualReset, SignalName(id) + "-ready");
            bool helperReady = false;
            for (int i = 0; i < 150; i++)
            {
                if (started.WaitOne(100)) { helperReady = true; break; }
                if (helper.HasExited) break;
            }
            if (!helperReady || helper.HasExited || !await canExit())
            {
                cancelEvent.Set();
                await Task.Run(() => helper.WaitForExit(10000));
                CleanupHelper(workDir);
                return false;
            }
            using (var commit = EventWaitHandle.OpenExisting(SignalName(id) + "-commit")) commit.Set();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            CleanupHelper(workDir);
            return false;
        }
    }

    internal static int RunHelper(int pid, string id, string workDir, string managedRoot)
    {
        string fullWork = Path.GetFullPath(workDir);
        string temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        if (!Guid.TryParseExact(id, "N", out _) ||
            !string.Equals(Path.GetDirectoryName(fullWork), temp, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(fullWork).Equals("hooto-apply-" + id, StringComparison.Ordinal))
            return 1;

        using var cancelEvent = new EventWaitHandle(false, EventResetMode.ManualReset, SignalName(id) + "-cancel");
        using var commit = new EventWaitHandle(false, EventResetMode.ManualReset, SignalName(id) + "-commit");
        using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, SignalName(id) + "-ready")) ready.Set();
        if (WaitHandle.WaitAny([commit, cancelEvent], TimeSpan.FromSeconds(30)) != 0)
        {
            CleanupWorkDir(fullWork);
            ScheduleWorkDirRemoval(fullWork);
            return 1;
        }
        if (cancelEvent.WaitOne(0))
        {
            CleanupWorkDir(fullWork);
            ScheduleWorkDirRemoval(fullWork);
            return 1;
        }

        string currentDir = Path.Combine(Path.GetFullPath(managedRoot), "current");
        if (File.Exists(Path.Combine(fullWork, "target.txt")))
            currentDir = Path.GetFullPath(File.ReadAllText(Path.Combine(fullWork, "target.txt")).Trim());
        managedRoot = Directory.GetParent(currentDir.TrimEnd(Path.DirectorySeparatorChar))?.FullName ?? managedRoot;

        string backup = Path.Combine(fullWork, "backup");
        try
        {
            Backup(currentDir, managedRoot, backup);
            if (!WaitForParentExit(pid, TimeSpan.FromSeconds(30), cancelEvent))
            {
                CleanupWorkDir(fullWork);
                ScheduleWorkDirRemoval(fullWork);
                return 1;
            }

            string? scenario = Environment.GetEnvironmentVariable("HOOTO_TEST_UPDATE_SCENARIO");
            int exitCode = scenario switch
            {
                null => RunInstaller(Path.Combine(fullWork, "setup.exe"), managedRoot),
                "install-fail" => 1,
                _ => InstallTestChanges(currentDir)
            };

            int confirmTimeoutMs = int.TryParse(
                Environment.GetEnvironmentVariable("HOOTO_TEST_CONFIRM_TIMEOUT_MS"), out int customTimeout)
                ? customTimeout : 15000;
            bool confirmed = false;
            if (exitCode == 0)
            {
                using var confirmEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName(id));
                using (var child = StartApp(currentDir, "--updated", id))
                {
                    var clock = Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < confirmTimeoutMs)
                    {
                        int left = (int)Math.Max(1, confirmTimeoutMs - clock.ElapsedMilliseconds);
                        if (confirmEvent.WaitOne(Math.Min(left, 200))) { confirmed = true; break; }
                        if (child.HasExited) break;
                    }
                    if (!confirmed)
                    {
                        StopProcessesUnder(currentDir);
                        if (!child.HasExited) child.WaitForExit(5000);
                    }
                }
            }

            if (confirmed)
            {
                CleanupWorkDir(fullWork);
                ScheduleWorkDirRemoval(fullWork);
                return 0;
            }

            StopProcessesUnder(currentDir);
            RestoreRobust(currentDir, managedRoot, backup);
            using var failed = StartApp(currentDir, "--update-failed", id);
            CleanupWorkDir(fullWork);
            ScheduleWorkDirRemoval(fullWork);
            return 1;
        }
        catch
        {
            try
            {
                StopProcessesUnder(currentDir);
                RestoreRobust(currentDir, managedRoot, backup);
                using var failed = StartApp(currentDir, "--update-failed", id);
            }
            catch { }
            CleanupWorkDir(fullWork);
            ScheduleWorkDirRemoval(fullWork);
            return 1;
        }
    }

    private static void Backup(string currentDir, string managedRoot, string backup)
    {
        CopyTree(currentDir, Path.Combine(backup, "current"));
        string backupUninstall = Path.Combine(backup, "uninstall");
        Directory.CreateDirectory(backupUninstall);
        foreach (string file in Directory.EnumerateFiles(managedRoot, "unins000.*"))
            File.Copy(file, Path.Combine(backupUninstall, Path.GetFileName(file)), overwrite: true);
    }

    private static int InstallTestChanges(string currentDir)
    {
        File.WriteAllText(Path.Combine(currentDir, "version.txt"), "new");
        File.WriteAllText(Path.Combine(currentDir, "new-only.dll"), "new binary");
        File.WriteAllText(Path.Combine(currentDir, "app-code.dll"), "updated");
        return 0;
    }

    private static int RunInstaller(string setup, string managedRoot)
    {
        if (!File.Exists(setup)) return -1;
        var info = new ProcessStartInfo(setup)
        {
            WorkingDirectory = Path.GetDirectoryName(setup)!,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string arg in new[]
        {
            "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/NOCANCEL",
            "/DIR=" + managedRoot
        }) info.ArgumentList.Add(arg);
        using var process = Process.Start(info);
        if (process is null) return -1;
        if (!process.WaitForExit(120000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return -1;
        }
        return process.ExitCode;
    }

    private static bool WaitForParentExit(int pid, TimeSpan timeout, EventWaitHandle cancelEvent)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            if (cancelEvent.WaitOne(0)) return false;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (process.HasExited) return true;
            }
            catch (ArgumentException) { return true; }
            cancelEvent.WaitOne(150);
        }
        return false;
    }

    private static Process StartApp(string currentDir, params string[] extraArgs)
    {
        var info = new ProcessStartInfo(Path.Combine(currentDir, "hooto.exe"))
        {
            WorkingDirectory = currentDir,
            UseShellExecute = false
        };
        foreach (string arg in extraArgs) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException("Failed to start hooto");
    }

    private static void Restore(string currentDir, string managedRoot, string backup)
    {
        if (Directory.Exists(currentDir)) Directory.Delete(currentDir, recursive: true);
        CopyTree(Path.Combine(backup, "current"), currentDir);
        foreach (string file in Directory.EnumerateFiles(managedRoot, "unins000.*"))
            try { File.Delete(file); } catch { }
        string backupUninstall = Path.Combine(backup, "uninstall");
        if (Directory.Exists(backupUninstall))
        {
            foreach (string file in Directory.EnumerateFiles(backupUninstall))
                File.Copy(file, Path.Combine(managedRoot, Path.GetFileName(file)), overwrite: true);
        }
    }

    private static void RestoreRobust(string currentDir, string managedRoot, string backup)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Restore(currentDir, managedRoot, backup);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                last = e;
                StopProcessesUnder(currentDir);
                Thread.Sleep(500);
            }
        }
        if (last is not null) throw last;
    }

    private static void StopProcessesUnder(string directory)
    {
        string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcessesByName("hooto"))
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId) continue;
                try
                {
                    string? path = process.MainModule?.FileName;
                    if (path is not null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(5000);
                    }
                }
                catch { }
            }
        }
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, dir);
            if (relative.Split(Path.DirectorySeparatorChar)[0] == "test-data") continue;
            Directory.CreateDirectory(Path.Combine(destination, relative));
        }
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            if (relative.Split(Path.DirectorySeparatorChar)[0] == "test-data") continue;
            string target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    internal static void SweepStaleWork(TimeSpan minimumAge)
    {
        if (!IsManagedInstall) return;
        foreach (string pattern in new[] { "hooto-apply-*", "hooto-update-*" })
        {
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(Path.GetTempPath(), pattern))
                {
                    try
                    {
                        if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) < minimumAge) continue;
                        DeleteTree(dir);
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    private static void CleanupHelper(string workDir)
    {
        try { DeleteTree(Path.Combine(workDir, "helper")); } catch { }
        CleanupWorkDir(workDir);
        ScheduleWorkDirRemoval(workDir);
    }

    private static void CleanupWorkDir(string workDir)
    {
        try
        {
            foreach (string dir in new[] { "backup" })
            {
                string path = Path.Combine(workDir, dir);
                if (Directory.Exists(path)) DeleteTree(path);
            }
            foreach (string name in new[] { "setup.exe", "target.txt", "ready.flag" })
            {
                string path = Path.Combine(workDir, name);
                if (File.Exists(path)) File.Delete(path);
            }
        }
        catch { }
    }

    private static void ScheduleWorkDirRemoval(string workDir)
    {
        try
        {
            var info = new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
            {
                WorkingDirectory = Path.GetTempPath(),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            info.ArgumentList.Add("-NoProfile");
            info.ArgumentList.Add("-NonInteractive");
            info.ArgumentList.Add("-WindowStyle");
            info.ArgumentList.Add("Hidden");
            info.ArgumentList.Add("-Command");
            info.ArgumentList.Add($"Start-Sleep -Milliseconds 2500; Remove-Item -LiteralPath '{workDir.Replace("'", "''")}' -Recurse -Force -ErrorAction SilentlyContinue");
            using var p = Process.Start(info);
        }
        catch { }
    }

    private static void DeleteTree(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); } catch { }
        }
        try { Directory.Delete(directory, recursive: true); } catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);
}

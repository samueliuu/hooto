using System.Diagnostics;

namespace Hooto.Updates;

internal static class PortableUpdate
{
    internal static string Cache => Path.Combine(Settings.SettingsStore.Folder, "updates");
    internal static string NewFolder() => Path.Combine(Cache, Guid.NewGuid().ToString("N"));

    internal static void CheckFolder(string root)
    {
        if (!File.Exists(Path.Combine(root, "hooto.exe")) || !File.Exists(Path.Combine(root, "hooto.dll")))
            throw new IOException();
        using var probe = new FileStream(Path.Combine(root, Path.GetRandomFileName()), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    internal static Process Start(string root, params string[] arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(root, "hooto.exe")) { WorkingDirectory = root };
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException();
    }

    internal static string SignalName(string id) => @"Local\hooto-update-" + id;

    internal static async Task<bool> HandOff(string staged, Func<Task<bool>> canExit)
    {
        string id = Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName(id));
        using var commit = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName(id) + "-go");
        using var cancel = new EventWaitHandle(false, EventResetMode.ManualReset, SignalName(id) + "-cancel");
        using var helper = Start(staged, "--apply-update", Environment.ProcessId.ToString(), id);
        bool sent = false;
        try
        {
            if (!await Task.Run(() => ready.WaitOne(TimeSpan.FromSeconds(12))) ||
                helper.HasExited || !await canExit()) return false;
            sent = commit.Set();
            return sent;
        }
        finally
        {
            if (!sent && !helper.HasExited)
            {
                cancel.Set();
                await Task.Run(() => helper.WaitForExit(3000));
            }
        }
    }

    internal static void RunHelper(int pid, string id)
    {
        var stage = new DirectoryInfo(AppContext.BaseDirectory);
        var work = stage.Parent!;
        if (stage.Name != "hooto" || !Guid.TryParseExact(work.Name, "N", out _) ||
            !string.Equals(work.Parent?.FullName, Cache, StringComparison.OrdinalIgnoreCase)) return;
        using var parent = Process.GetProcessById(pid);
        string? exe = parent.MainModule?.FileName;
        if (exe is null || !Path.GetFileName(exe).Equals("hooto.exe", StringComparison.OrdinalIgnoreCase)) return;
        string target = Path.GetDirectoryName(exe)!;
        CheckFolder(target);
        using var ready = EventWaitHandle.OpenExisting(SignalName(id));
        using var commit = EventWaitHandle.OpenExisting(SignalName(id) + "-go");
        using var cancel = EventWaitHandle.OpenExisting(SignalName(id) + "-cancel");
        ready.Set();
        if (WaitHandle.WaitAny([commit, cancel], TimeSpan.FromSeconds(20)) != 0) return;
        if (!parent.WaitForExit(60000)) return;
        string backup = Path.Combine(work.FullName, "previous");
        try
        {
            Apply(stage.FullName, target, backup, () => Restart(target, work.Name));
        }
        catch (Exception e) when (e is not RollbackFailure)
        {
            using var restored = Start(target, "--update-failed", "--settings", work.Name);
            throw;
        }
    }

    private static bool Restart(string target, string folder)
    {
        string id = Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName(id));
        using var child = Start(target, "--updated", id, folder);
        for (int i = 0; i < 300; i++)
        {
            if (ready.WaitOne(100)) return true;
            if (child.HasExited) return false;
        }
        if (!child.HasExited) child.Kill();
        child.WaitForExit();
        return false;
    }

    internal sealed class RollbackFailure(string backup, Exception cause) : IOException("Incomplete rollback", cause)
    {
        internal string Backup { get; } = backup;
    }

    internal static void Apply(string stage, string target, string backup, Func<bool> restart)
    {
        var changed = new Stack<(string File, string? Backup)>();
        try
        {
            foreach (string file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetRelativePath(stage, file);
                string destination = Path.Combine(target, name);
                for (var dir = new FileInfo(destination).Directory; dir != null; dir = dir.Parent)
                {
                    if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException();
                    if (Path.TrimEndingDirectorySeparator(target).Equals(dir.FullName, StringComparison.OrdinalIgnoreCase)) break;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                string? original = null;
                if (File.Exists(destination))
                {
                    if (File.GetAttributes(destination).HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
                    original = Path.Combine(backup, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(original)!);
                    File.Copy(destination, original);
                }
                string next = destination + "." + Guid.NewGuid().ToString("N");
                try
                {
                    File.Copy(file, next);
                    File.Move(next, destination, overwrite: original != null);
                }
                catch { File.Delete(next); throw; }
                changed.Push((destination, original));
            }
            if (!restart()) throw new IOException("Update did not start");
        }
        catch
        {
            Exception? failure = null;
            foreach (var (file, original) in changed)
            {
                try
                {
                    if (original is null) File.Delete(file);
                    else File.Copy(original, file, overwrite: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failure ??= e; }
            }
            if (failure != null) throw new RollbackFailure(backup, failure);
            throw;
        }
    }

    internal static void Discard(string directory)
    {
        var dir = new DirectoryInfo(directory);
        if (!Guid.TryParseExact(dir.Name, "N", out _) || dir.Parent?.FullName != Cache) return;
        try { if (dir.Exists && !dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) dir.Delete(true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

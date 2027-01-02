using System.Runtime.InteropServices;
using Hooto.Settings;

namespace Hooto.Updates;

internal static class ManagedUpdate
{
    internal static string ManagedRoot => Path.Combine(SettingsStore.Local, "Programs", "hooto");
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
        autoUpdate && atRest && !quitting && idleFor >= TimeSpan.FromSeconds(30);

    internal static string[] SilentInstallArguments =>
        ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/NOCANCEL",
         "/NOCLOSEAPPLICATIONS", "/NORESTARTAPPLICATIONS", "/CURRENTUSER", "/SP-"];

    internal static TimeSpan IdleTime
    {
        get
        {
            var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
            uint elapsed = unchecked((uint)Environment.TickCount - info.dwTime);
            return TimeSpan.FromMilliseconds(elapsed);
        }
    }

    internal static void StartSilentInstaller(string installerPath)
    {
        var info = new System.Diagnostics.ProcessStartInfo(installerPath)
        {
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
        };
        foreach (string arg in SilentInstallArguments) info.ArgumentList.Add(arg);
        _ = System.Diagnostics.Process.Start(info)
            ?? throw new IOException("Failed to start installer");
    }

    internal static bool IsUpgradeSuccess(string? pendingVersion, Version running)
    {
        if (string.IsNullOrWhiteSpace(pendingVersion) ||
            !Version.TryParse(pendingVersion, out var pending)) return false;
        return running >= pending;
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

using System.Diagnostics;
using System.Security.Cryptography;
using Hooto.Core;
using Hooto.Settings;
using Hooto.Updates;

namespace Hooto.Tray;

internal sealed class UpdateSchedule
{
    private DateTimeOffset next;
    internal bool Due(DateTimeOffset now) => now >= next;
    internal void Completed(DateTimeOffset now, bool success) =>
        next = success ? now.AddHours(6) : now.AddMinutes(15);
}

internal sealed partial class TrayApp
{
    private enum UpdateState { Idle, Checking, Available, Downloading, Waiting, Installing }
    private UpdateState update;
    private readonly HttpClient updateClient = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource updateCancellation = new();
    private Release? available;
    private int percent;
    private readonly UpdateSchedule updateSchedule = new();

    private string? UpdateStatus => update switch
    {
        UpdateState.Checking => Text("正在检查更新…", "Checking for updates…"),
        UpdateState.Downloading => Text($"下载中 {percent}%", $"Downloading {percent}%"),
        UpdateState.Waiting => Text("等待听写结束", "Waiting for standby"),
        UpdateState.Installing => Text("正在更新…", "Updating…"),
        UpdateState.Available => Text($"更新至 v{available!.Version}", $"Get v{available!.Version}"),
        _ => null
    };

    private void SetAutoUpdate(bool enabled)
    {
        Save(options with { AutoUpdate = enabled });
        if (!enabled && update == UpdateState.Available) SetUpdate(UpdateState.Idle);
    }

    private void SetUpdate(UpdateState state)
    {
        update = state;
        RefreshSettings();
    }

    private void PollUpdates()
    {
        if (quitting || !options.AutoUpdate || update is not (UpdateState.Idle or UpdateState.Available)
            || !updateSchedule.Due(DateTimeOffset.UtcNow)) return;
        _ = CheckAsync(automatic: true);
    }

    private async void CheckUpdates()
    {
        if (update == UpdateState.Available) await OfferAsync(available!);
        else if (update == UpdateState.Idle) await CheckAsync(automatic: false);
    }

    private async Task CheckAsync(bool automatic)
    {
        SetUpdate(UpdateState.Checking);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(updateCancellation.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            available = await new Releases(updateClient).CheckAsync(timeout.Token);
            updateSchedule.Completed(DateTimeOffset.UtcNow, success: true);
        }
        catch (Exception) when (!disposed && !quitting)
        {
            updateSchedule.Completed(DateTimeOffset.UtcNow, success: false);
            SetUpdate(available == null ? UpdateState.Idle : UpdateState.Available);
            if (!automatic && settings?.Visible == true)
                ManualUpdate(Text("检查更新失败，请稍后重试。","Update check failed. Try again later."));
            return;
        }
        catch (Exception) { return; }
        if (quitting || disposed) return;
        SetUpdate(available != null && (!automatic || options.AutoUpdate) ? UpdateState.Available : UpdateState.Idle);
        if (automatic || settings?.Visible != true) return;
        if (available == null) Notice(Text("已是最新版本。", "You're up to date."));
        else await OfferAsync(available);
    }

    private void ManualUpdate(string reason)
    {
        using var dialog = new SettingsDialog(options.Chinese, Dark, null, reason, true,
            Text("前往下载页", "Open downloads"));
        if (dialog.ShowDialog(settings) != DialogResult.OK) return;
        OpenDownloads(options.Chinese, Dark);
    }

    private static void OpenDownloads(bool chinese, bool dark)
    {
        try { Process.Start(new ProcessStartInfo(Release.Page) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception)
        {
            using var notice = new SettingsDialog(chinese, dark, null, Release.Page, false);
            notice.ShowDialog();
        }
    }

    internal void ShowRollback() => Notice(Text("更新失败，已恢复至原版本。", "Update failed. Restored previous version."));

    internal static void ShowIncompleteRollback(string backup)
    {
        var options = SettingsStore.ForUser().Load();
        bool zh = options.Chinese;
        bool dark = options.IsDark(ReadSystemDark());
        string message = zh
            ? "部分文件未能恢复。请下载 ZIP 并完整解压到原目录。原版备份保存在以下位置。"
            : "Some files could not be restored. Extract the full ZIP into your hooto folder. Your backup is here.";
        using var dialog = new SettingsDialog(zh, dark,
            zh ? "更新失败" : "Update failed", "", true, zh ? "前往下载页" : "Open downloads",
            message + "\r\n\r\n" + backup);
        if (dialog.ShowDialog() == DialogResult.OK) OpenDownloads(zh, dark);
    }

    private bool AtRest => phase is Phase.Off or Phase.Fault && !recovering && !closing && !recordingShortcut;

    private async Task OfferAsync(Release release)
    {
        if (release.Digest == null)
        {
            ManualUpdate(Text("此版本缺少签名或校验信息，请手动更新。", "Missing signature or checksum. Please update manually."));
            return;
        }
        try { PortableUpdate.CheckFolder(AppContext.BaseDirectory); }
        catch (Exception e) when (StorageFailure(e))
        {
            ManualUpdate(Text("当前目录无写入权限，请手动更新。", "Folder is not writable. Please update manually."));
            return;
        }
        using var dialog = new SettingsDialog(options.Chinese, Dark, $"v{release.Version}", "", true,
            Text("更新并重启", "Update and restart"), release.Notes(options.Chinese));
        if (dialog.ShowDialog(settings) != DialogResult.OK || quitting) return;
        string folder = PortableUpdate.NewFolder();
        bool handedOff = false;
        percent = 0;
        SetUpdate(UpdateState.Downloading);
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(updateCancellation.Token);
            stop.CancelAfter(TimeSpan.FromMinutes(10));
            var progress = new Progress<int>(value =>
            {
                if (!disposed && update == UpdateState.Downloading) { percent = value; RefreshSettings(); }
            });
            var service = new Releases(updateClient);
            string stage = await Task.Run(() => service.StageAsync(release, folder, progress, stop.Token));
            while (!quitting && !disposed)
            {
                if (!AtRest)
                {
                    SetUpdate(UpdateState.Waiting);
                    while (!AtRest) await Task.Delay(300, updateCancellation.Token);
                }
                SetUpdate(UpdateState.Installing);
                handedOff = await PortableUpdate.HandOff(stage, async () =>
                {
                    if (quitting || disposed || !AtRest) return false;
                    var snapshot = await controller.DispatchAsync(new Tick());
                    return !quitting && !disposed && AtRest && snapshot.Phase is Phase.Off or Phase.Fault
                        && !snapshot.Recovering && !snapshot.Closing;
                });
                if (handedOff) { Quit(); return; }
                if (AtRest) throw new IOException();
            }
        }
        catch (Exception error)
        {
            if (quitting || disposed) return;
            SetUpdate(UpdateState.Available);
            if (settings?.Visible == true)
            {
                if (error is CryptographicException)
                    Notice(Text("更新包签名验证失败，已停止更新。", "Signature verification failed. Update stopped."));
                else ManualUpdate(Text("无法自动更新，请手动更新。", "Could not install the update. Please update manually."));
            }
        }
        finally
        {
            if (!handedOff) await Task.Run(() => PortableUpdate.Discard(folder));
        }
    }
}

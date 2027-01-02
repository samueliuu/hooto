using System.Diagnostics;
using System.Security.Cryptography;
using Hooto.Core;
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
    internal Func<TimeSpan> IdleFor { get; set; } = () => ManagedUpdate.IdleTime;

    private string? UpdateStatus => update switch
    {
        UpdateState.Checking => Text("正在检查更新…", "Checking for updates…"),
        UpdateState.Downloading => Text($"下载中 {percent}%", $"Downloading {percent}%"),
        UpdateState.Waiting => Text("空闲后自动更新", "Restarting when idle"),
        UpdateState.Installing => Text("正在更新…", "Updating…"),
        UpdateState.Available => Text($"更新至 v{available!.Version}", $"Get v{available!.Version}"),
        _ => null
    };

    private void SetAutoUpdate(bool enabled)
    {
        Save(options with { AutoUpdate = enabled });
        if (!enabled && update is UpdateState.Waiting or UpdateState.Available)
        {
            updateSchedule.Completed(DateTimeOffset.UtcNow, success: false);
            SetUpdate(UpdateState.Idle);
        }
    }

    private void SetUpdate(UpdateState state)
    {
        update = state;
        RefreshSettings();
    }

    private void PollUpdates()
    {
        if (quitting || disposed || !options.AutoUpdate || !ManagedUpdate.IsManagedInstall ||
            update != UpdateState.Idle || !updateSchedule.Due(DateTimeOffset.UtcNow)) return;
        _ = CheckAsync(automatic: true);
    }

    private async void CheckUpdates()
    {
        if (!ManagedUpdate.IsManagedInstall)
        {
            ManualUpdate(Text("安装版支持自动更新。请下载最新安装包安装，设置会自动保留。",
                "Please download and run the latest installer to update. Your settings are kept."));
            return;
        }
        if (update == UpdateState.Available && available != null)
        {
            if (!ConfirmManualUpdate(available)) return;
            await RunUpdateAsync(available, waitForIdle: true);
            return;
        }
        if (update == UpdateState.Idle || update == UpdateState.Checking) await CheckAsync(automatic: false);
    }

    private async Task CheckAsync(bool automatic)
    {
        if (update == UpdateState.Downloading || update == UpdateState.Waiting || update == UpdateState.Installing) return;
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
        bool hasUpdate = available != null;
        if (hasUpdate && automatic && options.AutoUpdate && ManagedUpdate.IsManagedInstall)
        {
            if (available!.Digest == null)
            {
                SetUpdate(UpdateState.Idle);
                return;
            }
            await RunUpdateAsync(available, waitForIdle: true, automatic: true);
            return;
        }
        SetUpdate(hasUpdate ? UpdateState.Available : UpdateState.Idle);
        if (automatic || settings?.Visible != true) return;
        if (available == null) Notice(Text("已是最新版本。", "You're up to date."));
        else if (ConfirmManualUpdate(available))
            await RunUpdateAsync(available, waitForIdle: true);
    }

    private bool ConfirmManualUpdate(Release release)
    {
        if (release.Digest == null)
        {
            ManualUpdate(Text("此版本缺少签名或校验信息，请前往下载页获取安装包。",
                "Signature or checksum missing. Please download from the website."));
            return false;
        }
        using var dialog = new SettingsDialog(options.Chinese, Dark, $"v{release.Version}", "", true,
            Text("更新并重启", "Update and restart"), release.Notes(options.Chinese));
        return dialog.ShowDialog(settings) == DialogResult.OK;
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

    internal void DeferAutoUpdateAfterRollback() =>
        updateSchedule.Completed(DateTimeOffset.UtcNow, success: true);

    private bool AtRest => phase is Phase.Off or Phase.Fault && !recovering && !closing && !recordingShortcut;

    private async Task RunUpdateAsync(Release release, bool waitForIdle, bool automatic = false)
    {
        if (release.Digest == null || quitting || disposed) return;
        string folder = Releases.NewStageFolder();
        bool handedOff = false;
        try
        {
            percent = 0;
            SetUpdate(UpdateState.Downloading);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(updateCancellation.Token);
            stop.CancelAfter(TimeSpan.FromMinutes(10));
            var progress = new Progress<int>(value =>
            {
                if (!disposed && update == UpdateState.Downloading)
                {
                    percent = value;
                    if (!automatic) RefreshSettings();
                }
            });
            var service = new Releases(updateClient);
            string installer = await Task.Run(() => service.StageAsync(release, folder, progress, stop.Token), stop.Token);

            if (waitForIdle)
            {
                SetUpdate(UpdateState.Waiting);
                while (!quitting && !disposed && update == UpdateState.Waiting)
                {
                    bool ready = automatic
                        ? ManagedUpdate.CanAutoRestart(options.AutoUpdate, AtRest, quitting, IdleFor())
                        : AtRest;
                    if (ready) break;
                    await Task.Delay(500, updateCancellation.Token);
                }
            }
            if (quitting || disposed) return;
            SetUpdate(UpdateState.Installing);
            handedOff = await ManagedUpdate.HandOff(installer, async () =>
            {
                if (quitting || disposed || !AtRest || (automatic && !options.AutoUpdate)) return false;
                var snapshot = await controller.DispatchAsync(new Tick());
                return !quitting && !disposed && AtRest &&
                    snapshot.Phase is Phase.Off or Phase.Fault && !snapshot.Recovering && !snapshot.Closing;
            });
            if (handedOff)
            {
                Releases.Discard(folder);
                Quit();
                return;
            }
            SetUpdate(available != null ? UpdateState.Available : UpdateState.Idle);
        }
        catch (Exception error) when (error is not OperationCanceledException || !quitting)
        {
            if (quitting || disposed) return;
            SetUpdate(available != null ? UpdateState.Available : UpdateState.Idle);
            updateSchedule.Completed(DateTimeOffset.UtcNow, success: false);
            if (!automatic && settings?.Visible == true)
            {
                if (error is CryptographicException)
                    Notice(Text("更新包签名验证失败，已停止更新。", "Signature verification failed. Update stopped."));
                else
                    ManualUpdate(Text("无法自动更新，请下载最新安装包手动安装。",
                        "Could not install automatically. Please download and run the latest installer."));
            }
        }
        finally
        {
            Releases.Discard(folder);
        }
    }
}

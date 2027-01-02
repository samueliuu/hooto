using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Hooto.Updates;
using Hooto.Tray;

namespace Hooto.Tests;

public sealed class UpdateTests
{
    [Fact]
    public void EachLaunchChecksImmediatelyThenEverySixHoursWithShorterRetries()
    {
        var start = DateTimeOffset.UnixEpoch;
        var schedule = new UpdateSchedule();
        Assert.True(schedule.Due(start));
        schedule.Completed(start, success: true);
        Assert.False(schedule.Due(start.AddHours(6).AddTicks(-1)));
        Assert.True(new UpdateSchedule().Due(start.AddHours(2)));
        var retry = start.AddHours(6);
        Assert.True(schedule.Due(retry));
        schedule.Completed(retry, success: false);
        Assert.False(schedule.Due(retry.AddMinutes(15).AddTicks(-1)));
        Assert.True(schedule.Due(retry.AddMinutes(15)));
        schedule.Completed(retry.AddMinutes(15), success: true);
        Assert.False(schedule.Due(retry.AddHours(6)));
        Assert.True(schedule.Due(retry.AddHours(6).AddMinutes(15)));

        schedule.Defer(TimeSpan.FromHours(24), retry);
        Assert.False(schedule.Due(retry.AddHours(23).AddMinutes(59)));
        Assert.True(schedule.Due(retry.AddHours(24)));
    }

    [Fact]
    public void PendingAndFailedUpdateVersionsPersist()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString("N"), "settings.json");
        var store = new Hooto.Settings.SettingsStore(path);
        Assert.Null(Hooto.Settings.Options.Default.PendingUpdateVersion);
        Assert.Null(Hooto.Settings.Options.Default.FailedUpdateVersion);
        store.Save(Hooto.Settings.Options.Default with
        {
            PendingUpdateVersion = "0.1.96",
            PendingResumeListening = true,
            FailedUpdateVersion = "0.1.95"
        });
        var loaded = store.Load();
        Assert.Equal("0.1.96", loaded.PendingUpdateVersion);
        Assert.True(loaded.PendingResumeListening);
        Assert.Equal("0.1.95", loaded.FailedUpdateVersion);
    }

    private sealed class Source(Func<HttpRequestMessage, HttpResponseMessage> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(handle(request));
        }
    }

    private static string Feed(string version, bool signed)
    {
        var installer = new Release(new Version(version), "", null).InstallerName;
        return JsonSerializer.Serialize(new
        {
            tag_name = "v" + version, draft = false, prerelease = false, body = "## 修复\n---\n## Fixes",
            assets = signed
                ? new object[] { new { name = installer, digest = "sha256:" + new string('1',64) },
                    new { name = installer + ".sig" } }
                : new object[] { new { name = installer, digest = "sha256:" + new string('1',64) } }
        });
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ChecksMirrorThenGitHubAndRequiresSignature(bool online, bool signed)
    {
        var requests = new List<string>();
        using var client = new HttpClient(new Source(req =>
        {
            requests.Add(req.RequestUri!.Host);
            if (!online && req.RequestUri.Host == "hooto.icu") return new(HttpStatusCode.BadGateway);
            return new(HttpStatusCode.OK) { Content = new StringContent(Feed("0.1.10000", signed)) };
        }));
        var next = await new Releases(client).CheckAsync(default);
        Assert.NotNull(next);
        Assert.Equal("修复", next.Notes(true));
        Assert.Equal("Fixes", next.Notes(false));
        Assert.Equal(signed, next.Digest != null);
        Assert.Equal(online ? new[] { "hooto.icu" } : new[] { "hooto.icu", "api.github.com" }, requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTransportFailureCanSwitchDownloadSource(bool mirrorFails)
    {
        byte[] bytes = [1, 2, 3];
        var version = new Version(Release.Current.Major, Release.Current.Minor, Release.Current.Build + 1);
        var release = new Release(version, "", Convert.ToHexString(SHA256.HashData(bytes)));
        var urls = new List<string>();
        using var client = new HttpClient(new Source(request =>
        {
            string url = request.RequestUri!.AbsoluteUri;
            urls.Add(url);
            if (mirrorFails && url.StartsWith(Release.Mirror) && url.EndsWith(".exe"))
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(url.EndsWith(".sig") ? new byte[64] : bytes) };
        }));
        string folder = TestFolder();
        try
        {
            await Assert.ThrowsAsync<CryptographicException>(() =>
                new Releases(client).StageAsync(release, folder, new Progress<int>(), default));
            string mirror = Release.Mirror + release.InstallerName;
            var expected = new List<string> { mirror + ".sig", mirror };
            if (mirrorFails) expected.AddRange([release.Download + ".sig", release.Download]);
            Assert.Equal(expected, urls);
            Assert.False(File.Exists(Path.Combine(folder, release.InstallerName)));
            Assert.Empty(Directory.EnumerateFiles(folder, "*.exe"));
        }
        finally { Releases.Discard(folder); }
    }

    [Fact]
    public void NoDowngradesOrRepeatInstalls()
    {
        using var doc = JsonDocument.Parse(Feed("0.1.99", true));
        Assert.Null(Release.Parse(doc.RootElement, new Version(0,1,100)));
        Assert.Null(Release.Parse(doc.RootElement, new Version(0,1,99)));
    }

    private static string TestFolder() =>
        Path.Combine(Path.GetTempPath(), "hooto-update-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void RejectsBadSignaturesBeforeApplyingInstaller()
    {
        string folder = TestFolder();
        try
        {
            Directory.CreateDirectory(folder);
            string installerPath = Path.Combine(folder, "setup.exe");
            byte[] bytes = [10, 20, 30, 40, 50];
            File.WriteAllBytes(installerPath, bytes);
            byte[] hash = SHA256.HashData(bytes);
            string digest = Convert.ToHexString(hash);
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            byte[] signature = key.SignHash(hash);
            var release = new Release(Release.Current, "", digest);

            Assert.Throws<CryptographicException>(() =>
                Releases.VerifyInstaller(installerPath, release, key, new byte[64], default));
            Assert.Throws<CryptographicException>(() =>
                Releases.VerifyInstaller(installerPath, release with { Digest = new string('0', 64) },
                    key, signature, default));
            Assert.Throws<OperationCanceledException>(() =>
                Releases.VerifyInstaller(installerPath, release, key, signature, new CancellationToken(true)));

            Releases.VerifyInstaller(installerPath, release, key, signature, default);
            Assert.True(File.Exists(installerPath));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task StageAsyncStopsOnBadSignatureWithoutFallingBackOrLeavingInstaller()
    {
        byte[] bytes = [7, 8, 9, 10];
        var version = new Version(Release.Current.Major, Release.Current.Minor, Release.Current.Build + 1);
        var release = new Release(version, "", Convert.ToHexString(SHA256.HashData(bytes)));
        var urls = new List<string>();
        using var client = new HttpClient(new Source(request =>
        {
            string url = request.RequestUri!.AbsoluteUri;
            urls.Add(url);
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(url.EndsWith(".sig") ? new byte[64] : bytes) };
        }));
        string folder = TestFolder();
        try
        {
            await Assert.ThrowsAsync<CryptographicException>(() =>
                new Releases(client).StageAsync(release, folder, new Progress<int>(), default));
            string mirror = Release.Mirror + release.InstallerName;
            Assert.Equal(new[] { mirror + ".sig", mirror }, urls);
            Assert.False(File.Exists(Path.Combine(folder, release.InstallerName)));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void DiscardOnlyRemovesHootoUpdateTempFolders()
    {
        string stage = TestFolder();
        Directory.CreateDirectory(stage);
        File.WriteAllText(Path.Combine(stage, "partial.tmp"), "partial");
        string other = Directory.CreateTempSubdirectory("hooto-keep-").FullName;
        try
        {
            Releases.Discard(other);
            Assert.True(Directory.Exists(other));
            Releases.Discard(stage);
            Assert.False(Directory.Exists(stage));
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
            if (Directory.Exists(other)) Directory.Delete(other, recursive: true);
        }
    }

    [Fact]
    public void CanAutoRestartRequiresAutoUpdateAtRestAndThirtySecondsIdle()
    {
        Assert.False(ManagedUpdate.CanAutoRestart(false, true, false, TimeSpan.FromSeconds(60)));
        Assert.False(ManagedUpdate.CanAutoRestart(true, false, false, TimeSpan.FromSeconds(60)));
        Assert.False(ManagedUpdate.CanAutoRestart(true, true, true, TimeSpan.FromSeconds(60)));
        Assert.False(ManagedUpdate.CanAutoRestart(true, true, false, TimeSpan.FromSeconds(29.9)));
        Assert.True(ManagedUpdate.CanAutoRestart(true, true, false, TimeSpan.FromSeconds(30)));
        Assert.True(ManagedUpdate.CanAutoRestart(true, true, false, TimeSpan.FromSeconds(300)));
    }

    [Theory]
    [InlineData(null, "0.1.95", false)]
    [InlineData("", "0.1.95", false)]
    [InlineData("bad", "0.1.95", false)]
    [InlineData("0.1.96", "0.1.95", false)]
    [InlineData("0.1.96", "0.1.96", true)]
    [InlineData("0.1.96", "0.1.97", true)]
    public void OnlySuccessfulUpgradeReportsBalloon(string? pending, string running, bool expected)
    {
        Assert.Equal(expected, ManagedUpdate.IsUpgradeSuccess(pending, Version.Parse(running)));
    }

    [Fact]
    public void SilentInstallNeverShowsWizardOrRestartManagerUi()
    {
        Assert.Contains("/VERYSILENT", ManagedUpdate.SilentInstallArguments);
        Assert.Contains("/SUPPRESSMSGBOXES", ManagedUpdate.SilentInstallArguments);
        Assert.Contains("/NORESTART", ManagedUpdate.SilentInstallArguments);
        Assert.Contains("/NOCANCEL", ManagedUpdate.SilentInstallArguments);
        Assert.Contains("/NOCLOSEAPPLICATIONS", ManagedUpdate.SilentInstallArguments);
        Assert.Contains("/NORESTARTAPPLICATIONS", ManagedUpdate.SilentInstallArguments);
        Assert.Contains("/CURRENTUSER", ManagedUpdate.SilentInstallArguments);
        Assert.Contains("/SP-", ManagedUpdate.SilentInstallArguments);
    }

    [Fact]
    public void IsManagedInstallIsFalseInTestHost()
    {
        Assert.False(ManagedUpdate.IsManagedInstall);
    }
}

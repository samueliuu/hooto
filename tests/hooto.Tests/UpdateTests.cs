using System.IO.Compression;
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
        var zip = $"hooto-v{version}-win-x64.zip";
        return JsonSerializer.Serialize(new
        {
            tag_name = "v" + version, draft = false, prerelease = false, body = "## 修复\n---\n## Fixes",
            assets = new object[] { new { name = zip, digest = "sha256:" + new string('1',64) },
                new { name = zip + (signed ? ".sig" : ".sha256") } }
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
            if (mirrorFails && url.StartsWith(Release.Mirror) && url.EndsWith(".zip"))
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(url.EndsWith(".sig") ? new byte[64] : bytes) };
        }));
        string folder = TestFolder();
        await Assert.ThrowsAsync<CryptographicException>(() =>
            new Releases(client).StageAsync(release, folder, new Progress<int>(), default));
        string mirror = Release.Mirror + release.Archive;
        var expected = new List<string> { mirror + ".sig", mirror };
        if (mirrorFails) expected.AddRange([release.Download + ".sig", release.Download]);
        Assert.Equal(expected, urls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public void IncompleteRollbackRetainsBackupsAndRestoresUnlockedFiles()
    {
        string root = TestFolder();
        string target = Directory.CreateDirectory(Path.Combine(root, "target")).FullName;
        string stage = Directory.CreateDirectory(Path.Combine(root, "stage")).FullName;
        string backup = Path.Combine(root, "backup");
        foreach (var file in new[] { "a.dll", "b.dll" })
        {
            File.WriteAllText(Path.Combine(target, file), "old");
            File.WriteAllText(Path.Combine(stage, file), "new");
        }
        string locked = Path.GetFileName(Directory.EnumerateFiles(stage).Last());
        FileStream? handle = null;
        try
        {
            var error = Assert.Throws<PortableUpdate.RollbackFailure>(() => PortableUpdate.Apply(stage, target, backup, () =>
            {
                handle = File.Open(Path.Combine(target, locked), FileMode.Open, FileAccess.Read, FileShare.None);
                return false;
            }));
            Assert.Equal(backup, error.Backup);
        }
        finally { handle?.Dispose(); }
        Assert.Equal("old", File.ReadAllText(Path.Combine(backup, locked)));
        Assert.Equal("old", File.ReadAllText(Path.Combine(target, locked == "a.dll" ? "b.dll" : "a.dll")));
    }

    [Fact]
    public void NoDowngradesOrRepeatInstalls()
    {
        using var doc = JsonDocument.Parse(Feed("0.1.99", true));
        Assert.Null(Release.Parse(doc.RootElement, new Version(0,1,100)));
        Assert.Null(Release.Parse(doc.RootElement, new Version(0,1,99)));
    }

    private static string TestFolder() =>
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"test-data",Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void RejectsBadSignaturesBeforeExtractingAndChecksTheBinaryVersion()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            archive.CreateEntry("hooto/hooto.exe");
            archive.CreateEntryFromFile(typeof(Release).Assembly.Location, "hooto/hooto.dll");
        }
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var hash = SHA256.HashData(stream.ToArray());
        var release = new Release(Release.Current, "", Convert.ToHexString(hash));
        string folder = TestFolder();
        Assert.Throws<CryptographicException>(() => Releases.VerifyAndExtract(stream, release, key, new byte[64], folder, default));
        Assert.Empty(Directory.EnumerateFiles(folder));
        var signature = key.SignHash(hash);
        Assert.Throws<InvalidDataException>(() => Releases.VerifyAndExtract(stream, release with { Version = new Version(0,0,0) },
            key, signature, TestFolder(), default));
        Assert.Equal(Path.Combine(folder,"hooto"), Releases.VerifyAndExtract(stream, release, key, signature, folder, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstallsInTheRunningFolderAndRestoresItWhenRestartFails(bool starts)
    {
        string root = TestFolder();
        string target = Directory.CreateDirectory(Path.Combine(root, "测试 便携版")).FullName;
        string stage = Directory.CreateDirectory(Path.Combine(root, "stage")).FullName;
        string exe = Path.Combine(target, "hooto.exe");
        string personal = Path.Combine(target, "personal.txt");
        File.WriteAllText(exe, "old");
        File.WriteAllText(personal, "mine");
        File.WriteAllText(Path.Combine(stage, "hooto.exe"), "new");
        File.WriteAllText(Path.Combine(stage, "new.dll"), "new");
        void Install() => PortableUpdate.Apply(stage, target, Path.Combine(root,"backup"), () => starts);
        if (starts) Install();
        else Assert.Throws<IOException>(Install);
        Assert.Equal(starts ? "new" : "old", File.ReadAllText(exe));
        Assert.Equal(starts, File.Exists(Path.Combine(target, "new.dll")));
        Assert.Equal("mine", File.ReadAllText(personal));
    }
}

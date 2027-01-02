using System.Security.Cryptography;
using System.Text.Json;

namespace Hooto.Updates;

internal sealed record Release(Version Version, string Body, string? Digest)
{
    internal const string Page = "https://hooto.icu/download";
    internal const string Mirror = "https://hooto.icu/updates/";
    internal static string MirrorBase =>
        Environment.GetEnvironmentVariable("HOOTO_UPDATE_MIRROR_BASE") is { Length: > 0 } custom
            ? custom : Mirror;
    internal static Version Current => Version.Parse(typeof(Release).Assembly.GetName().Version!.ToString(3));
    internal string InstallerName => $"hooto-setup-v{Version}-win-x64.exe";
    internal string Download => $"https://github.com/samueliuu/hooto/releases/download/v{Version}/{InstallerName}";

    internal string Notes(bool chinese)
    {
        string[] parts = Body.Replace("\r", "").Split("\n---\n", 2);
        string section = !chinese && parts.Length == 2 ? parts[1] : parts[0];
        return string.Join("\r\n", section.Split('\n').Select(line =>
            line.TrimStart('#', ' ').Replace("**", "").Replace('•', '·'))).Trim();
    }

    internal static Release? Parse(JsonElement json, Version current)
    {
        string? tag = json.GetProperty("tag_name").GetString();
        if (json.GetProperty("draft").GetBoolean() || json.GetProperty("prerelease").GetBoolean())
            return null;
        if (tag is null || !tag.StartsWith('v') || !Version.TryParse(tag.AsSpan(1), out var version)
            || version.Build < 0 || version.Revision >= 0 || tag != $"v{version}")
            throw new InvalidDataException();
        if (version <= current) return null;
        var release = new Release(version, json.GetProperty("body").GetString() ?? "", null);
        var assets = json.GetProperty("assets").EnumerateArray().ToArray();
        var setup = assets.FirstOrDefault(a => a.GetProperty("name").GetString() == release.InstallerName);
        if (setup.ValueKind == JsonValueKind.Undefined ||
            !assets.Any(a => a.GetProperty("name").GetString() == release.InstallerName + ".sig") ||
            !setup.TryGetProperty("digest", out var hash) || hash.GetString() is not { Length: 71 } digest ||
            !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return release;
        return release with { Digest = digest[7..] };
    }
}

internal sealed class Releases(HttpClient client)
{
    private const string Latest = "https://api.github.com/repos/samueliuu/hooto/releases/latest";
    internal const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAExUFUivhd0cpOQATZRHyPAnJu6Pw8zYsVEemGbXq1QFwKnNUp8Lrm2IWl0g5DybpRS00Yf2UNbAUCn0NimVaZSQ==";

    internal async Task<Release?> CheckAsync(CancellationToken token)
    {
        using var first = CancellationTokenSource.CreateLinkedTokenSource(token);
        first.CancelAfter(TimeSpan.FromSeconds(5));
        try { return await ReadAsync(Release.MirrorBase + "latest.json", first.Token); }
        catch (Exception e) when (!token.IsCancellationRequested &&
            e is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException
                or KeyNotFoundException or InvalidOperationException)
        {
            return await ReadAsync(Latest, token);
        }
    }

    private async Task<Release?> ReadAsync(string url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("hooto/" + Release.Current);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(1024 * 1024, token);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        return Release.Parse(doc.RootElement, Release.Current);
    }

    internal async Task<string> StageAsync(Release release, string directory, IProgress<int> progress,
        CancellationToken token)
    {
        if (release.Digest is null || release.Version <= Release.Current) throw new InvalidDataException();
        string folder = directory;
        try
        {
            string result = await DownloadAsync(Release.MirrorBase + release.InstallerName, release, folder, progress, token);
            return result;
        }
        catch (Exception e) when (!token.IsCancellationRequested && e is HttpRequestException or HttpIOException or OperationCanceledException)
        {
            try { DeleteTempFolder(folder); } catch { }
            return await DownloadAsync(release.Download, release, folder, progress, token);
        }
    }

    private async Task<string> DownloadAsync(string url, Release release, string directory,
        IProgress<int> progress, CancellationToken token)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
        var timeout = TimeSpan.FromSeconds(15);
        stall.CancelAfter(timeout);
        using var signature = await client.GetAsync(url + ".sig", HttpCompletionOption.ResponseHeadersRead, stall.Token);
        signature.EnsureSuccessStatusCode();
        await signature.Content.LoadIntoBufferAsync(1024, stall.Token);
        byte[] proof = await signature.Content.ReadAsByteArrayAsync(stall.Token);
        if (proof.Length == 0 || proof.Length > 1024) throw new CryptographicException();
        stall.CancelAfter(timeout);
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(token);
        Directory.CreateDirectory(directory);
        string installerPath = Path.Combine(directory, release.InstallerName);
        try
        {
        await using (var output = new FileStream(installerPath, FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous))
        {
        byte[] buffer = new byte[81920];
        int last = -1;
        while (await source.ReadAsync(buffer, stall.Token) is int count && count > 0)
        {
            stall.CancelAfter(timeout);
            if (output.Length + count > 512L * 1024 * 1024) throw new InvalidDataException();
            await output.WriteAsync(buffer.AsMemory(0, count), token);
            if (response.Content.Headers.ContentLength is > 0 and long length)
            {
                int percent = (int)(100 * output.Position / length);
                if (percent != last) progress.Report(last = percent);
            }
        }
        }
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
        VerifyInstaller(installerPath, release, key, proof, token);
        return installerPath;
        }
        catch
        {
            try { if (File.Exists(installerPath)) File.Delete(installerPath); } catch { }
            throw;
        }
    }

    internal static void VerifyInstaller(string installerPath, Release release, ECDsa key, byte[] proof,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        byte[] hash = SHA256.HashData(File.ReadAllBytes(installerPath));
        if (!Convert.ToHexString(hash).Equals(release.Digest, StringComparison.OrdinalIgnoreCase)
            || !key.VerifyHash(hash, proof)) throw new CryptographicException();
    }

    internal static void Discard(string directory)
    {
        try
        {
            string full = Path.GetFullPath(directory);
            string temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
            if (IsStageFolder(full, temp))
                DeleteTempFolder(full);
        }
        catch { }
    }

    internal static void CleanupStale(TimeSpan minimumAge)
    {
        try
        {
            string temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
            foreach (string dir in Directory.EnumerateDirectories(temp, "hooto-update-*"))
            {
                try
                {
                    if (IsStageFolder(dir, temp) && DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) >= minimumAge)
                        DeleteTempFolder(dir);
                }
                catch { }
            }
        }
        catch { }
    }

    internal static async Task CleanupAfterStartupAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        CleanupStale(TimeSpan.Zero);
    }

    private static bool IsStageFolder(string full, string temp)
    {
        string name = Path.GetFileName(full);
        return Path.GetDirectoryName(full)?.Equals(temp, StringComparison.OrdinalIgnoreCase) == true &&
            name.StartsWith("hooto-update-", StringComparison.Ordinal) &&
            Guid.TryParseExact(name["hooto-update-".Length..], "N", out _);
    }

    private static void DeleteTempFolder(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            File.Delete(file);
        Directory.Delete(directory, recursive: true);
    }

    internal static string NewStageFolder() =>
        Path.Combine(Path.GetTempPath(), "hooto-update-" + Guid.NewGuid().ToString("N"));
}

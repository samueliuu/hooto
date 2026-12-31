using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Hooto.Updates;

internal sealed record Release(Version Version, string Body, string? Digest)
{
    internal const string Page = "https://hooto.icu/download";
    internal const string Mirror = "https://hooto.icu/updates/";
    internal static Version Current => Version.Parse(typeof(Release).Assembly.GetName().Version!.ToString(3));
    internal string Archive => $"hooto-v{Version}-win-x64.zip";
    internal string Download => $"https://github.com/samueliuu/hooto/releases/download/v{Version}/{Archive}";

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
        var zip = assets.FirstOrDefault(a => a.GetProperty("name").GetString() == release.Archive);
        if (zip.ValueKind == JsonValueKind.Undefined ||
            !assets.Any(a => a.GetProperty("name").GetString() == release.Archive + ".sig") ||
            !zip.TryGetProperty("digest", out var hash) || hash.GetString() is not { Length: 71 } digest ||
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
        try { return await ReadAsync(Release.Mirror + "latest.json", first.Token); }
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
        try { return await DownloadAsync(Release.Mirror + release.Archive, release, directory, progress, token); }
        catch (Exception e) when (!token.IsCancellationRequested && e is HttpRequestException or HttpIOException or OperationCanceledException)
        {
            return await DownloadAsync(release.Download, release, directory, progress, token);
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
        await signature.Content.LoadIntoBufferAsync(128, stall.Token);
        byte[] proof = await signature.Content.ReadAsByteArrayAsync(stall.Token);
        stall.CancelAfter(timeout);
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(token);
        Directory.CreateDirectory(directory);
        await using var zip = new FileStream(Path.Combine(directory, "update.zip"), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        byte[] buffer = new byte[81920];
        int last = -1;
        while (await source.ReadAsync(buffer, stall.Token) is int count && count > 0)
        {
            stall.CancelAfter(timeout);
            if (zip.Length + count > 512L * 1024 * 1024) throw new InvalidDataException();
            await zip.WriteAsync(buffer.AsMemory(0, count), token);
            if (response.Content.Headers.ContentLength is > 0 and long length)
            {
                int percent = (int)(100 * zip.Position / length);
                if (percent != last) progress.Report(last = percent);
            }
        }
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
        return VerifyAndExtract(zip, release, key, proof, directory, token);
    }

    internal static string VerifyAndExtract(Stream zip, Release release, ECDsa key, byte[] proof,
        string directory, CancellationToken token)
    {
        zip.Position = 0;
        byte[] hash = SHA256.HashData(zip);
        if (!Convert.ToHexString(hash).Equals(release.Digest, StringComparison.OrdinalIgnoreCase)
            || !key.VerifyHash(hash, proof)) throw new CryptographicException();
        zip.Position = 0;
        using var package = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        long size = 0;
        if (package.Entries.Count > 4096) throw new InvalidDataException();
        foreach (var entry in package.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (!entry.FullName.StartsWith("hooto/", StringComparison.Ordinal)
                || entry.FullName.Contains(':') || entry.FullName.Contains('\\')
                || entry.FullName.Split('/').Any(p => p is "." or "..")
                || (size += entry.Length) > 1024L * 1024 * 1024)
                throw new InvalidDataException();
        }
        package.ExtractToDirectory(directory);
        string root = Path.Combine(directory, "hooto");
        if (!File.Exists(Path.Combine(root, "hooto.exe")) ||
            AssemblyName.GetAssemblyName(Path.Combine(root, "hooto.dll")).Version?.ToString(3) != release.Version.ToString())
            throw new InvalidDataException();
        return root;
    }
}

using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace TopZ_AutoClicker.Core;

/// <summary>A newer release on GitHub.</summary>
public sealed record UpdateInfo(
    Version Version,
    string Tag,
    string PageUrl,
    string DownloadUrl,
    string AssetName,
    long Size,
    string? Sha256);

/// <summary>
/// Checks GitHub for a newer release and installs it in place of the running .exe.
/// Only the public releases API is contacted; nothing about the user is sent.
/// </summary>
public static class UpdateService
{
    private const string LatestReleaseApi = "https://api.github.com/repos/DeEchteMika/TopZ_AutoClicker/releases/latest";
    private const string AssetSuffix = "-win-x64.exe";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"TopZ-AutoClicker/{AppInfo.VersionText.TrimStart('v')}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>Returns the latest release when it is newer than <paramref name="current"/>, otherwise null.</summary>
    public static async Task<UpdateInfo?> CheckAsync(Version current, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        using var response = await Http.GetAsync(LatestReleaseApi, timeout.Token);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        var root = doc.RootElement;

        if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean()) return null;
        if (root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) return null;

        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return null;
        if (Normalize(latest) <= Normalize(current)) return null;

        JsonElement? exe = null, checksum = null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (name.EndsWith(AssetSuffix, StringComparison.OrdinalIgnoreCase)) exe = asset;
            else if (name.EndsWith(AssetSuffix + ".sha256", StringComparison.OrdinalIgnoreCase)) checksum = asset;
        }
        if (exe is not { } e) return null;

        // GitHub reports a SHA-256 digest per asset; the .sha256 file in the release is the fallback.
        string? sha = null;
        if (e.TryGetProperty("digest", out var digest) && digest.GetString() is { } d &&
            d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            sha = d["sha256:".Length..];
        }
        else if (checksum is { } c)
        {
            var text = await Http.GetStringAsync(c.GetProperty("browser_download_url").GetString(), timeout.Token);
            sha = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        }

        return new UpdateInfo(
            Normalize(latest),
            tag,
            root.GetProperty("html_url").GetString() ?? AppInfo.RepositoryUrl + "/releases/latest",
            e.GetProperty("browser_download_url").GetString()!,
            e.GetProperty("name").GetString()!,
            e.GetProperty("size").GetInt64(),
            sha?.ToLowerInvariant());
    }

    /// <summary>
    /// Downloads the update, checks its SHA-256 and puts it in place of <paramref name="exePath"/>.
    /// Windows lets a running .exe be renamed but not overwritten, so the running file
    /// becomes "&lt;name&gt;.old" (removed on the next start) and the new file takes its name.
    /// </summary>
    public static async Task InstallAsync(UpdateInfo info, string exePath, IProgress<double>? progress, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(info.Sha256))
            throw new InvalidOperationException("The release has no checksum, so the download can't be verified. Download it from the release page instead.");

        var download = exePath + ".download";
        var old = exePath + ".old";

        try
        {
            using (var response = await Http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? info.Size;
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var target = new FileStream(download, FileMode.Create, FileAccess.Write, FileShare.None);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    sha.AppendData(buffer, 0, read);
                    done += read;
                    if (total > 0) progress?.Report((double)done / total);
                }

                var actual = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                if (actual != info.Sha256)
                    throw new InvalidDataException("The download doesn't match the release checksum, so it was not installed. Try again later.");
            }

            if (File.Exists(old)) File.Delete(old);
            File.Move(exePath, old);
            try
            {
                File.Move(download, exePath);
            }
            catch
            {
                File.Move(old, exePath); // put the current version back
                throw;
            }
        }
        catch
        {
            TryDelete(download);
            throw;
        }
    }

    /// <summary>Removes the previous version left behind by an update (it may still be closing, so retry for a while).</summary>
    public static void CleanUpOldVersion(string exePath)
    {
        var old = exePath + ".old";
        var download = exePath + ".download";
        if (!File.Exists(old) && !File.Exists(download)) return;

        _ = Task.Run(async () =>
        {
            for (var i = 0; i < 20 && (File.Exists(old) || File.Exists(download)); i++)
            {
                TryDelete(old);
                TryDelete(download);
                await Task.Delay(500);
            }
        });
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

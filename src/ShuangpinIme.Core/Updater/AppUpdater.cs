using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using ShuangpinIme.Core.Models;

namespace ShuangpinIme.Core.Updater;

public sealed record AppUpdateCheckResult(
    bool Success,
    bool HasUpdate,
    string CurrentVersion,
    string LatestVersion,
    string Notes,
    string ReleasePageUrl,
    string DownloadUrl,
    string? ErrorMessage = null,
    string? InstallerSha256 = null,
    long InstallerSize = 0)
{
    public bool CanInstall => InstallerSha256 is not null && InstallerSize > 0 && DownloadUrl.Length > 0;
}

public static class AppUpdater
{
    public const string RepoOwner = "EasonMW";
    public const string RepoName = "XiaoShuangImePLUS";
    public const string ReleasesUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/latest";

    private const string ReleasesApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    private const string ManifestName = "update.json";
    private const string ReleaseTagUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/tag/";
    private const string ReleaseDownloadUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/";

    public static async Task<AppUpdateCheckResult> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("XiaoShuangIme-Updater");
        http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };

        return await CheckForUpdateAsync(http, currentVersion, ct);
    }

    internal static async Task<AppUpdateCheckResult> CheckForUpdateAsync(HttpClient http, string currentVersion, CancellationToken ct = default)
    {
        string? lastError = null;
        try
        {
            var manifest = await GetReleaseManifestAsync(http, ct);
            if (manifest is not null &&
                Version.TryParse(manifest.Version, out var latest) &&
                IsSha256(manifest.Sha256) && manifest.Size > 0)
            {
                return CreateUpdateResult(currentVersion, $"v{latest}", latest, manifest.Notes,
                    manifest.Sha256, manifest.Size);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            lastError = ex.Message;
        }

        // Releases published before the manifest was introduced still expose a digest through the API.
        try
        {
            string json = await http.GetStringAsync(ReleasesApiUrl, ct);
            var rel = JsonSerializer.Deserialize(json, CoreJsonContext.Default.GitHubReleaseInfo);
            if (rel is not null && Version.TryParse(rel.TagName.TrimStart('v', 'V'), out var latest))
            {
                string installerName = GetInstallerName(latest);
                var asset = rel.Assets.FirstOrDefault(asset => asset.Name == installerName);
                string? digest = asset?.Digest is { } value && value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                    ? value["sha256:".Length..] : null;

                return CreateUpdateResult(currentVersion, rel.TagName, latest, rel.Body, digest, asset?.Size ?? 0);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            lastError = ex.Message;
        }

        // A published tag can still be offered for manual download when its digest is unavailable.
        try
        {
            using var response = await http.GetAsync(ReleasesUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            var location = response.Headers.Location;
            if (IsRedirect(response.StatusCode) && location is not null)
            {
                var target = new Uri(new Uri(ReleasesUrl), location);
                if (target.AbsoluteUri.StartsWith(ReleaseTagUrl, StringComparison.Ordinal))
                {
                    string tag = target.AbsoluteUri[ReleaseTagUrl.Length..];
                    if (Version.TryParse(tag.TrimStart('v', 'V'), out var latest))
                        return CreateUpdateResult(currentVersion, tag, latest, "");
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            lastError = ex.Message;
        }

        return new AppUpdateCheckResult(false, false, currentVersion, currentVersion, "", ReleasesUrl, "",
            lastError ?? "无法连接更新服务器");
    }

    private static async Task<AppReleaseManifest?> GetReleaseManifestAsync(HttpClient http, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var source = new Uri($"{ReleasesUrl}/download/{ManifestName}");
        for (int redirectCount = 0; redirectCount <= 3; redirectCount++)
        {
            using var response = await http.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
            {
                source = new Uri(source, location);
                if (source.Scheme != Uri.UriSchemeHttps || !source.IsDefaultPort || source.UserInfo.Length != 0)
                    return null;

                bool isRepoManifest = source.Host == "github.com" &&
                    source.AbsoluteUri.StartsWith(ReleaseDownloadUrl, StringComparison.Ordinal) &&
                    source.AbsolutePath.EndsWith($"/{ManifestName}", StringComparison.Ordinal);
                if (!isRepoManifest && source.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    return null;

                continue;
            }

            if (!response.IsSuccessStatusCode) return null;
            await response.Content.LoadIntoBufferAsync(65_536, timeout.Token);
            string json = await response.Content.ReadAsStringAsync(timeout.Token);
            return JsonSerializer.Deserialize(json, CoreJsonContext.Default.AppReleaseManifest);
        }

        return null;
    }

    private static AppUpdateCheckResult CreateUpdateResult(string currentVersion, string tag, Version latest,
        string notes, string? digest = null, long size = 0)
    {
        notes = string.IsNullOrWhiteSpace(notes) ? $"GitHub Release {tag}" : notes.Trim();
        if (notes.Length > 240) notes = notes[..240] + "…";
        bool canInstall = IsSha256(digest) && size > 0;
        return new AppUpdateCheckResult(true, IsNewer(latest, currentVersion), currentVersion, latest.ToString(), notes,
            ReleaseTagUrl + tag, canInstall ? $"{ReleaseDownloadUrl}{tag}/{GetInstallerName(latest)}" : "",
            InstallerSha256: canInstall ? digest : null, InstallerSize: size);
    }

    public static async Task<(bool Success, string? InstallerPath, string? Error)> DownloadInstallerAsync(
        AppUpdateCheckResult update, Action<int>? onProgress = null, CancellationToken ct = default)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("XiaoShuangIme-Updater");
        return await DownloadInstallerAsync(http, update, onProgress, ct);
    }

    internal static async Task<(bool Success, string? InstallerPath, string? Error)> DownloadInstallerAsync(
        HttpClient http, AppUpdateCheckResult update, Action<int>? onProgress = null, CancellationToken ct = default)
    {
        if (!update.CanInstall || !update.HasUpdate)
            return (false, null, "GitHub 未提供可验证的安装包，请前往发布页下载。");

        byte[] expectedHash = Convert.FromHexString(update.InstallerSha256!);
        string downloadUrl = update.DownloadUrl;
        string[] candidateUrls =
        [
            downloadUrl,
            $"https://ghfast.top/{downloadUrl}",
            $"https://gh-proxy.com/{downloadUrl}"
        ];
        var workDir = Directory.CreateTempSubdirectory("XiaoShuangIme-update-");
        string partialPath = Path.Combine(workDir.FullName, "installer.download");
        string installerPath = Path.Combine(workDir.FullName, "XiaoShuangImePLUS_Setup.exe");
        string? lastError = null;
        try
        {
            foreach (string url in candidateUrls)
            {
                ct.ThrowIfCancellationRequested();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                try
                {
                    using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength is long contentLength && contentLength != update.InstallerSize)
                    {
                        lastError = "安装包大小与 GitHub 发布记录不一致。";
                        continue;
                    }

                    long downloaded = 0;
                    int lastPercent = -1;
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token))
                    await using (var target = File.Create(partialPath))
                    {
                        byte[] buffer = new byte[65536];
                        int read;
                        while ((read = await source.ReadAsync(buffer.AsMemory(), timeout.Token)) > 0)
                        {
                            downloaded += read;
                            if (downloaded > update.InstallerSize) break;
                            hash.AppendData(buffer.AsSpan(0, read));
                            await target.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                            int percent = (int)Math.Min(99, downloaded * 100.0 / update.InstallerSize);
                            if (percent != lastPercent)
                            {
                                lastPercent = percent;
                                onProgress?.Invoke(percent);
                            }
                        }
                    }

                    if (downloaded != update.InstallerSize || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), expectedHash))
                    {
                        lastError = "安装包 SHA-256 校验失败。";
                        continue;
                    }

                    ct.ThrowIfCancellationRequested();
                    onProgress?.Invoke(100);
                    File.Move(partialPath, installerPath);
                    return (true, installerPath, null);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    lastError = ex is OperationCanceledException ? "下载安装包超时。" : ex.Message;
                }
            }

            return (false, null, lastError ?? "下载失败");
        }
        finally
        {
            if (!File.Exists(installerPath))
            {
                try
                {
                    File.Delete(partialPath);
                    workDir.Delete();
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static string GetInstallerName(Version version) => $"XiaoShuangImePLUS_Setup_{version}.exe";

    private static bool IsSha256(string? hex) => hex is { Length: 64 } && hex.All(Uri.IsHexDigit);

    private static bool IsNewer(Version latest, string currentVersion) =>
        !Version.TryParse(currentVersion.TrimStart('v', 'V'), out var current) || latest > current;
}

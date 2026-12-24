using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RePKGStudio.Core;

public sealed class UpdateCheckResult
{
    public string CurrentVersion { get; set; } = "";
    public string LatestVersion { get; set; } = "";
    public string LatestTag { get; set; } = "";
    public bool HasUpdate { get; set; }
    public string ReleaseTitle { get; set; } = "";
    public string ReleaseNotes { get; set; } = "";
    public string HtmlUrl { get; set; } = "";
    public string? DownloadUrl { get; set; }
    public string? AssetName { get; set; }
    public string? Digest { get; set; }
    public long AssetSizeBytes { get; set; }
    public string PublishedAt { get; set; } = "";
}

public static class AutoUpdater
{
    public const string CurrentVersionString = "2.2.1";
    public const string GithubRepo = "Fkiniar/WallpaperPNG-Studio";
    private const string LatestReleaseApi = $"https://api.github.com/repos/{GithubRepo}/releases/latest";
    private const string ReleasesPageUrl = $"https://github.com/{GithubRepo}/releases";

    private static readonly HttpClient SharedHttp = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(12)
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("WallpaperPNG-Studio", CurrentVersionString));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(string? overrideCurrentVersion = null, CancellationToken ct = default)
    {
        string curVerStr = overrideCurrentVersion ?? CurrentVersionString;
        Version curVer = ParseSemVer(curVerStr);

        using var resp = await SharedHttp.GetAsync(LatestReleaseApi, ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"连接 GitHub 更新接口返回状态码 {(int)resp.StatusCode}");
        }

        string json = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string tagName = root.TryGetProperty("tag_name", out var tp) ? tp.GetString() ?? "" : "";
        string relName = root.TryGetProperty("name", out var np) ? np.GetString() ?? tagName : tagName;
        string body = root.TryGetProperty("body", out var bp) ? bp.GetString() ?? "" : "";
        string htmlUrl = root.TryGetProperty("html_url", out var hp) ? hp.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;
        string pubAt = root.TryGetProperty("published_at", out var pp) ? pp.GetString() ?? "" : "";

        Version latestVer = ParseSemVer(tagName);
        bool hasUpdate = latestVer > curVer;

        // Pick best matching .exe asset (match Lite vs Standalone based on running EXE size)
        bool preferStandalone = false;
        try
        {
            string? selfPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(selfPath) && File.Exists(selfPath))
            {
                preferStandalone = new FileInfo(selfPath).Length > 20 * 1024 * 1024;
            }
        }
        catch { }

        string? bestUrl = null;
        string? bestName = null;
        string? digest = null;
        long bestSize = 0;
        int bestScore = -1;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                string dlUrl = asset.TryGetProperty("browser_download_url", out var du) ? du.GetString() ?? "" : "";
                long size = asset.TryGetProperty("size", out var sz) && sz.TryGetInt64(out long s) ? s : 0;

                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(dlUrl))
                    continue;

                string lower = name.ToLowerInvariant();
                bool isStandaloneAsset = lower.Contains("standalone") || lower.Contains("full") || size > 20 * 1024 * 1024;
                int score = (preferStandalone == isStandaloneAsset) ? 100 : 50;
                if (lower.Contains("wallpaperpng")) score += 10;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestUrl = dlUrl;
                    bestName = name;
                    bestSize = size;
                    digest = asset.TryGetProperty("digest",out var hash) ? hash.GetString() : null;
                }
            }
        }

        return new UpdateCheckResult
        {
            CurrentVersion = curVerStr,
            LatestVersion = FormatCleanVersion(tagName, latestVer),
            LatestTag = tagName,
            HasUpdate = hasUpdate,
            ReleaseTitle = string.IsNullOrWhiteSpace(relName) ? tagName : relName,
            ReleaseNotes = string.IsNullOrWhiteSpace(body) ? "包含性能优化与功能增强。" : body,
            HtmlUrl = htmlUrl,
            DownloadUrl = bestUrl,
            AssetName = bestName,
            AssetSizeBytes = bestSize, Digest = digest,
            PublishedAt = pubAt
        };
    }

    public static async Task<string> DownloadUpdateToTempAsync(
        string downloadUrl,
        long expectedSize, string digest,
        string targetExePath,
        Action<long, long>? onProgress = null,
        CancellationToken ct = default)
    {
        using var dlClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        dlClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("WallpaperPNG-Studio", CurrentVersionString));

        string tempPath = targetExePath + ".update.tmp";
        if (File.Exists(tempPath))
        {
            try { File.Delete(tempPath); } catch { }
        }

        using var resp = await dlClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        long totalBytes = resp.Content.Headers.ContentLength ?? expectedSize;
        await using (var netStream = await resp.Content.ReadAsStreamAsync(ct))
        await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
        {
            byte[] buf = new byte[65536];
            long downloaded = 0;
            long lastReported = 0;

            while (true)
            {
                int read = await netStream.ReadAsync(buf, ct);
                if (read <= 0) break;
                await fileStream.WriteAsync(buf.AsMemory(0, read), ct);
                downloaded += read;

                if (downloaded - lastReported >= 65536 || downloaded == totalBytes)
                {
                    lastReported = downloaded;
                    onProgress?.Invoke(downloaded, totalBytes);
                }
            }
        }

        try
        {
            VerifyValidWindowsPeExecutable(tempPath, expectedSize);
            await using var file = File.OpenRead(tempPath);
            string actual = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(file,ct));
            if (!string.Equals("sha256:" + actual,digest,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新包 SHA-256 校验失败，已取消更新。");
        }
        catch { File.Delete(tempPath); throw; }
        return tempPath;
    }

    public static void VerifyValidWindowsPeExecutable(string filePath, long expectedSize = 0)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists || fi.Length < 256 * 1024)
            throw new InvalidDataException("下载的更新包文件体积异常，已中止替换以保护原程序。");

        if (expectedSize > 0 && fi.Length != expectedSize)
            throw new InvalidDataException($"下载文件不完整（实际 {fi.Length} 字节，预期 {expectedSize} 字节）。");

        Span<byte> mz = stackalloc byte[2];
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (fs.Read(mz) != 2 || mz[0] != (byte)'M' || mz[1] != (byte)'Z')
            throw new InvalidDataException("下载的文件不是有效的 Windows EXE 可执行程序。");
    }

    public static async Task ApplyHotSwapAndRestart(string tempNewExePath, string currentExePath)
    {
        VerifyValidWindowsPeExecutable(tempNewExePath);
        string backup = currentExePath + ".previous";
        string rollback = backup + "." + Guid.NewGuid().ToString("N");
        string signal = "WallpaperPNG-" + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false,EventResetMode.ManualReset,signal);
        File.Move(currentExePath,rollback);
        try
        {
            File.Move(tempNewExePath,currentExePath);
            var info = new ProcessStartInfo(currentExePath) {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(currentExePath)!
            };
            info.Environment["WPNG_START_SIGNAL"] = signal;
            using var child = Process.Start(info) ?? throw new IOException("无法启动新版本");
            for (int i=0; i<900; i++)
            {
                if (ready.WaitOne(0)) break;
                if (child.HasExited) throw new IOException("新版本启动失败，已请求恢复原版");
                await Task.Delay(100);
            }
            if (!ready.WaitOne(0))
            {
                if (!child.HasExited) { child.Kill(); await child.WaitForExitAsync(); }
                throw new TimeoutException("新版本未在 90 秒内完成初始化，已请求恢复原版");
            }
        }
        catch
        {
            File.Move(rollback,currentExePath,true);
            throw;
        }
        // Keep one known-good binary for manual recovery.
        try { File.Move(rollback,backup,true); }
        catch (IOException) { /* The uniquely named rollback file is still available. */ }
    }

    public static Version ParseSemVer(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new Version(0, 0, 0);
        string s = raw.Trim().TrimStart('v', 'V');
        int dash = s.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) s = s[..dash];

        string[] parts = s.Split('.', StringSplitOptions.RemoveEmptyEntries);
        int major = parts.Length > 0 && int.TryParse(parts[0], out int m0) ? m0 : 0;
        int minor = parts.Length > 1 && int.TryParse(parts[1], out int m1) ? m1 : 0;
        int patch = parts.Length > 2 && int.TryParse(parts[2], out int m2) ? m2 : 0;
        int rev = parts.Length > 3 && int.TryParse(parts[3], out int m3) ? m3 : 0;

        return parts.Length > 3
            ? new Version(major, minor, patch, rev)
            : new Version(major, minor, patch);
    }

    private static string FormatCleanVersion(string rawTag, Version parsed)
    {
        if (!string.IsNullOrWhiteSpace(rawTag))
            return rawTag.StartsWith('v') || rawTag.StartsWith('V') ? "v" + rawTag[1..] : "v" + rawTag;
        return $"v{parsed.Major}.{parsed.Minor}.{Math.Max(0, parsed.Build)}";
    }
}

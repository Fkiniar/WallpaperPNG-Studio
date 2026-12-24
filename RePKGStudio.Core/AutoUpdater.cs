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
    public long AssetSizeBytes { get; set; }
    public string PublishedAt { get; set; } = "";
}

public static class AutoUpdater
{
    public const string CurrentVersionString = "2.1.0";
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

    /// <summary>
    /// Cleans up leftover *.old backup executables from a previous hot-update in the same folder.
    /// </summary>
    public static void CleanupOldBackups(string? currentExePath = null)
    {
        try
        {
            string? exe = currentExePath ?? Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

            string? dir = Path.GetDirectoryName(exe);
            string baseName = Path.GetFileName(exe);
            if (string.IsNullOrEmpty(dir)) return;

            foreach (var f in Directory.GetFiles(dir, $"{baseName}*.old"))
            {
                try { File.Delete(f); } catch { }
            }
        }
        catch
        {
            // Best-effort cleanup
        }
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
            AssetSizeBytes = bestSize,
            PublishedAt = pubAt
        };
    }

    public static async Task<string> DownloadUpdateToTempAsync(
        string downloadUrl,
        long expectedSize,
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

        VerifyValidWindowsPeExecutable(tempPath, expectedSize);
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

    /// <summary>
    /// Atomically hot-swaps the currently running Windows EXE by renaming the running binary to .old,
    /// placing the verified new binary in its original path, and spawning the updated process.
    /// </summary>
    public static void ApplyHotSwapAndRestart(string tempNewExePath, string currentExePath)
    {
        VerifyValidWindowsPeExecutable(tempNewExePath);

        string backupOldPath = currentExePath + ".old";
        try
        {
            if (File.Exists(backupOldPath))
                File.Delete(backupOldPath);
        }
        catch
        {
            backupOldPath = $"{currentExePath}.{Environment.TickCount}.old";
        }

        try
        {
            // Windows NTFS allows renaming an actively executing .exe!
            File.Move(currentExePath, backupOldPath);
            try
            {
                File.Move(tempNewExePath, currentExePath);
            }
            catch
            {
                // Rollback immediately so user is never left without their EXE
                if (!File.Exists(currentExePath) && File.Exists(backupOldPath))
                    File.Move(backupOldPath, currentExePath);
                throw;
            }

            Process.Start(new ProcessStartInfo(currentExePath)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(currentExePath) ?? ""
            });
        }
        catch
        {
            // Fallback: post-exit cmd swap script if filesystem blocks live rename
            string script = $"/c ping 127.0.0.1 -n 2 > nul & move /y \"{tempNewExePath}\" \"{currentExePath}\" > nul & start \"\" \"{currentExePath}\"";
            Process.Start(new ProcessStartInfo("cmd.exe", script)
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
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

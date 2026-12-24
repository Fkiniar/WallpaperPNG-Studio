using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;

namespace RePKGStudio.Core;

public sealed class MobileGallerySnapshot
{
    public List<SteamAccountInfo> Accounts { get; set; } = new();
    public string? ActiveAccountId32 { get; set; }
    public List<WallpaperItem> Items { get; set; } = new();
}

public sealed class LanMobileServer : IDisposable
{
    private readonly Func<MobileGallerySnapshot> _snapshotProvider;
    private readonly Func<byte[]> _mobileHtmlProvider;
    private readonly Func<byte[]?>? _appIconPngProvider;
    private readonly PreviewCache _previewCache = new();
    private readonly SemaphoreSlim _decoders = new(2);
    private (string Key, byte[] Data)? _cachedPkgVideo;
    private readonly object _videoLock = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private int _connectedClientsCount;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public int Port { get; private set; }
    public bool IsRunning => _listener != null;
    public int TotalRequestsServed => _connectedClientsCount;
    public string AccessToken { get; private set; } = GenerateSecureToken();

    private static string GenerateSecureToken()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(16);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public void RegenerateToken() => AccessToken = GenerateSecureToken();

    public LanMobileServer(
        Func<MobileGallerySnapshot> snapshotProvider,
        Func<byte[]> mobileHtmlProvider,
        Func<byte[]?>? appIconPngProvider = null)
    {
        _snapshotProvider = snapshotProvider;
        _mobileHtmlProvider = mobileHtmlProvider;
        _appIconPngProvider = appIconPngProvider;
    }

    public int Start(int preferredPort = 19431)
    {
        if (IsRunning) return Port;

        TcpListener? bound = null;
        int chosenPort = 0;

        for (int p = preferredPort; p < preferredPort + 15; p++)
        {
            try
            {
                var candidate = new TcpListener(IPAddress.Any, p);
                candidate.Start(64);
                bound = candidate;
                chosenPort = p;
                break;
            }
            catch
            {
                // Port in use, try next
            }
        }

        if (bound == null)
        {
            bound = new TcpListener(IPAddress.Any, 0);
            bound.Start(64);
            chosenPort = ((IPEndPoint)bound.LocalEndpoint).Port;
        }

        _listener = bound;
        Port = chosenPort;
        AccessToken = GenerateSecureToken();
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token));
        return Port;
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        _cts = null;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await listener.AcceptTcpClientAsync(ct);
                client.NoDelay = true;
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.ReceiveTimeout = 15000;
            client.SendTimeout = 30000;
            await using NetworkStream stream = client.GetStream();

            // Read HTTP request headers (up to 32 KB)
            byte[] headerBuf = new byte[32768];
            int totalRead = 0;
            int headerEnd = -1;

            while (totalRead < headerBuf.Length)
            {
                int n = await stream.ReadAsync(headerBuf.AsMemory(totalRead, headerBuf.Length - totalRead), ct);
                if (n <= 0) return;
                totalRead += n;
                headerEnd = FindHeaderEnd(headerBuf, totalRead);
                if (headerEnd >= 0) break;
            }

            if (headerEnd < 0) return;

            string headerText = Encoding.ASCII.GetString(headerBuf, 0, headerEnd);
            string[] lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return;

            string[] reqParts = lines[0].Split(' ');
            if (reqParts.Length < 2) return;

            string method = reqParts[0].ToUpperInvariant();
            string rawTarget = reqParts[1];

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0)
                {
                    headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
                }
            }

            Interlocked.Increment(ref _connectedClientsCount);

            if (method == "OPTIONS")
            {
                await WriteSimpleResponseAsync(stream, 204, "No Content", "text/plain", Array.Empty<byte>(), ct);
                return;
            }

            int qIdx = rawTarget.IndexOf('?');
            string routePath = (qIdx >= 0 ? rawTarget[..qIdx] : rawTarget).ToLowerInvariant();
            string queryStr = qIdx >= 0 ? rawTarget[(qIdx + 1)..] : "";
            var query = HttpUtility.ParseQueryString(queryStr);
            headers.TryGetValue("Range", out string? rangeHeader);
            headers.TryGetValue("Cookie", out string? cookieHeader);

            // Enforce 128-bit ephemeral AccessToken check (via ?k=<token> OR wpng_auth Cookie)
            if (!IsAuthorized(query["k"], cookieHeader))
            {
                const string deniedHtml = "<!DOCTYPE html><html><head><meta charset='utf-8'/><meta name='viewport' content='width=device-width,initial-scale=1'/></head><body style='background:#080a0f;color:#f1f5f9;font-family:sans-serif;display:flex;align-items:center;justify-content:center;height:90vh;text-align:center;padding:24px;'><div><h2 style='color:#34d399;'>🔒 访问受动态密钥保护</h2><p style='color:#94a3b8;line-height:1.6;'>该连接需要一次性安全口令，请在电脑端 WallpaperPNG Studio 的「📱 手机伴侣」窗口重新扫描最新二维码。</p></div></body></html>";
                await WriteSimpleResponseAsync(stream, 403, "Forbidden", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(deniedHtml), ct);
                return;
            }

            try
            {
                await RouteRequestAsync(stream, routePath, query, rangeHeader, ct);
            }
            catch (Exception ex)
            {
                byte[] errBytes = JsonSerializer.SerializeToUtf8Bytes(new { error = ex.Message }, JsonOpts);
                await WriteSimpleResponseAsync(stream, 500, "Internal Server Error", "application/json; charset=utf-8", errBytes, ct);
            }
        }
    }

    private async Task RouteRequestAsync(
        NetworkStream stream,
        string path,
        System.Collections.Specialized.NameValueCollection query,
        string? rangeHeader,
        CancellationToken ct)
    {
        if (path == "/" || path == "/index.html")
        {
            byte[] html = _mobileHtmlProvider();
            string cookieHdr = $"Cache-Control: no-cache\r\nSet-Cookie: wpng_auth={AccessToken}; Path=/; HttpOnly; SameSite=Lax";
            await WriteSimpleResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", html, ct, cookieHdr);
            return;
        }

        if (path == "/manifest.json")
        {
            const string manifest = """
            {
              "name": "WallpaperPNG 手机壁纸工坊",
              "short_name": "壁纸工坊",
              "start_url": "/",
              "display": "standalone",
              "background_color": "#080a0f",
              "theme_color": "#080a0f",
              "icons": [
                { "src": "/icon.png?v=222", "sizes": "256x256", "type": "image/png" }
              ]
            }
            """;
            await WriteSimpleResponseAsync(stream, 200, "OK", "application/manifest+json; charset=utf-8", Encoding.UTF8.GetBytes(manifest), ct);
            return;
        }

        if (path == "/icon.png" || path == "/favicon.ico")
        {
            byte[]? icon = _appIconPngProvider?.Invoke();
            if (icon != null && icon.Length > 0)
                await WriteSimpleResponseAsync(stream, 200, "OK", "image/png", icon, ct, "Cache-Control: private, max-age=86400");
            else
                await WriteSimpleResponseAsync(stream, 404, "Not Found", "text/plain", Array.Empty<byte>(), ct);
            return;
        }

        var snap = _snapshotProvider();

        if (path == "/api/wallpapers")
        {
            var dto = new
            {
                accounts = snap.Accounts,
                activeAccountId32 = snap.ActiveAccountId32,
                items = snap.Items.Select(x => new
                {
                    id = x.Id,
                    title = x.Title,
                    kind = x.Kind.ToString().ToLowerInvariant(),
                    hasPreview = (!string.IsNullOrEmpty(x.PreviewPath) && File.Exists(x.PreviewPath)) || x.LooseImages.Count > 0 || !string.IsNullOrEmpty(x.PkgPath),
                    isAnimatedPreview = x.PreviewPath != null && x.PreviewPath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase),
                    hasPkg = !string.IsNullOrEmpty(x.PkgPath),
                    hasVideo = !string.IsNullOrEmpty(x.VideoPath),
                    looseImageCount = x.LooseImages.Count,
                    totalBytes = x.TotalBytes,
                    updatedUnixMs = x.UpdatedUnixMs,
                    tags = x.Tags,
                    subscribedBy = x.SubscribedByAccountIds,
                    isLocalProject = x.IsLocalProject,
                    isExternalDrop = x.IsExternalDrop
                }).ToList()
            };
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(dto, JsonOpts);
            await WriteSimpleResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", json, ct, "Cache-Control: no-cache");
            return;
        }

        string id = query["id"] ?? "";
        WallpaperItem? item = snap.Items.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (item == null)
        {
            await WriteSimpleResponseAsync(stream, 404, "Not Found", "text/plain", Encoding.UTF8.GetBytes("Item not found"), ct);
            return;
        }

        if (path == "/api/inspect")
        {
            var inspected = WallpaperExporter.InspectWallpaper(item);
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(inspected, JsonOpts);
            await WriteSimpleResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", json, ct);
            return;
        }

        if (path == "/api/preview")
        {
            string? file = item.PreviewPath;
            if ((string.IsNullOrEmpty(file) || !File.Exists(file)) && item.LooseImages.Count > 0)
                file = item.LooseImages[0];

            if (!string.IsNullOrEmpty(file) && File.Exists(file))
            {
                byte[] bytes = await File.ReadAllBytesAsync(file, ct);
                await WriteSimpleResponseAsync(stream, 200, "OK", GuessImageMime(file), bytes, ct, "Cache-Control: private, max-age=3600");
                return;
            }

            if (!string.IsNullOrEmpty(item.PkgPath) && File.Exists(item.PkgPath))
            {
                var ins = WallpaperExporter.InspectWallpaper(item);
                var firstTex = ins.Textures.FirstOrDefault(t => !t.IsVideoTexture);
                if (firstTex != null)
                {
                    await ServeTexAsync(stream, item, firstTex.EntryPath, 420, ct);
                    return;
                }
            }

            await WriteSimpleResponseAsync(stream, 404, "Not Found", "text/plain", Array.Empty<byte>(), ct);
            return;
        }

        if (path == "/api/tex")
        {
            string entry = query["entry"] ?? "";
            int maxEdge = int.TryParse(query["max"], out int m) ? m : 1440;
            await ServeTexAsync(stream, item, entry, maxEdge, ct);
            return;
        }

        if (path == "/api/looseimg")
        {
            int idx = int.TryParse(query["idx"], out int i) ? i : 0;
            if (idx >= 0 && idx < item.LooseImages.Count && File.Exists(item.LooseImages[idx]))
            {
                byte[] bytes = await File.ReadAllBytesAsync(item.LooseImages[idx], ct);
                await WriteSimpleResponseAsync(stream, 200, "OK", GuessImageMime(item.LooseImages[idx]), bytes, ct, "Cache-Control: private, max-age=3600");
                return;
            }
            await WriteSimpleResponseAsync(stream, 404, "Not Found", "text/plain", Array.Empty<byte>(), ct);
            return;
        }

        if (path == "/api/crop")
        {
            string? entry = query["entry"];
            int looseIdx = int.TryParse(query["loose"], out int li) ? li : -1;
            double nx = ParseDouble(query["x"], 0.0);
            double ny = ParseDouble(query["y"], 0.0);
            double nw = ParseDouble(query["w"], 1.0);
            double nh = ParseDouble(query["h"], 1.0);
            bool download = query["dl"] == "1";

            byte[] png = WallpaperExporter.CropWallpaperToPngBytes(item, entry, looseIdx, nx, ny, nw, nh);
            string safeTitle = WallpaperExporter.SanitizeFileName(item.Title, item.Id);
            string encodedFileName = Uri.EscapeDataString($"{safeTitle}_手机壁纸.png");
            string disp = download
                ? $"Content-Disposition: attachment; filename=\"wallpaper.png\"; filename*=UTF-8''{encodedFileName}"
                : $"Content-Disposition: inline; filename=\"wallpaper.png\"; filename*=UTF-8''{encodedFileName}";

            await WriteSimpleResponseAsync(stream, 200, "OK", "image/png", png, ct, disp);
            return;
        }

        if (path == "/api/video")
        {
            if (string.IsNullOrEmpty(item.VideoPath) || !File.Exists(item.VideoPath))
            {
                await WriteSimpleResponseAsync(stream, 404, "Not Found", "text/plain", Array.Empty<byte>(), ct);
                return;
            }

            string ext = Path.GetExtension(item.VideoPath).ToLowerInvariant();
            string mime = ext == ".webm" ? "video/webm" : "video/mp4";
            bool download = query["dl"] == "1";
            string safeTitle = WallpaperExporter.SanitizeFileName(item.Title, item.Id);
            string? extraDisp = download
                ? $"Content-Disposition: attachment; filename=\"wallpaper{ext}\"; filename*=UTF-8''{Uri.EscapeDataString(safeTitle + ext)}"
                : null;

            await ServeFileRangeAsync(stream, item.VideoPath, mime, rangeHeader, extraDisp, ct);
            return;
        }

        if (path == "/api/pkgvideo")
        {
            string entry = query["entry"] ?? "";
            bool saveVideo = query["dl"] == "1";
            if (item.PkgPath is string pathToPkg && TexDecoder.LocateVideo(pathToPkg,entry) is { } slice)
            {
                string name = Uri.EscapeDataString(WallpaperExporter.SanitizeFileName(item.Title,item.Id) + ".mp4");
                await ServeFileRangeAsync(stream,pathToPkg,"video/mp4",rangeHeader,
                    saveVideo ? $"Content-Disposition: attachment; filename*=UTF-8''{name}" : null,
                    ct,slice.Offset,slice.Length);
                return;
            }
            string key = $"{item.Id}|{entry}|{item.UpdatedUnixMs}";
            byte[]? mp4 = null;

            lock (_videoLock)
            {
                if (_cachedPkgVideo.HasValue && _cachedPkgVideo.Value.Key == key)
                    mp4 = _cachedPkgVideo.Value.Data;
                else
                {
                    _cachedPkgVideo = null;
                    mp4 = WallpaperExporter.ReadEmbeddedVideoBytes(item, entry);
                    if (mp4 is { Length: <= 134217728 }) _cachedPkgVideo = (key,mp4);
                }
            }

            if (mp4 == null)
            {
                await WriteSimpleResponseAsync(stream, 404, "Not Found", "text/plain", Array.Empty<byte>(), ct);
                return;
            }

            bool download = query["dl"] == "1";
            string safeTitle = WallpaperExporter.SanitizeFileName(item.Title, item.Id);
            string? extraDisp = download
                ? $"Content-Disposition: attachment; filename=\"wallpaper.mp4\"; filename*=UTF-8''{Uri.EscapeDataString(safeTitle + ".mp4")}"
                : null;

            await ServeMemoryRangeAsync(stream, mp4, "video/mp4", rangeHeader, extraDisp, ct);
            return;
        }

        await WriteSimpleResponseAsync(stream, 404, "Not Found", "text/plain", Encoding.UTF8.GetBytes("Not Found"), ct);
    }

    private async Task ServeTexAsync(NetworkStream stream, WallpaperItem item, string entry, int maxEdge, CancellationToken ct)
    {
        string key = $"{item.Id}|{item.UpdatedUnixMs}|{entry}|{maxEdge}";
        if (!_previewCache.TryGet(key, out var value))
        {
            await _decoders.WaitAsync(ct);
            try
            {
                if (!_previewCache.TryGet(key, out value))
                {
                    byte[] bytes = WallpaperExporter.ReadTexturePreviewBytes(item,entry,maxEdge,out string mime);
                    value = (bytes,mime);
                    if (maxEdge is > 0 and <= 1600) _previewCache.Put(key,value);
                }
            }
            finally { _decoders.Release(); }
        }
        await WriteSimpleResponseAsync(stream,200,"OK",value.Mime,value.Bytes,ct,"Cache-Control: private, max-age=3600");
    }

    private static async Task ServeFileRangeAsync(
        NetworkStream stream,
        string filePath,
        string mime,
        string? rangeHeader,
        string? extraHeader,
        CancellationToken ct, long offset = 0, long? length = null)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        long total = length ?? fs.Length;
        long start = 0, end = total - 1;
        bool partial = !string.IsNullOrEmpty(rangeHeader);
        if (partial && !TryParseHttpRange(rangeHeader!, total, long.MaxValue, out start, out end))
        {
            await WriteSimpleResponseAsync(stream,416,"Range Not Satisfiable","text/plain",Array.Empty<byte>(),ct,$"Content-Range: bytes */{total}");
            return;
        }
        long remaining = end - start + 1;
        fs.Position = offset + start;
        var sb = new StringBuilder(partial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
        if (partial) sb.Append($"Content-Range: bytes {start}-{end}/{total}\r\n");
        sb.Append($"Content-Type: {mime}\r\nAccept-Ranges: bytes\r\nContent-Length: {remaining}\r\nConnection: close\r\n");
        if (extraHeader != null) sb.Append(extraHeader).Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.Append("\r\n").ToString()),ct);
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            while (remaining > 0)
            {
                int count = await fs.ReadAsync(buffer.AsMemory(0,(int)Math.Min(65536,remaining)),ct);
                if (count == 0) throw new EndOfStreamException();
                await stream.WriteAsync(buffer.AsMemory(0,count),ct);
                remaining -= count;
            }
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static async Task ServeMemoryRangeAsync(
        NetworkStream stream,
        byte[] data,
        string mime,
        string? rangeHeader,
        string? extraHeader,
        CancellationToken ct)
    {
        long total = data.Length;
        const int maxChunk = int.MaxValue;

        if (!string.IsNullOrEmpty(rangeHeader) && !TryParseHttpRange(rangeHeader,total,maxChunk,out _,out _))
        {
            await WriteSimpleResponseAsync(stream,416,"Range Not Satisfiable","text/plain",Array.Empty<byte>(),ct,$"Content-Range: bytes */{total}");
            return;
        }
        if (!string.IsNullOrEmpty(rangeHeader) && TryParseHttpRange(rangeHeader, total, maxChunk, out long start, out long end))
        {
            int len = (int)(end - start + 1);
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 206 Partial Content\r\n");
            sb.Append($"Content-Type: {mime}\r\n");
            sb.Append("Accept-Ranges: bytes\r\n");
            sb.Append($"Content-Range: bytes {start}-{end}/{total}\r\n");
            sb.Append($"Content-Length: {len}\r\n");
            sb.Append("Access-Control-Allow-Origin: *\r\n");
            sb.Append("Connection: close\r\n");
            if (!string.IsNullOrEmpty(extraHeader)) sb.Append(extraHeader).Append("\r\n");
            sb.Append("\r\n");

            await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct);
            await stream.WriteAsync(data.AsMemory((int)start, len), ct);
            return;
        }

        string extra = $"Accept-Ranges: bytes" + (string.IsNullOrEmpty(extraHeader) ? "" : $"\r\n{extraHeader}");
        await WriteSimpleResponseAsync(stream, 200, "OK", mime, data, ct, extra);
    }

    private static async Task WriteSimpleResponseAsync(
        NetworkStream stream,
        int status,
        string reason,
        string contentType,
        byte[] body,
        CancellationToken ct,
        string? extraHeader = null)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status} {reason}\r\n");
        sb.Append($"Content-Type: {contentType}\r\n");
        sb.Append($"Content-Length: {body.Length}\r\n");
        sb.Append("Access-Control-Allow-Origin: *\r\n");
        sb.Append("Connection: close\r\n");
        if (!string.IsNullOrEmpty(extraHeader))
            sb.Append(extraHeader).Append("\r\n");
        sb.Append("\r\n");

        byte[] hdrBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(hdrBytes, ct);
        if (body.Length > 0)
            await stream.WriteAsync(body, ct);
    }

    private static bool TryParseHttpRange(string rangeHeader, long totalLength, long maxChunk, out long start, out long end)
    {
        start = 0;
        end = totalLength - 1;
        if (totalLength <= 0 || !rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
            return false;

        string spec = rangeHeader[6..].Split(',')[0].Trim();
        int dash = spec.IndexOf('-');
        if (dash < 0) return false;

        string sPart = spec[..dash];
        string ePart = spec[(dash + 1)..];

        if (string.IsNullOrEmpty(sPart))
        {
            // Suffix range bytes=-500
            if (!long.TryParse(ePart, out long suffixLen) || suffixLen <= 0) return false;
            start = Math.Max(0, totalLength - suffixLen);
            end = totalLength - 1;
            return true;
        }

        if (!long.TryParse(sPart, out start) || start < 0 || start >= totalLength)
            return false;

        if (!string.IsNullOrEmpty(ePart) && !long.TryParse(ePart,out _)) return false;
        if (!string.IsNullOrEmpty(ePart) && long.TryParse(ePart, out long parsedEnd))
            end = Math.Min(parsedEnd, totalLength - 1);
        else
            end = start + Math.Min(totalLength - start, maxChunk) - 1;

        return end >= start;
    }

    private bool IsAuthorized(string? queryToken, string? cookieHeader)
    {
        string expected = AccessToken;
        if (string.IsNullOrEmpty(expected)) return true;

        if (!string.IsNullOrEmpty(queryToken) &&
            CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(queryToken), Encoding.ASCII.GetBytes(expected)))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(cookieHeader))
        {
            foreach (var part in cookieHeader.Split(';'))
            {
                string trimmed = part.Trim();
                if (trimmed.StartsWith("wpng_auth=", StringComparison.Ordinal))
                {
                    string val = trimmed["wpng_auth=".Length..].Trim();
                    if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(val), Encoding.ASCII.GetBytes(expected)))
                        return true;
                }
            }
        }

        return false;
    }

    private static int FindHeaderEnd(byte[] buf, int len)
    {
        for (int i = 0; i <= len - 4; i++)
        {
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static double ParseDouble(string? s, double defVal) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : defVal;

    private static string GuessImageMime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        _ => "image/jpeg"
    };

    public void Dispose() => Stop();
}

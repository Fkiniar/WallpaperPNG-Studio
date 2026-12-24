using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using RePKGStudio.Core;

namespace RePKGStudio.App;

public sealed class MainForm : Form
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly WebView2 _webView;
    private readonly AppSettings _settings;
    private readonly ConcurrentDictionary<string, WallpaperItem> _itemsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly PreviewCache _thumbCache = new();
    private volatile MobileGallerySnapshot _shared = new();
    private (string Key, byte[] Data)? _cachedEmbeddedMedia;
    private readonly object _mediaCacheLock = new();
    private LanMobileServer? _mobileServer;
    private readonly CloudflareTunnelManager _tunnelManager = new();
    private List<SteamAccountInfo> _lastAccounts = new();
    private string? _lastActiveAccountId32;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public MainForm()
    {
        _settings = AppSettings.Load();

        Text = $"WallpaperPNG Studio v{AutoUpdater.CurrentVersionString} — 壁纸高清导图工作台";
        Width = 1380;
        Height = 880;
        MinimumSize = new Size(1020, 660);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(11, 13, 18);
        ForeColor = Color.White;
        Icon = CreateStudioIcon();

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(11, 13, 18)
        };
        Controls.Add(_webView);

        HandleCreated += (_, _) => ApplyImmersiveDarkTitleBar();
        Load += async (_, _) => await InitializeWebViewAsync();
        FormClosed += (_, _) =>
        {
            _tunnelManager.Dispose();
            _mobileServer?.Dispose();
        };
    }

    private void ApplyImmersiveDarkTitleBar()
    {
        try
        {
            int useDark = 1;
            if (DwmSetWindowAttribute(Handle, 20, ref useDark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(Handle, 19, ref useDark, sizeof(int));
            }
        }
        catch
        {
            // Older Windows build fallback
        }
    }

    private static Icon CreateStudioIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string? icoRes = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase));
            if (icoRes != null)
            {
                using var stream = asm.GetManifestResourceStream(icoRes)!;
                return new Icon(stream);
            }
        }
        catch
        {
            // Fallback to procedural icon
        }

        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new LinearGradientBrush(
                new Rectangle(4, 4, 56, 56),
                Color.FromArgb(16, 185, 129),
                Color.FromArgb(14, 116, 144),
                45f);

            using var path = RoundedRect(new Rectangle(4, 4, 56, 56), 14);
            g.FillPath(bgBrush, path);

            // Inner dark frame
            using var innerPath = RoundedRect(new Rectangle(10, 10, 44, 44), 10);
            using var innerBrush = new SolidBrush(Color.FromArgb(15, 20, 28));
            g.FillPath(innerBrush, innerPath);

            // Stylized mountain + sun wallpaper glyph
            using var sunBrush = new SolidBrush(Color.FromArgb(52, 211, 153));
            g.FillEllipse(sunBrush, 36, 17, 10, 10);

            using var mtnBrush1 = new LinearGradientBrush(
                new Rectangle(12, 26, 40, 26),
                Color.FromArgb(45, 212, 191),
                Color.FromArgb(16, 185, 129),
                90f);
            PointF[] mtn =
            {
                new(12, 48),
                new(25, 28),
                new(35, 39),
                new(42, 31),
                new(52, 48)
            };
            g.FillPolygon(mtnBrush1, mtn);
        }

        IntPtr hIcon = bmp.GetHicon();
        using var temp = Icon.FromHandle(hIcon);
        return (Icon)temp.Clone();
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WallpaperPNG",
                "WebView2Cache");
            Directory.CreateDirectory(cacheDir);

            var env = await CoreWebView2Environment.CreateAsync(null, cacheDir);
            await _webView.EnsureCoreWebView2Async(env);

            var core = _webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            core.AddWebResourceRequestedFilter("https://app.local/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnWebResourceRequested;
            core.WebMessageReceived += OnWebMessageReceived;

            core.Navigate("https://app.local/index.html");
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"初始化界面引擎 (Edge WebView2) 失败：\n{ex.Message}\n\n请确认系统已启用 Microsoft Edge WebView2 Runtime。",
                "WallpaperPNG Studio",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var uri = new Uri(e.Request.Uri);
        string path = uri.AbsolutePath.ToLowerInvariant();

        if (path is "/icon.png" or "/favicon.ico")
        {
            var icon = ExtractIconPng256();
            if (icon != null)
                e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                    new MemoryStream(icon), 200, "OK", "Content-Type: image/png");
            return;
        }

        if (path == "/index.html" || path == "/")
        {
            byte[] htmlBytes = LoadEmbeddedUiBytes();
            e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                new MemoryStream(htmlBytes),
                200,
                "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-cache");
            return;
        }

        string? rangeHeader = null;
        try
        {
            if (e.Request.Headers.Contains("Range"))
                rangeHeader = e.Request.Headers.GetHeader("Range");
        }
        catch
        {
            // Ignore header lookup issues
        }

        var deferral = e.GetDeferral();
        Task.Run(() =>
        {
            try
            {
                var query = HttpUtility.ParseQueryString(uri.Query);
                string id = query["id"] ?? "";

                if (path == "/preview")
                {
                    ServePreviewFile(id, e, deferral);
                }
                else if (path == "/tex")
                {
                    string entry = query["entry"] ?? "";
                    int maxEdge = int.TryParse(query["max"], out int m) ? m : 480;
                    ServeTexImage(id, entry, maxEdge, e, deferral);
                }
                else if (path == "/video")
                {
                    ServeDirectVideo(id, rangeHeader, e, deferral);
                }
                else if (path == "/pkgvideo")
                {
                    string entry = query["entry"] ?? "";
                    ServePkgEmbeddedVideo(id, entry, rangeHeader, e, deferral);
                }
                else if (path == "/audio")
                {
                    string entry = query["entry"] ?? "";
                    ServeAudio(id, entry, rangeHeader, e, deferral);
                }
                else if (path == "/looseimg")
                {
                    int idx = int.TryParse(query["idx"], out int i) ? i : 0;
                    ServeLooseImage(id, idx, e, deferral);
                }
                else
                {
                    RespondStatus(e, deferral, 404, "Not Found");
                }
            }
            catch
            {
                RespondStatus(e, deferral, 500, "Error");
            }
        });
    }

    private void ServePreviewFile(string id, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        if (!_itemsById.TryGetValue(id, out var item))
        {
            RespondStatus(e, deferral, 404, "Not Found");
            return;
        }

        string? file = item.PreviewPath;
        if ((string.IsNullOrEmpty(file) || !File.Exists(file)) && item.LooseImages.Count > 0)
            file = item.LooseImages[0];

        if (!string.IsNullOrEmpty(file) && File.Exists(file))
        {
            byte[] bytes = File.ReadAllBytes(file);
            string mime = GuessImageMime(file);
            RespondBytes(e, deferral, bytes, mime, "Cache-Control: public, max-age=3600");
            return;
        }

        // If external .pkg/.tex dropped without preview.jpg, render first recommended texture as cover!
        if (!string.IsNullOrEmpty(item.PkgPath) && File.Exists(item.PkgPath))
        {
            var inspected = WallpaperExporter.InspectWallpaper(item);
            var mainTex = inspected.Textures.FirstOrDefault(t => !t.IsVideoTexture);
            if (mainTex != null)
            {
                ServeTexImage(id, mainTex.EntryPath, 420, e, deferral);
                return;
            }
        }

        RespondStatus(e, deferral, 404, "No Preview");
    }

    private void ServeLooseImage(string id, int idx, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        if (!_itemsById.TryGetValue(id, out var item) || idx < 0 || idx >= item.LooseImages.Count)
        {
            RespondStatus(e, deferral, 404, "Not Found");
            return;
        }
        string file = item.LooseImages[idx];
        if (!File.Exists(file))
        {
            RespondStatus(e, deferral, 404, "Not Found");
            return;
        }
        byte[] bytes = File.ReadAllBytes(file);
        RespondBytes(e, deferral, bytes, GuessImageMime(file), "Cache-Control: public, max-age=3600");
    }

    private void ServeTexImage(string id, string entryPath, int maxEdge, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        if (!_itemsById.TryGetValue(id, out var item))
        {
            RespondStatus(e, deferral, 404, "Not Found");
            return;
        }

        string cacheKey = $"{id}|{entryPath}|{maxEdge}";
        if (maxEdge > 0 && maxEdge <= 720 && _thumbCache.TryGet(cacheKey, out var cached))
        {
            RespondBytes(e, deferral, cached.Bytes, cached.Mime, "Cache-Control: public, max-age=3600");
            return;
        }

        byte[] imgBytes = WallpaperExporter.ReadTexturePreviewBytes(item, entryPath, maxEdge, out string mime);
        if (maxEdge > 0 && maxEdge <= 720)
        {
            _thumbCache.Put(cacheKey,(imgBytes,mime));
        }

        RespondBytes(e, deferral, imgBytes, mime, "Cache-Control: public, max-age=3600");
    }

    private void ServeDirectVideo(string id, string? rangeHeader, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        if (!_itemsById.TryGetValue(id, out var item) || string.IsNullOrEmpty(item.VideoPath) || !File.Exists(item.VideoPath))
        {
            RespondStatus(e, deferral, 404, "Not Found");
            return;
        }

        string mime = Path.GetExtension(item.VideoPath).ToLowerInvariant() switch
        {
            ".webm" => "video/webm",
            ".mkv" => "video/x-matroska",
            _ => "video/mp4"
        };

        ServeFileWithRange(item.VideoPath, mime, rangeHeader, e, deferral);
    }

    private void ServePkgEmbeddedVideo(string id, string entryPath, string? rangeHeader, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        if (!_itemsById.TryGetValue(id, out var item))
        {
            RespondStatus(e, deferral, 404, "Not Found");
            return;
        }

        string key = $"vid|{id}|{entryPath}";
        byte[]? data = null;
        lock (_mediaCacheLock)
        {
            if (_cachedEmbeddedMedia.HasValue && _cachedEmbeddedMedia.Value.Key == key)
                data = _cachedEmbeddedMedia.Value.Data;
        }

        if (data == null)
        {
            data = WallpaperExporter.ReadEmbeddedVideoBytes(item, entryPath);
            if (data != null)
            {
                lock (_mediaCacheLock)
                {
                    _cachedEmbeddedMedia = (key, data);
                }
            }
        }

        if (data == null)
        {
            RespondStatus(e, deferral, 404, "No Video");
            return;
        }

        ServeMemoryWithRange(data, "video/mp4", rangeHeader, e, deferral);
    }

    private void ServeAudio(string id, string entryPath, string? rangeHeader, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        if (!_itemsById.TryGetValue(id, out var item))
        {
            RespondStatus(e, deferral, 404, "Not Found");
            return;
        }

        string mime = Path.GetExtension(entryPath).ToLowerInvariant() switch
        {
            ".ogg" => "audio/ogg",
            ".wav" => "audio/wav",
            ".flac" => "audio/flac",
            _ => "audio/mpeg"
        };

        var loose = item.AudioFiles.FirstOrDefault(f => Path.GetFileName(f).Equals(entryPath, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(loose) && File.Exists(loose))
        {
            ServeFileWithRange(loose, mime, rangeHeader, e, deferral);
            return;
        }

        if (string.IsNullOrEmpty(item.PkgPath) || !File.Exists(item.PkgPath))
        {
            RespondStatus(e, deferral, 404, "Not Found");
            return;
        }

        using var fs = new FileStream(item.PkgPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var entries = PkgReader.ReadEntries(fs, out _);
        var target = entries.FirstOrDefault(x => x.FullPath.Equals(entryPath, StringComparison.OrdinalIgnoreCase));
        if (target == null)
        {
            RespondStatus(e, deferral, 404, "Not Found");
            return;
        }

        byte[] bytes = PkgReader.ReadEntryBytes(fs, target);
        ServeMemoryWithRange(bytes, mime, rangeHeader, e, deferral);
    }

    private void ServeFileWithRange(string filePath, string mime, string? rangeHeader, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        var fi = new FileInfo(filePath);
        long total = fi.Length;
        const int maxChunk = 4 * 1024 * 1024; // 4 MB chunks for smooth scrubbing

        if (!string.IsNullOrEmpty(rangeHeader) && TryParseRange(rangeHeader, total, maxChunk, out long start, out long end))
        {
            int len = (int)(end - start + 1);
            byte[] slice = new byte[len];
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                fs.Seek(start, SeekOrigin.Begin);
                int read = 0;
                while (read < len)
                {
                    int n = fs.Read(slice, read, len - read);
                    if (n <= 0) break;
                    read += n;
                }
            }

            string headers = $"Content-Type: {mime}\r\nAccept-Ranges: bytes\r\nContent-Range: bytes {start}-{end}/{total}\r\nContent-Length: {len}\r\nAccess-Control-Allow-Origin: *";
            RespondRaw(e, deferral, slice, 206, "Partial Content", headers);
            return;
        }

        // Non-range request: stream full file directly with 200 OK
        string fullHeaders = $"Content-Type: {mime}\r\nAccept-Ranges: bytes\r\nContent-Length: {total}\r\nAccess-Control-Allow-Origin: *";
        if (IsDisposed) return;
        BeginInvoke(() =>
        {
            try
            {
                var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(stream, 200, "OK", fullHeaders);
            }
            catch
            {
                // Ignore if closed
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    private void ServeMemoryWithRange(byte[] data, string mime, string? rangeHeader, CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        long total = data.Length;
        const int maxChunk = 4 * 1024 * 1024;

        if (!string.IsNullOrEmpty(rangeHeader) && TryParseRange(rangeHeader, total, maxChunk, out long start, out long end))
        {
            int len = (int)(end - start + 1);
            byte[] slice = new byte[len];
            Buffer.BlockCopy(data, (int)start, slice, 0, len);
            string headers = $"Content-Type: {mime}\r\nAccept-Ranges: bytes\r\nContent-Range: bytes {start}-{end}/{total}\r\nContent-Length: {len}\r\nAccess-Control-Allow-Origin: *";
            RespondRaw(e, deferral, slice, 206, "Partial Content", headers);
            return;
        }

        string okHeaders = $"Content-Type: {mime}\r\nAccept-Ranges: bytes\r\nContent-Length: {total}\r\nAccess-Control-Allow-Origin: *";
        RespondRaw(e, deferral, data, 200, "OK", okHeaders);
    }

    private static bool TryParseRange(string rangeHeader, long totalLength, int maxChunk, out long start, out long end)
    {
        start = 0;
        end = totalLength - 1;
        if (!rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return false;
        string spec = rangeHeader[6..].Split(',')[0].Trim();
        int dash = spec.IndexOf('-');
        if (dash < 0) return false;

        string sPart = spec[..dash];
        string ePart = spec[(dash + 1)..];

        if (!long.TryParse(sPart, out start) || start < 0 || start >= totalLength)
            return false;

        if (!string.IsNullOrEmpty(ePart) && long.TryParse(ePart, out long parsedEnd))
            end = Math.Min(parsedEnd, totalLength - 1);
        else
            end = Math.Min(start + maxChunk - 1, totalLength - 1);

        return end >= start;
    }

    private void RespondBytes(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral, byte[] bytes, string mime, string extraHeaders)
    {
        string headers = $"Content-Type: {mime}\r\nContent-Length: {bytes.Length}\r\nAccess-Control-Allow-Origin: *\r\n{extraHeaders}";
        RespondRaw(e, deferral, bytes, 200, "OK", headers);
    }

    private void RespondStatus(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral, int status, string reason)
    {
        RespondRaw(e, deferral, Array.Empty<byte>(), status, reason, "Content-Type: text/plain");
    }

    private void RespondRaw(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral, byte[] bytes, int status, string reason, string headers)
    {
        if (IsDisposed) return;
        BeginInvoke(() =>
        {
            try
            {
                e.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                    new MemoryStream(bytes),
                    status,
                    reason,
                    headers);
            }
            catch
            {
                // Ignore if closed mid-flight
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // Check if Explorer files/folders were dropped via postMessageWithAdditionalObjects
        var droppedPaths = new List<string>();
        if (e.AdditionalObjects != null)
        {
            foreach (var obj in e.AdditionalObjects)
            {
                if (obj is CoreWebView2File file && !string.IsNullOrEmpty(file.Path))
                    droppedPaths.Add(file.Path);
            }
        }

        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
        var root = doc.RootElement;
        string reqId = root.TryGetProperty("reqId", out var rProp) ? rProp.GetString() ?? "" : "";
        string cmd = root.TryGetProperty("cmd", out var cProp) ? cProp.GetString() ?? "" : "";
        JsonElement payload = root.TryGetProperty("payload", out var pProp) ? pProp.Clone() : default;

        try
        {
            object? result = await HandleRpcCommandAsync(cmd, payload, droppedPaths);
            SendRpcReply(reqId, ok: true, result, null);
        }
        catch (Exception ex)
        {
            SendRpcReply(reqId, ok: false, null, ex.Message);
        }
    }

    private async Task<object?> HandleRpcCommandAsync(string cmd, JsonElement payload, List<string> droppedPaths)
    {
        switch (cmd)
        {
            case "uiReady":
            {
                string? signal = Environment.GetEnvironmentVariable("WPNG_START_SIGNAL");
                if (signal != null && OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting(signal,out var evt))
                {
                    using (evt) evt.Set();
                    Environment.SetEnvironmentVariable("WPNG_START_SIGNAL", null);
                }
                return true;
            }
            case "init":
            case "refreshWorkshop":
            {
                return await Task.Run(() =>
                {
                    var extraSteam = GetRegistrySteamPaths(out uint activeUser32);
                    var scan = SteamScanner.ScanFullWorkshopState(extraSteam, _settings.CustomWorkshopDirs, activeUser32);
                    _lastAccounts = scan.Accounts;
                    _lastActiveAccountId32 = scan.ActiveAccountId32;

                    var externalItems = _itemsById.Values.Where(x => x.IsExternalDrop).ToList();
                    _itemsById.Clear();
                    foreach (var ext in externalItems) _itemsById[ext.Id] = ext;
                    foreach (var it in scan.Items) _itemsById[it.Id] = it;

                    var merged = externalItems.Concat(scan.Items).ToList();
                    return new
                    {
                        appVersion = AutoUpdater.CurrentVersionString,
                        settings = _settings,
                        workshopDirs = scan.WorkshopDirs,
                        accounts = scan.Accounts,
                        activeAccountId32 = scan.ActiveAccountId32,
                        items = merged.Select(MapItemDto).ToList()
                    };
                });
            }

            case "inspectWallpaper":
            {
                string id = payload.GetProperty("id").GetString() ?? "";
                if (!_itemsById.TryGetValue(id, out var item))
                    throw new InvalidOperationException("未找到该壁纸条目。");

                return await Task.Run(() => WallpaperExporter.InspectWallpaper(item));
            }

            case "updateSettings":
            {
                if (payload.TryGetProperty("filterMode", out var fm))
                    _settings.FilterMode = fm.GetString() ?? "TopSingleMain";
                if (payload.TryGetProperty("renameToTitle", out var rt))
                    _settings.RenameToTitle = rt.GetBoolean();
                if (payload.TryGetProperty("createSubfolder", out var cs))
                    _settings.CreateSubfolder = cs.GetBoolean();
                if (payload.TryGetProperty("alsoExportAudio", out var aa))
                    _settings.AlsoExportAudio = aa.GetBoolean();
                if (payload.TryGetProperty("exportVideoMp4", out var ev))
                    _settings.ExportVideoMp4 = ev.GetBoolean();
                if (payload.TryGetProperty("outputDirectory", out var od) && !string.IsNullOrWhiteSpace(od.GetString()))
                    _settings.OutputDirectory = od.GetString()!;

                _settings.Save();
                return _settings;
            }

            case "pickOutputFolder":
            {
                using var dlg = new FolderBrowserDialog
                {
                    Description = "选择壁纸高清 PNG 输出目录",
                    UseDescriptionForTitle = true,
                    SelectedPath = Directory.Exists(_settings.OutputDirectory) ? _settings.OutputDirectory : ""
                };
                if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    _settings.OutputDirectory = dlg.SelectedPath;
                    _settings.Save();
                }
                return new { outputDirectory = _settings.OutputDirectory };
            }

            case "addWorkshopFolder":
            {
                using var dlg = new FolderBrowserDialog
                {
                    Description = "选择 Wallpaper Engine 创意工坊目录 (431960) 或任意壁纸目录",
                    UseDescriptionForTitle = true
                };
                if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath))
                    return new { added = false };

                if (!_settings.CustomWorkshopDirs.Contains(dlg.SelectedPath, StringComparer.OrdinalIgnoreCase))
                {
                    _settings.CustomWorkshopDirs.Add(dlg.SelectedPath);
                    _settings.Save();
                }
                return new { added = true, path = dlg.SelectedPath };
            }

            case "importExternalDialog":
            {
                using var dlg = new OpenFileDialog
                {
                    Title = "选择要解包的 .pkg 壁纸包、.tex 贴图或 .mp4 视频文件",
                    Filter = "Wallpaper Engine 资源 (*.pkg;*.tex;*.mp4;*.webm)|*.pkg;*.tex;*.mp4;*.webm|所有文件 (*.*)|*.*",
                    Multiselect = true
                };
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.FileNames.Length == 0)
                    return new { items = Array.Empty<object>() };

                return ImportExternalPaths(dlg.FileNames);
            }

            case "dropFiles":
            {
                if (droppedPaths.Count == 0)
                    return new { items = Array.Empty<object>() };
                return ImportExternalPaths(droppedPaths);
            }

            case "exportWallpapers":
            {
                var ids = payload.GetProperty("ids").EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToList();
                HashSet<string>? explicitTex = null;
                if (payload.TryGetProperty("explicitTextures", out var et) && et.ValueKind == JsonValueKind.Array)
                {
                    explicitTex = et.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToHashSet(StringComparer.OrdinalIgnoreCase);
                }

                HashSet<string>? explicitAud = null;
                if (payload.TryGetProperty("explicitAudios", out var ea) && ea.ValueKind == JsonValueKind.Array)
                {
                    explicitAud = ea.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToHashSet(StringComparer.OrdinalIgnoreCase);
                }

                var opts = _settings.ToExportOptions();
                var results = new List<ExportItemResult>();

                await Task.Run(() =>
                {
                    int current = 0;
                    foreach (var id in ids)
                    {
                        current++;
                        if (!_itemsById.TryGetValue(id, out var item)) continue;

                        SendPushEvent("exportProgress", new
                        {
                            current,
                            total = ids.Count,
                            title = item.Title
                        });

                        var r = WallpaperExporter.ExportWallpaper(
                            item,
                            opts,
                            ids.Count == 1 ? explicitTex : null,
                            ids.Count == 1 ? explicitAud : null);
                        results.Add(r);
                    }
                });

                return new
                {
                    outputDirectory = opts.OutputDirectory,
                    results
                };
            }

            case "saveCapturedFrame":
            {
                string title = payload.GetProperty("title").GetString() ?? "Wallpaper";
                string dataUrl = payload.GetProperty("dataUrl").GetString() ?? "";
                string targetDir = _settings.CreateSubfolder
                    ? Path.Combine(_settings.OutputDirectory, WallpaperExporter.SanitizeFileName(title, "VideoWallpaper"))
                    : _settings.OutputDirectory;

                string savedPath = await Task.Run(() => WallpaperExporter.SaveDataUrlPng(targetDir, title, dataUrl));
                return new { savedPath };
            }

            case "exportVideoOriginal":
            {
                string id = payload.GetProperty("id").GetString() ?? "";
                string? pkgEntry = payload.TryGetProperty("pkgEntry", out var pe) && pe.ValueKind == JsonValueKind.String ? pe.GetString() : null;
                if (!_itemsById.TryGetValue(id, out var item))
                    throw new InvalidOperationException("找不到该壁纸。");

                string savedPath = await Task.Run(() =>
                {
                    Directory.CreateDirectory(_settings.OutputDirectory);
                    string safe = WallpaperExporter.SanitizeFileName(item.Title, item.Id);
                    if (!string.IsNullOrEmpty(pkgEntry))
                    {
                        byte[]? mp4 = WallpaperExporter.ReadEmbeddedVideoBytes(item, pkgEntry);
                        if (mp4 == null) throw new InvalidOperationException("未能提取内置视频流。");
                        string outMp4 = WallpaperExporter.GetUniqueFilePath(_settings.OutputDirectory, safe, ".mp4");
                        File.WriteAllBytes(outMp4, mp4);
                        return outMp4;
                    }

                    if (!string.IsNullOrEmpty(item.VideoPath) && File.Exists(item.VideoPath))
                    {
                        string ext = Path.GetExtension(item.VideoPath);
                        string outVid = WallpaperExporter.GetUniqueFilePath(_settings.OutputDirectory, safe, ext);
                        File.Copy(item.VideoPath, outVid, overwrite: false);
                        return outVid;
                    }

                    throw new InvalidOperationException("该壁纸没有直接可导出的视频文件。");
                });

                return new { savedPath };
            }

            case "copyTexToClipboard":
            {
                string id = payload.GetProperty("id").GetString() ?? "";
                string entry = payload.GetProperty("entry").GetString() ?? "";
                if (!_itemsById.TryGetValue(id, out var item))
                    throw new InvalidOperationException("找不到该壁纸。");

                byte[] pngBytes = await Task.Run(() => WallpaperExporter.ReadTexturePreviewBytes(item, entry, maxEdge: 0, out _));
                using var ms = new MemoryStream(pngBytes);
                using var img = Image.FromStream(ms);
                Clipboard.SetImage(img);
                return new { copied = true };
            }

            case "copyDataUrlToClipboard":
            {
                string dataUrl = payload.GetProperty("dataUrl").GetString() ?? "";
                int comma = dataUrl.IndexOf(',');
                byte[] bytes = Convert.FromBase64String(comma >= 0 ? dataUrl[(comma + 1)..] : dataUrl);
                using var ms = new MemoryStream(bytes);
                using var img = Image.FromStream(ms);
                Clipboard.SetImage(img);
                return new { copied = true };
            }

            case "openFolder":
            {
                string path = payload.TryGetProperty("path", out var p) && !string.IsNullOrWhiteSpace(p.GetString())
                    ? p.GetString()!
                    : _settings.OutputDirectory;
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                return new { opened = true };
            }

            case "revealFile":
            {
                string file = payload.GetProperty("path").GetString() ?? "";
                if (File.Exists(file))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
                }
                else if (Directory.Exists(_settings.OutputDirectory))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_settings.OutputDirectory}\"") { UseShellExecute = true });
                }
                return new { opened = true };
            }

            case "tunnelToolStatus":
                return new { installed = CloudflareTunnelManager.IsBinaryInstalled(),
                    present = File.Exists(CloudflareTunnelManager.GetToolBinaryPath()) };
            case "prepareTunnel":
            {
                if (CloudflareTunnelManager.IsBinaryInstalled()) return true;
                var answer = MessageBox.Show(this,
                    "尚未安装可用的跨网工具 cloudflared。是否从 Cloudflare 官方 GitHub 下载并启用跨网？\n\n" +
                    "工具会保存在本机 WallpaperPNG 的 tools 目录，可在此页面卸载。取消后仍可使用同一 Wi-Fi 或电脑热点。",
                    "下载跨网工具", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) return false;
                await _tunnelManager.InstallAsync((done,total) =>
                    SendPushEvent("tunnelDownloadProgress",new { done,total }));
                return true;
            }
            case "uninstallTunnelTool":
            {
                if (MessageBox.Show(this,
                    "卸载 WallpaperPNG 下载的 cloudflared？\n\n当前跨网连接将断开。壁纸、设置和其他位置的同名工具都会保留。",
                    "卸载跨网工具", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
                await _tunnelManager.UninstallAsync();
                return true;
            }
            case "startMobileServer":
            case "getMobileQr":
            {
                var scope = payload.GetProperty("scope").GetString();
                var selection = payload.GetProperty("selection").EnumerateArray()
                    .Select(v => v.GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var next = BuildMobileSnapshot(scope == "library" ? null : selection);
                if (!_shared.Items.Select(x => x.Id).SequenceEqual(next.Items.Select(x => x.Id)))
                    _mobileServer?.RegenerateToken();
                _shared = next;
                if (_mobileServer == null || !_mobileServer.IsRunning)
                {
                    _mobileServer?.Dispose();
                    _mobileServer = new LanMobileServer(
                        () => _shared,
                        LoadEmbeddedMobileUiBytes,
                        ExtractIconPng256);
                    _mobileServer.Start(19431);
                }

                bool useTunnel = payload.ValueKind == JsonValueKind.Object
                    && payload.TryGetProperty("useTunnel", out var ut) && ut.ValueKind == JsonValueKind.True;
                bool refreshToken = payload.ValueKind == JsonValueKind.Object
                    && payload.TryGetProperty("refreshToken", out var rt) && rt.ValueKind == JsonValueKind.True;

                if (refreshToken)
                {
                    _mobileServer.RegenerateToken();
                }

                var ips = NetworkHelper.GetCandidateLanIps();
                string? reqIp = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("ip", out var ipP)
                    ? ipP.GetString()
                    : null;
                string? openId = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("openId", out var oidP)
                    ? oidP.GetString()
                    : null;

                string chosenIp = !string.IsNullOrWhiteSpace(reqIp) && ips.Any(x => x.Ip == reqIp)
                    ? reqIp!
                    : ips[0].Ip;

                string queryTail = $"k={Uri.EscapeDataString(_mobileServer.AccessToken)}";
                if (!string.IsNullOrWhiteSpace(openId))
                    queryTail += $"&open={Uri.EscapeDataString(openId)}";

                string url;
                if (useTunnel)
                {
                    string publicBase = await _tunnelManager.StartOrGetTunnelAsync(
                        _mobileServer.Port,
                        status => SendPushEvent("tunnelStatus", new { status }));
                    url = $"{publicBase}/?{queryTail}";
                }
                else
                {
                    if (_tunnelManager.IsTunnelActive)
                        _tunnelManager.StopTunnel();
                    url = $"http://{chosenIp}:{_mobileServer.Port}/?{queryTail}";
                }

                string qrDataUrl = NetworkHelper.GenerateQrDataUrl(url);
                return new
                {
                    running = true,
                    tunnelActive = _tunnelManager.IsTunnelActive,
                    port = _mobileServer.Port,
                    ips,
                    selectedIp = chosenIp,
                    url,
                    qrDataUrl
                };
            }

            case "stopMobileServer":
            {
                _tunnelManager.StopTunnel();
                _mobileServer?.Stop();
                return new { running = false };
            }

            case "copyTextToClipboard":
            {
                string text = payload.GetProperty("text").GetString() ?? "";
                if (!string.IsNullOrEmpty(text))
                    Clipboard.SetText(text);
                return new { copied = true };
            }

            case "checkUpdate":
            {
                return await AutoUpdater.CheckForUpdateAsync();
            }

            case "performHotUpdate":
            {
                var release = await AutoUpdater.CheckForUpdateAsync();
                if (!release.HasUpdate || release.DownloadUrl == null || release.AssetSizeBytes <= 0 ||
                    release.DownloadUrl != payload.GetProperty("downloadUrl").GetString() ||
                    release.Digest is not { Length: 71 } || !release.Digest.StartsWith("sha256:"))
                    throw new InvalidOperationException("发布信息变化或缺少 SHA-256，请重新检查或手动下载。");

                string? currentExe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
                    throw new InvalidOperationException("无法定位当前运行的可执行文件路径。");

                string tempNewExe = await AutoUpdater.DownloadUpdateToTempAsync(
                    release.DownloadUrl,
                    release.AssetSizeBytes, release.Digest,
                    currentExe,
                    (done, total) => SendPushEvent("updateDownloadProgress", new { done, total }));

                _tunnelManager.Dispose();
                _mobileServer?.Dispose();
                await AutoUpdater.ApplyHotSwapAndRestart(tempNewExe, currentExe);

                _ = Task.Run(async () =>
                {
                    await Task.Delay(250);
                    BeginInvoke(() => Application.Exit());
                });

                return new { updating = true };
            }

            case "openExternalUrl":
            {
                string url = payload.GetProperty("url").GetString() ?? "";
                if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                    url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                return new { opened = true };
            }

            default:
                throw new NotSupportedException($"未知指令: {cmd}");
        }
    }

    private object ImportExternalPaths(IEnumerable<string> paths)
    {
        var added = new List<object>();
        foreach (var p in paths)
        {
            var item = SteamScanner.CreateFromDroppedPath(p);
            if (item != null)
            {
                _itemsById[item.Id] = item;
                added.Add(MapItemDto(item));
            }
        }
        return new { items = added };
    }

    private static object MapItemDto(WallpaperItem x) => new
    {
        id = x.Id,
        title = x.Title,
        kind = x.Kind.ToString().ToLowerInvariant(),
        typeRaw = x.TypeRaw,
        folderPath = x.FolderPath,
        hasPreview = (!string.IsNullOrEmpty(x.PreviewPath) && File.Exists(x.PreviewPath)) || x.LooseImages.Count > 0 || !string.IsNullOrEmpty(x.PkgPath),
        isAnimatedPreview = x.PreviewPath != null && x.PreviewPath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase),
        hasPkg = !string.IsNullOrEmpty(x.PkgPath),
        hasVideo = !string.IsNullOrEmpty(x.VideoPath),
        looseImageCount = x.LooseImages.Count,
        audioCount = x.AudioFiles.Count,
        totalBytes = x.TotalBytes,
        updatedUnixMs = x.UpdatedUnixMs,
        tags = x.Tags,
        subscribedBy = x.SubscribedByAccountIds,
        isLocalProject = x.IsLocalProject,
        isExternalDrop = x.IsExternalDrop
    };

    private static List<string> GetRegistrySteamPaths(out uint activeUser32)
    {
        activeUser32 = 0;
        var list = new List<string>();
        try
        {
            using var k1 = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (k1?.GetValue("SteamPath") is string p1 && !string.IsNullOrWhiteSpace(p1))
                list.Add(p1.Replace('/', '\\'));

            using var kAct = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
            if (kAct?.GetValue("ActiveUser") is int au && au != 0)
                activeUser32 = unchecked((uint)au);

            using var k2 = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
            if (k2?.GetValue("InstallPath") is string p2 && !string.IsNullOrWhiteSpace(p2))
                list.Add(p2.Replace('/', '\\'));
        }
        catch
        {
            // Ignore registry issues
        }
        return list;
    }

    private void SendRpcReply(string reqId, bool ok, object? data, string? error)
    {
        if (IsDisposed) return;
        string json = JsonSerializer.Serialize(new { reqId, ok, data, error }, JsonOpts);
        BeginInvoke(() =>
        {
            try { _webView.CoreWebView2?.PostWebMessageAsJson(json); } catch { }
        });
    }

    private void SendPushEvent(string eventName, object payload)
    {
        if (IsDisposed) return;
        string json = JsonSerializer.Serialize(new { @event = eventName, payload }, JsonOpts);
        BeginInvoke(() =>
        {
            try { _webView.CoreWebView2?.PostWebMessageAsJson(json); } catch { }
        });
    }

    private MobileGallerySnapshot BuildMobileSnapshot(HashSet<string?>? selected)
    {
        var all = _itemsById.Values
            .Where(x => selected?.Contains(x.Id) ?? !x.IsExternalDrop)
            .OrderByDescending(x => x.IsExternalDrop)
            .ThenByDescending(x => x.UpdatedUnixMs)
            .ToList();

        return new MobileGallerySnapshot
        {
            Accounts = selected == null ? _lastAccounts : new(),
            ActiveAccountId32 = selected == null ? _lastActiveAccountId32 : null,
            Items = all
        };
    }

    private static byte[] LoadEmbeddedMobileUiBytes()
    {
        var asm = Assembly.GetExecutingAssembly();
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("mobile.html", StringComparison.OrdinalIgnoreCase));
        if (resName == null)
            return Encoding.UTF8.GetBytes("<html><body>Mobile UI Resource Missing</body></html>");

        using var s = asm.GetManifestResourceStream(resName)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static byte[]? ExtractIconPng256()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string? icoRes = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase));
            if (icoRes == null) return null;

            using var s = asm.GetManifestResourceStream(icoRes)!;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            byte[] ico = ms.ToArray();
            if (ico.Length < 22) return null;
            int count = BitConverter.ToUInt16(ico, 4);
            int entryPos = 6 + (count - 1) * 16;
            int len = BitConverter.ToInt32(ico, entryPos + 8);
            int off = BitConverter.ToInt32(ico, entryPos + 12);
            if (off > 0 && len > 0 && off + len <= ico.Length)
            {
                byte[] png = new byte[len];
                Buffer.BlockCopy(ico, off, png, 0, len);
                return png;
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    private static byte[] LoadEmbeddedUiBytes()
    {
        var asm = Assembly.GetExecutingAssembly();
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("index.html", StringComparison.OrdinalIgnoreCase));
        if (resName == null)
            return Encoding.UTF8.GetBytes("<html><body>UI Resource Missing</body></html>");

        using var s = asm.GetManifestResourceStream(resName)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static string GuessImageMime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        _ => "image/jpeg"
    };
}

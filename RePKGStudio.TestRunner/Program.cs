using System.Net;
using System.Net.Http.Headers;
using System.Text;
using RePKGStudio.Core;
using SixLabors.ImageSharp;

Console.WriteLine("WallpaperPNG Studio Core & Mobile Server Diagnostic");

if (args.Contains("--offline"))
{
    try { await OfflineChecks.Run(); }
    catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    return;
}

var summary = SteamScanner.ScanFullWorkshopState();
Console.WriteLine($"Scanned {summary.Items.Count} wallpapers across {summary.Accounts.Count} Steam accounts.");

var ips = NetworkHelper.GetCandidateLanIps();
Console.WriteLine($"Candidate LAN IPs: {string.Join(", ", ips.Select(x => x.Label))}");
string qrUrl = NetworkHelper.GenerateQrDataUrl($"http://{ips[0].Ip}:19431/");
if (!qrUrl.StartsWith("data:image/png;base64,")) throw new Exception("QR generation failed");
Console.WriteLine($"QR PNG DataURL generated OK ({qrUrl.Length} chars)");

using var server = new LanMobileServer(
    () => new MobileGallerySnapshot
    {
        Accounts = summary.Accounts,
        ActiveAccountId32 = summary.ActiveAccountId32,
        Items = summary.Items
    },
    () => Encoding.UTF8.GetBytes("<html><body>Mobile PWA</body></html>"));

int port = server.Start(19431);
string token = server.AccessToken;
Console.WriteLine($"LanMobileServer bound to port {port} with 128-bit token ({token.Length} hex chars)");

using var http = new HttpClient();
string baseUrl = $"http://127.0.0.1:{port}";

// 0. Security Test: unauthenticated & wrong-token requests MUST return 403 Forbidden
var unauthResp = await http.GetAsync($"{baseUrl}/api/wallpapers");
if (unauthResp.StatusCode != HttpStatusCode.Forbidden)
    throw new Exception($"Expected 403 without token, got {unauthResp.StatusCode}");
var wrongResp = await http.GetAsync($"{baseUrl}/api/wallpapers?k=0000000000000000");
if (wrongResp.StatusCode != HttpStatusCode.Forbidden)
    throw new Exception($"Expected 403 with wrong token, got {wrongResp.StatusCode}");
Console.WriteLine("Security 403 Forbidden check PASSED for missing & invalid tokens!");

// 1. Test /api/wallpapers with valid token
var wpResp = await http.GetAsync($"{baseUrl}/api/wallpapers?k={token}");
wpResp.EnsureSuccessStatusCode();
string wpJson = await wpResp.Content.ReadAsStringAsync();
Console.WriteLine($"GET /api/wallpapers (authorized) OK ({wpJson.Length / 1024} KB)");

// 2. Test /api/crop (9:19.5 vertical phone crop on first scene wallpaper)
var sceneItem = summary.Items.FirstOrDefault(x => x.Kind == WallpaperKind.Scene && x.PkgPath != null);
if (sceneItem != null)
{
    var ins = WallpaperExporter.InspectWallpaper(sceneItem);
    var topTex = ins.Textures.First();
    string cropUrl = $"{baseUrl}/api/crop?k={token}&id={Uri.EscapeDataString(sceneItem.Id)}&entry={Uri.EscapeDataString(topTex.EntryPath)}&x=0.35&y=0.0&w=0.26&h=1.0&dl=1";
    var cropResp = await http.GetAsync(cropUrl);
    cropResp.EnsureSuccessStatusCode();
    byte[] cropPng = await cropResp.Content.ReadAsByteArrayAsync();
    using var verifyImg = Image.Load(cropPng);
    Console.WriteLine($"GET /api/crop OK on '{sceneItem.Title}' [{topTex.DisplayName}] -> {verifyImg.Width}x{verifyImg.Height} vertical lossless PNG ({cropPng.Length / 1024} KB)");
}

// 3. Test iOS Safari Range: bytes=0-1 probe on first video wallpaper
var vidItem = summary.Items.FirstOrDefault(x => x.VideoPath != null);
if (vidItem != null)
{
    var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/video?k={token}&id={Uri.EscapeDataString(vidItem.Id)}");
    req.Headers.Range = new RangeHeaderValue(0, 1);
    var vidResp = await http.SendAsync(req);
    if (vidResp.StatusCode != HttpStatusCode.PartialContent)
        throw new Exception($"Expected 206 PartialContent, got {vidResp.StatusCode}");
    byte[] twoBytes = await vidResp.Content.ReadAsByteArrayAsync();
    Console.WriteLine($"GET /api/video (iOS Safari Range 0-1 probe) -> HTTP {(int)vidResp.StatusCode} ({twoBytes.Length} bytes, Content-Range: {vidResp.Content.Headers.ContentRange})");
}

server.Stop();

// 4. Test AutoUpdater SemVer & Live GitHub Releases API check
if (!(AutoUpdater.ParseSemVer("v2.1.1") > AutoUpdater.ParseSemVer("2.1.0")))
    throw new Exception("SemVer patch comparison failed");
if (!(AutoUpdater.ParseSemVer("v2.2.0") > AutoUpdater.ParseSemVer("2.1.0")))
    throw new Exception("SemVer minor comparison failed");

try
{
    var simOld = await AutoUpdater.CheckForUpdateAsync("0.9.0");
    Console.WriteLine($"GitHub Live Check (simulated v0.9.0): HasUpdate={simOld.HasUpdate}, Latest={simOld.LatestTag}, Asset={simOld.AssetName} ({simOld.AssetSizeBytes / 1024} KB)");
    var curCheck = await AutoUpdater.CheckForUpdateAsync();
    Console.WriteLine($"GitHub Live Check (current v{curCheck.CurrentVersion}): HasUpdate={curCheck.HasUpdate}, Latest={curCheck.LatestTag}");
}
catch (Exception ex)
{
    Console.WriteLine($"GitHub API check skipped/offline: {ex.Message}");
}

Console.WriteLine("ALL DIAGNOSTICS PASSED!");

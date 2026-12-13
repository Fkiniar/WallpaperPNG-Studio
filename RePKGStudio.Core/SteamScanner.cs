using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RePKGStudio.Core;

public sealed class WorkshopScanSummary
{
    public List<string> WorkshopDirs { get; set; } = new();
    public List<SteamAccountInfo> Accounts { get; set; } = new();
    public string? ActiveAccountId32 { get; set; }
    public List<WallpaperItem> Items { get; set; } = new();
}

public static class SteamScanner
{
    private static readonly string[] VideoExtensions = { ".mp4", ".webm", ".mkv", ".avi", ".mov", ".m4v" };
    private static readonly string[] AudioExtensions = { ".mp3", ".ogg", ".wav", ".flac", ".m4a" };
    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };

    public static HashSet<string> DiscoverSteamRoots(IEnumerable<string>? extraSteamRoots = null)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (extraSteamRoots != null)
        {
            foreach (var r in extraSteamRoots)
            {
                if (!string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
                    roots.Add(Path.GetFullPath(r));
            }
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady || drive.DriveType is DriveType.CDRom or DriveType.Unknown) continue;
                string root = drive.RootDirectory.FullName;
                string[] commonSubPaths =
                {
                    Path.Combine(root, "Program Files (x86)", "Steam"),
                    Path.Combine(root, "Program Files", "Steam"),
                    Path.Combine(root, "Steam"),
                    Path.Combine(root, "SteamLibrary"),
                    Path.Combine(root, "Games", "Steam"),
                    Path.Combine(root, "Games", "SteamLibrary"),
                    Path.Combine(root, "SteamGames")
                };
                foreach (var p in commonSubPaths)
                {
                    if (Directory.Exists(p))
                        roots.Add(Path.GetFullPath(p));
                }
            }
        }
        else
        {
            const string wslSteam = "/mnt/c/Program Files (x86)/Steam";
            if (Directory.Exists(wslSteam))
                roots.Add(wslSteam);
        }

        var allLibraries = new HashSet<string>(roots, StringComparer.OrdinalIgnoreCase);
        foreach (var steamRoot in roots.ToList())
        {
            string vdfPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdfPath)) continue;

            try
            {
                string vdfText = File.ReadAllText(vdfPath);
                foreach (Match m in Regex.Matches(vdfText, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
                {
                    string libPath = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (!OperatingSystem.IsWindows() && libPath.Length >= 3 && libPath[1] == ':')
                    {
                        char driveLetter = char.ToLowerInvariant(libPath[0]);
                        libPath = $"/mnt/{driveLetter}/" + libPath.Substring(3).Replace('\\', '/');
                    }
                    if (Directory.Exists(libPath))
                        allLibraries.Add(Path.GetFullPath(libPath));
                }
            }
            catch
            {
                // Ignore malformed VDF
            }
        }

        return allLibraries;
    }

    public static List<string> DiscoverWorkshopDirectories(IEnumerable<string>? extraSteamRoots = null)
    {
        var libraryRoots = DiscoverSteamRoots(extraSteamRoots);
        var workshopDirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var lib in libraryRoots)
        {
            string w1 = Path.Combine(lib, "steamapps", "workshop", "content", "431960");
            string w2 = Path.Combine(lib, "workshop", "content", "431960");
            string w3 = Path.Combine(lib, "steamapps", "common", "wallpaper_engine", "projects", "myprojects");

            foreach (var w in new[] { w1, w2, w3 })
            {
                if (Directory.Exists(w) && seen.Add(Path.GetFullPath(w)))
                    workshopDirs.Add(Path.GetFullPath(w));
            }
        }

        return workshopDirs;
    }

    public static WorkshopScanSummary ScanFullWorkshopState(
        IEnumerable<string>? extraSteamRoots = null,
        IEnumerable<string>? customDirs = null,
        uint registryActiveUser32 = 0)
    {
        var steamLibraries = DiscoverSteamRoots(extraSteamRoots);
        var accountsById32 = ParseSteamLoginUsers(steamLibraries, registryActiveUser32, out string? activeAccountId32);
        var subscriptionsByWorkshopId = ParseAppWorkshopSubscriptions(steamLibraries);

        var autoDirs = DiscoverWorkshopDirectories(extraSteamRoots);
        var allDirs = autoDirs.Concat(customDirs ?? Array.Empty<string>())
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var items = ScanWorkshopDirectories(allDirs, subscriptionsByWorkshopId);

        // Tally subscribed counts per account and register any unknown account IDs found in ACF
        foreach (var item in items)
        {
            foreach (var accId in item.SubscribedByAccountIds)
            {
                if (!accountsById32.TryGetValue(accId, out var acc))
                {
                    acc = new SteamAccountInfo
                    {
                        AccountId32 = accId,
                        PersonaName = $"Steam用户 ({accId})"
                    };
                    accountsById32[accId] = acc;
                }
                acc.SubscribedCount++;
            }
        }

        // If active account wasn't detected via Registry/AutoLogin, pick most recent account that exists
        if (string.IsNullOrEmpty(activeAccountId32) && accountsById32.Count > 0)
        {
            var best = accountsById32.Values
                .OrderByDescending(a => a.IsActive)
                .ThenByDescending(a => a.Timestamp)
                .ThenByDescending(a => a.SubscribedCount)
                .First();
            best.IsActive = true;
            activeAccountId32 = best.AccountId32;
        }

        var orderedAccounts = accountsById32.Values
            .Where(a => a.SubscribedCount > 0 || a.IsActive)
            .OrderByDescending(a => a.IsActive)
            .ThenByDescending(a => a.Timestamp)
            .ThenByDescending(a => a.SubscribedCount)
            .ToList();

        return new WorkshopScanSummary
        {
            WorkshopDirs = allDirs,
            Accounts = orderedAccounts,
            ActiveAccountId32 = activeAccountId32,
            Items = items
        };
    }

    private static Dictionary<string, SteamAccountInfo> ParseSteamLoginUsers(
        IEnumerable<string> steamRoots,
        uint registryActiveUser32,
        out string? activeAccountId32)
    {
        var map = new Dictionary<string, SteamAccountInfo>(StringComparer.Ordinal);
        string? autoLoginId32 = null;
        string? mostRecentId32 = null;
        long maxTimestamp = -1;
        string? maxTimestampId32 = null;

        foreach (var root in steamRoots)
        {
            string loginVdf = Path.Combine(root, "config", "loginusers.vdf");
            if (!File.Exists(loginVdf)) continue;

            try
            {
                string txt = File.ReadAllText(loginVdf);
                foreach (Match m in Regex.Matches(txt, "\"(7656\\d{13})\"\\s*\\{([^}]*)\\}", RegexOptions.Singleline))
                {
                    string sid64Str = m.Groups[1].Value;
                    string body = m.Groups[2].Value;
                    if (!ulong.TryParse(sid64Str, out ulong sid64)) continue;

                    uint acc32 = (uint)(sid64 & 0xFFFFFFFFUL);
                    string acc32Str = acc32.ToString();

                    string persona = ExtractVdfField(body, "PersonaName")
                        ?? ExtractVdfField(body, "AccountName")
                        ?? acc32Str;
                    string autoLogin = ExtractVdfField(body, "AutoLogin") ?? "0";
                    string mostRecent = ExtractVdfField(body, "MostRecent") ?? "0";
                    long ts = long.TryParse(ExtractVdfField(body, "timestamp"), out long parsedTs) ? parsedTs : 0;

                    map[acc32Str] = new SteamAccountInfo
                    {
                        AccountId32 = acc32Str,
                        SteamId64 = sid64Str,
                        PersonaName = persona,
                        Timestamp = ts
                    };

                    if (mostRecent == "1") mostRecentId32 = acc32Str;
                    if (autoLogin == "1") autoLoginId32 = acc32Str;
                    if (ts > maxTimestamp)
                    {
                        maxTimestamp = ts;
                        maxTimestampId32 = acc32Str;
                    }
                }
            }
            catch
            {
                // Ignore parse error
            }
        }

        if (registryActiveUser32 != 0)
        {
            activeAccountId32 = registryActiveUser32.ToString();
            if (!map.ContainsKey(activeAccountId32))
            {
                map[activeAccountId32] = new SteamAccountInfo
                {
                    AccountId32 = activeAccountId32,
                    PersonaName = $"当前登录账号 ({activeAccountId32})"
                };
            }
        }
        else
        {
            activeAccountId32 = mostRecentId32 ?? autoLoginId32 ?? maxTimestampId32;
        }

        if (!string.IsNullOrEmpty(activeAccountId32) && map.TryGetValue(activeAccountId32, out var activeInfo))
        {
            activeInfo.IsActive = true;
        }

        return map;
    }

    private static Dictionary<string, List<string>> ParseAppWorkshopSubscriptions(IEnumerable<string> steamLibraries)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var lib in steamLibraries)
        {
            string[] candidates =
            {
                Path.Combine(lib, "steamapps", "workshop", "appworkshop_431960.acf"),
                Path.Combine(lib, "workshop", "appworkshop_431960.acf")
            };

            foreach (var acfPath in candidates)
            {
                if (!File.Exists(acfPath)) continue;
                try
                {
                    string txt = File.ReadAllText(acfPath);
                    int detailsIdx = txt.IndexOf("\"WorkshopItemDetails\"", StringComparison.OrdinalIgnoreCase);
                    if (detailsIdx < 0) continue;

                    string detailsSection = txt[detailsIdx..];
                    foreach (Match m in Regex.Matches(detailsSection, "\"(\\d+)\"\\s*\\{([^}]*)\\}", RegexOptions.Singleline))
                    {
                        string wid = m.Groups[1].Value;
                        string body = m.Groups[2].Value;

                        if (!result.TryGetValue(wid, out var list))
                        {
                            list = new List<string>();
                            result[wid] = list;
                        }

                        foreach (Match sm in Regex.Matches(body, "\"subscribedby\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase))
                        {
                            string uid = sm.Groups[1].Value;
                            if (!list.Contains(uid))
                                list.Add(uid);
                        }
                    }
                }
                catch
                {
                    // Ignore malformed ACF
                }
            }
        }

        return result;
    }

    private static string? ExtractVdfField(string body, string key)
    {
        var m = Regex.Match(body, $"\"{Regex.Escape(key)}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static List<WallpaperItem> ScanWorkshopDirectories(
        IEnumerable<string> workshopDirs,
        Dictionary<string, List<string>>? subscriptionsMap = null)
    {
        var subFolders = new List<(string Folder, bool IsMyProjects)>();
        foreach (var dir in workshopDirs)
        {
            if (!Directory.Exists(dir)) continue;
            bool isMyProj = dir.EndsWith("myprojects", StringComparison.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(Path.Combine(dir, "project.json")) || Directory.EnumerateFiles(dir, "*.pkg").Any())
                {
                    subFolders.Add((dir, isMyProj));
                }
                else
                {
                    foreach (var sub in Directory.GetDirectories(dir))
                        subFolders.Add((sub, isMyProj));
                }
            }
            catch
            {
                // Ignore inaccessible dirs
            }
        }

        var bag = new ConcurrentBag<WallpaperItem>();
        Parallel.ForEach(subFolders, entry =>
        {
            var item = ParseWallpaperFolder(entry.Folder, isExternal: false);
            if (item != null)
            {
                item.IsLocalProject = entry.IsMyProjects;
                if (subscriptionsMap != null && subscriptionsMap.TryGetValue(item.Id, out var subs))
                {
                    item.SubscribedByAccountIds = subs.ToList();
                }
                bag.Add(item);
            }
        });

        return bag
            .OrderByDescending(x => x.UpdatedUnixMs)
            .ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static WallpaperItem? CreateFromDroppedPath(string path)
    {
        if (Directory.Exists(path))
        {
            return ParseWallpaperFolder(path, isExternal: true);
        }

        if (!File.Exists(path)) return null;

        string ext = Path.GetExtension(path).ToLowerInvariant();
        var fi = new FileInfo(path);
        string dir = fi.DirectoryName ?? "";

        if (ext == ".pkg")
        {
            if (File.Exists(Path.Combine(dir, "project.json")))
            {
                var parentItem = ParseWallpaperFolder(dir, isExternal: true);
                if (parentItem != null)
                {
                    parentItem.PkgPath = path;
                    return parentItem;
                }
            }

            return new WallpaperItem
            {
                Id = "drop_" + Guid.NewGuid().ToString("N")[..10],
                Title = Path.GetFileNameWithoutExtension(path),
                Kind = WallpaperKind.Scene,
                TypeRaw = "scene",
                FolderPath = dir,
                PkgPath = path,
                TotalBytes = fi.Length,
                UpdatedUnixMs = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                IsExternalDrop = true
            };
        }

        if (ext == ".tex")
        {
            return new WallpaperItem
            {
                Id = "tex_" + Guid.NewGuid().ToString("N")[..10],
                Title = Path.GetFileNameWithoutExtension(path),
                Kind = WallpaperKind.Scene,
                TypeRaw = "tex",
                FolderPath = dir,
                PkgPath = path,
                TotalBytes = fi.Length,
                UpdatedUnixMs = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                IsExternalDrop = true
            };
        }

        if (VideoExtensions.Contains(ext))
        {
            return new WallpaperItem
            {
                Id = "vid_" + Guid.NewGuid().ToString("N")[..10],
                Title = Path.GetFileNameWithoutExtension(path),
                Kind = WallpaperKind.Video,
                TypeRaw = "video",
                FolderPath = dir,
                VideoPath = path,
                TotalBytes = fi.Length,
                UpdatedUnixMs = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                IsExternalDrop = true
            };
        }

        return null;
    }

    public static WallpaperItem? ParseWallpaperFolder(string folderPath, bool isExternal)
    {
        try
        {
            var di = new DirectoryInfo(folderPath);
            if (!di.Exists) return null;

            FileInfo[] files = di.GetFiles("*", SearchOption.TopDirectoryOnly);
            if (files.Length == 0) return null;

            string id = di.Name;
            string title = di.Name;
            string typeRaw = "unknown";
            string? previewRel = null;
            string? mainFileRel = null;
            string contentRating = "Everyone";
            var tags = new List<string>();

            string projectJsonPath = Path.Combine(folderPath, "project.json");
            if (File.Exists(projectJsonPath))
            {
                try
                {
                    byte[] jsonBytes = File.ReadAllBytes(projectJsonPath);
                    using var doc = JsonDocument.Parse(jsonBytes, new JsonDocumentOptions
                    {
                        AllowTrailingCommas = true,
                        CommentHandling = JsonCommentHandling.Skip
                    });
                    var root = doc.RootElement;

                    if (root.TryGetProperty("title", out var tProp) && tProp.ValueKind == JsonValueKind.String)
                    {
                        string? t = tProp.GetString();
                        if (!string.IsNullOrWhiteSpace(t)) title = t.Trim();
                    }

                    if (root.TryGetProperty("type", out var tyProp) && tyProp.ValueKind == JsonValueKind.String)
                        typeRaw = (tyProp.GetString() ?? "unknown").Trim().ToLowerInvariant();

                    if (root.TryGetProperty("preview", out var pProp) && pProp.ValueKind == JsonValueKind.String)
                        previewRel = pProp.GetString();

                    if (root.TryGetProperty("file", out var fProp) && fProp.ValueKind == JsonValueKind.String)
                        mainFileRel = fProp.GetString();

                    if (root.TryGetProperty("contentrating", out var crProp) && crProp.ValueKind == JsonValueKind.String)
                        contentRating = crProp.GetString() ?? "Everyone";

                    if (root.TryGetProperty("tags", out var tagsProp) && tagsProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in tagsProp.EnumerateArray())
                        {
                            if (el.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(el.GetString()))
                                tags.Add(el.GetString()!);
                        }
                    }
                }
                catch
                {
                    // Fallback to file heuristics
                }
            }

            string? pkgPath = files
                .Where(f => f.Extension.Equals(".pkg", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.Name.Equals("scene.pkg", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(f => f.Length)
                .Select(f => f.FullName)
                .FirstOrDefault();

            string? previewPath = null;
            if (!string.IsNullOrWhiteSpace(previewRel))
            {
                string candidate = Path.Combine(folderPath, previewRel.Replace('\\', Path.DirectorySeparatorChar));
                if (File.Exists(candidate)) previewPath = candidate;
            }
            if (previewPath == null)
            {
                previewPath = files
                    .Where(f => f.Name.StartsWith("preview.", StringComparison.OrdinalIgnoreCase))
                    .Select(f => f.FullName)
                    .FirstOrDefault();
            }

            string? videoPath = null;
            if (!string.IsNullOrWhiteSpace(mainFileRel))
            {
                string candidate = Path.Combine(folderPath, mainFileRel.Replace('\\', Path.DirectorySeparatorChar));
                if (File.Exists(candidate) && VideoExtensions.Contains(Path.GetExtension(candidate).ToLowerInvariant()))
                    videoPath = candidate;
            }
            if (videoPath == null)
            {
                videoPath = files
                    .Where(f => VideoExtensions.Contains(f.Extension.ToLowerInvariant()))
                    .OrderByDescending(f => f.Length)
                    .Select(f => f.FullName)
                    .FirstOrDefault();
            }

            var looseImages = files
                .Where(f => ImageExtensions.Contains(f.Extension.ToLowerInvariant())
                    && !f.Name.StartsWith("preview.", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.Length)
                .Select(f => f.FullName)
                .ToList();

            var looseAudios = files
                .Where(f => AudioExtensions.Contains(f.Extension.ToLowerInvariant()))
                .Select(f => f.FullName)
                .ToList();

            WallpaperKind kind = typeRaw switch
            {
                "scene" => WallpaperKind.Scene,
                "video" => WallpaperKind.Video,
                "web" => WallpaperKind.Web,
                _ => pkgPath != null ? WallpaperKind.Scene : (videoPath != null ? WallpaperKind.Video : WallpaperKind.Other)
            };

            if (pkgPath == null && videoPath != null)
                kind = WallpaperKind.Video;

            long totalSize = files.Sum(f => f.Length);
            long updatedMs = new DateTimeOffset(di.LastWriteTimeUtc).ToUnixTimeMilliseconds();

            return new WallpaperItem
            {
                Id = isExternal ? $"ext_{Guid.NewGuid():N}"[..12] : id,
                Title = title,
                Kind = kind,
                TypeRaw = typeRaw,
                FolderPath = folderPath,
                PreviewPath = previewPath,
                PkgPath = pkgPath,
                VideoPath = videoPath,
                LooseImages = looseImages,
                AudioFiles = looseAudios,
                TotalBytes = totalSize,
                UpdatedUnixMs = updatedMs,
                ContentRating = contentRating,
                Tags = tags,
                IsExternalDrop = isExternal
            };
        }
        catch
        {
            return null;
        }
    }
}

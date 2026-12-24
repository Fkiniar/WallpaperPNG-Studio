using SixLabors.ImageSharp.Processing;

namespace RePKGStudio.Core;

public static class WallpaperExporter
{
    private static readonly string[] AudioExts = { ".mp3", ".ogg", ".wav", ".flac", ".m4a" };

    public static WallpaperInspectResult InspectWallpaper(WallpaperItem item, int minLongEdge = 960, int minShortEdge = 500)
    {
        var result = new WallpaperInspectResult
        {
            WallpaperId = item.Id,
            DirectVideoPath = item.VideoPath,
            LooseImages = item.LooseImages.ToList()
        };

        if (!string.IsNullOrEmpty(item.VideoPath) && File.Exists(item.VideoPath))
        {
            result.DirectVideoBytes = new FileInfo(item.VideoPath).Length;
        }

        foreach (var looseAudio in item.AudioFiles)
        {
            if (!File.Exists(looseAudio)) continue;
            var fi = new FileInfo(looseAudio);
            result.Audios.Add(new PkgAudioInfo
            {
                EntryPath = fi.Name,
                FileName = fi.Name,
                SizeBytes = (int)Math.Min(int.MaxValue, fi.Length),
                IsLooseFile = true,
                LooseFullPath = fi.FullName
            });
        }

        if (string.IsNullOrEmpty(item.PkgPath) || !File.Exists(item.PkgPath))
            return result;

        try
        {
            // Standalone .tex file dropped directly
            if (item.PkgPath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
            {
                result.PkgVersion = "DIRECT-TEX";
                using var tfs = new FileStream(item.PkgPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                byte[] hdr = new byte[Math.Min(128, (int)tfs.Length)];
                _ = tfs.Read(hdr, 0, hdr.Length);
                var info = TexDecoder.InspectHeader(hdr, Path.GetFileName(item.PkgPath), (int)tfs.Length, 0);
                if (info != null)
                {
                    info.IsRecommendedMain = true;
                    result.Textures.Add(info);
                }
                return result;
            }

            using var fs = new FileStream(item.PkgPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            List<PkgEntry> entries = PkgReader.ReadEntries(fs, out string pkgVer);
            result.PkgVersion = pkgVer;

            int texIdx = 0;
            foreach (var entry in entries)
            {
                string ext = entry.Extension;
                if (ext == ".tex")
                {
                    byte[] prefix = PkgReader.ReadEntryPrefix(fs, entry, 128);
                    var info = TexDecoder.InspectHeader(prefix, entry.FullPath, entry.Length, texIdx++);
                    if (info != null)
                    {
                        int longE = Math.Max(info.ImageWidth, info.ImageHeight);
                        int shortE = Math.Min(info.ImageWidth, info.ImageHeight);
                        info.IsRecommendedMain = !info.IsMaskOrEffect && !info.IsVideoTexture
                            && longE >= minLongEdge && shortE >= minShortEdge;
                        result.Textures.Add(info);
                    }
                }
                else if (AudioExts.Contains(ext))
                {
                    result.Audios.Add(new PkgAudioInfo
                    {
                        EntryPath = entry.FullPath,
                        FileName = entry.FileName,
                        SizeBytes = entry.Length,
                        IsLooseFile = false
                    });
                }
            }

            // Guarantee at least 1 recommended main texture if the PKG has any valid non-video texture
            // UNLESS the PKG's primary background is an embedded high-res video TEX much larger than static overlays
            var largestVideoTex = result.Textures.Where(t => t.IsVideoTexture).OrderByDescending(t => t.PixelArea).FirstOrDefault();
            var largestMainStatic = result.Textures.Where(t => t.IsRecommendedMain).OrderByDescending(t => t.PixelArea).FirstOrDefault();

            bool videoDominates = largestVideoTex != null && (largestMainStatic == null || largestVideoTex.PixelArea > largestMainStatic.PixelArea * 2);
            if (videoDominates && largestVideoTex != null)
            {
                largestVideoTex.IsRecommendedMain = true;
            }

            // Check if scene.json multi-layer 2D composition is available!
            if (!videoDominates)
            {
                var scenePlan = SceneCompositor.TryInspectScene(fs, entries);
                if (scenePlan != null && scenePlan.DrawableLayerCount >= 2)
                {
                    result.Textures.Add(new TexAssetInfo
                    {
                        Index = -1,
                        EntryPath = SceneCompositor.CompositeEntryKey,
                        DisplayName = "场景完整合成原图 (自动拼合全部图层)",
                        ContainerVersion = "SCENE",
                        TexFormat = 0,
                        FormatLabel = $"完整拼合 · {scenePlan.DrawableLayerCount} 图层",
                        TextureWidth = scenePlan.CanvasWidth,
                        TextureHeight = scenePlan.CanvasHeight,
                        ImageWidth = scenePlan.CanvasWidth,
                        ImageHeight = scenePlan.CanvasHeight,
                        IsComposite = true,
                        IsRecommendedMain = true
                    });
                }
            }

            if (result.Textures.Count > 0 && !result.Textures.Any(t => t.IsRecommendedMain))
            {
                var fallback = result.Textures
                    .OrderBy(t => t.IsMaskOrEffect ? 1 : 0)
                    .ThenBy(t => t.IsForegroundFragment ? 1 : 0)
                    .ThenByDescending(t => t.PixelArea)
                    .FirstOrDefault();
                if (fallback != null)
                    fallback.IsRecommendedMain = true;
            }

            // Sort: Full Scene Composite #1 -> complete base main layers -> foreground cutouts -> smaller color -> masks
            result.Textures = result.Textures
                .OrderByDescending(t => t.IsComposite)
                .ThenByDescending(t => t.IsRecommendedMain)
                .ThenBy(t => t.IsMaskOrEffect ? 1 : 0)
                .ThenBy(t => t.IsForegroundFragment ? 1 : 0)
                .ThenByDescending(t => t.PixelArea)
                .ThenByDescending(t => t.CompressedBytes)
                .ToList();
        }
        catch (Exception ex)
        {
            result.Error = ex.Message;
        }

        return result;
    }

    public static byte[]? ReadEmbeddedVideoBytes(WallpaperItem item, string entryPath)
    {
        if (string.IsNullOrEmpty(item.PkgPath) || !File.Exists(item.PkgPath)) return null;
        if (item.PkgPath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
            return TexDecoder.TryExtractEmbeddedVideo(File.ReadAllBytes(item.PkgPath));

        using var fs = new FileStream(item.PkgPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        var entries = PkgReader.ReadEntries(fs, out _);
        var target = entries.FirstOrDefault(e => e.FullPath.Equals(entryPath, StringComparison.OrdinalIgnoreCase));
        if (target == null) return null;
        return TexDecoder.TryExtractEmbeddedVideo(PkgReader.ReadEntryBytes(fs, target));
    }

    public static byte[] ReadTexturePreviewBytes(WallpaperItem item, string entryPath, int maxEdge, out string mimeType)
    {
        mimeType = "image/png";
        if (string.IsNullOrEmpty(item.PkgPath) || !File.Exists(item.PkgPath))
            throw new FileNotFoundException("找不到壁纸包文件。");

        byte[] texBytes;
        if (item.PkgPath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
        {
            texBytes = File.ReadAllBytes(item.PkgPath);
        }
        else
        {
            using var fs = new FileStream(item.PkgPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
            var entries = PkgReader.ReadEntries(fs, out _);
            if (entryPath.Equals(SceneCompositor.CompositeEntryKey, StringComparison.OrdinalIgnoreCase))
            {
                return SceneCompositor.RenderCompositePng(fs, entries, maxEdge, out mimeType);
            }
            var target = entries.FirstOrDefault(e => e.FullPath.Equals(entryPath, StringComparison.OrdinalIgnoreCase))
                ?? throw new FileNotFoundException($"在 PKG 中未找到贴图: {entryPath}");
            texBytes = PkgReader.ReadEntryBytes(fs, target);
        }

        return maxEdge <= 0
            ? TexDecoder.DecodeToPngBytes(texBytes)
            : TexDecoder.DecodeToThumbnailBytes(texBytes, maxEdge, out mimeType);
    }

    public static ExportItemResult ExportWallpaper(
        WallpaperItem item,
        ExportOptions options,
        HashSet<string>? explicitTexturePaths = null,
        HashSet<string>? explicitAudioPaths = null)
    {
        var res = new ExportItemResult
        {
            WallpaperId = item.Id,
            Title = item.Title
        };

        try
        {
            Directory.CreateDirectory(options.OutputDirectory);
            string safeTitle = SanitizeFileName(item.Title, item.Id);
            string targetDir = options.CreateSubfolderPerWallpaper
                ? Path.Combine(options.OutputDirectory, safeTitle)
                : options.OutputDirectory;
            Directory.CreateDirectory(targetDir);

            // Case 1: PKG or direct .tex scene wallpaper
            if (!string.IsNullOrEmpty(item.PkgPath) && File.Exists(item.PkgPath))
            {
                if (item.PkgPath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] texBytes = File.ReadAllBytes(item.PkgPath);
                    byte[] pngBytes = TexDecoder.DecodeToPngBytes(texBytes);
                    string outPath = GetUniqueFilePath(targetDir, safeTitle, ".png");
                    File.WriteAllBytes(outPath, pngBytes);
                    res.SavedFiles.Add(outPath);
                    res.Success = true;
                    return res;
                }

                var inspected = InspectWallpaper(item, options.MinLongEdge, options.MinShortEdge);
                if (inspected.Error != null)
                    throw new InvalidDataException(inspected.Error);

                List<TexAssetInfo> toExport;
                if (explicitTexturePaths != null)
                {
                    toExport = inspected.Textures
                        .Where(t => explicitTexturePaths.Contains(t.EntryPath))
                        .ToList();
                }
                else
                {
                    toExport = options.FilterMode switch
                    {
                        ExportFilterMode.TopSingleMain => inspected.Textures
                            .Where(t => t.IsRecommendedMain)
                            .OrderByDescending(t => t.IsComposite)
                            .ThenBy(t => t.IsForegroundFragment ? 1 : 0)
                            .ThenByDescending(t => t.PixelArea)
                            .Take(1)
                            .ToList(),
                        ExportFilterMode.AllHighResMain => inspected.Textures
                            .Where(t => t.IsRecommendedMain && !t.IsComposite)
                            .OrderBy(t => t.IsForegroundFragment ? 1 : 0)
                            .ThenByDescending(t => t.PixelArea)
                            .ToList(),
                        _ => inspected.Textures
                            .Where(t => !t.IsVideoTexture && !t.IsComposite)
                            .ToList()
                    };
                }

                using var fs = new FileStream(item.PkgPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
                var entries = PkgReader.ReadEntries(fs, out _);
                var entryMap = entries.ToDictionary(e => e.FullPath, StringComparer.OrdinalIgnoreCase);

                int exportedIndex = 0;
                foreach (var texInfo in toExport)
                {
                    byte[] pngBytes;
                    if (texInfo.IsComposite)
                    {
                        pngBytes = SceneCompositor.RenderCompositePng(fs, entries, maxEdge: 0, out _);
                    }
                    else
                    {
                        if (!entryMap.TryGetValue(texInfo.EntryPath, out var pkgEntry)) continue;
                        byte[] texBytes = PkgReader.ReadEntryBytes(fs, pkgEntry);

                        if (texInfo.IsVideoTexture)
                        {
                            res.NeedsVideoFrameCapture = true;
                            res.PkgVideoEntryForFrameCapture = texInfo.EntryPath;
                            if (options.ExportVideoFileForVideoWallpapers)
                            {
                                byte[]? mp4 = TexDecoder.TryExtractEmbeddedVideo(texBytes);
                                if (mp4 != null)
                                {
                                    string baseName = options.RenameToWallpaperTitle ? safeTitle : SanitizeFileName(texInfo.DisplayName, "video");
                                    string outMp4 = GetUniqueFilePath(targetDir, baseName, ".mp4");
                                    File.WriteAllBytes(outMp4, mp4);
                                    res.SavedFiles.Add(outMp4);
                                }
                            }
                            continue;
                        }

                        pngBytes = TexDecoder.DecodeToPngBytes(texBytes);
                    }
                    string fileBase;
                    if (options.RenameToWallpaperTitle)
                    {
                        fileBase = exportedIndex == 0 && toExport.Count == 1
                            ? safeTitle
                            : (exportedIndex == 0 ? safeTitle : $"{safeTitle}_{exportedIndex + 1}");
                    }
                    else
                    {
                        fileBase = SanitizeFileName(texInfo.DisplayName, $"tex_{exportedIndex + 1}");
                    }

                    string outPng = GetUniqueFilePath(targetDir, fileBase, ".png");
                    File.WriteAllBytes(outPng, pngBytes);
                    res.SavedFiles.Add(outPng);
                    exportedIndex++;
                }

                // Export audios if requested
                List<PkgAudioInfo> audiosToSave = new();
                if (explicitAudioPaths != null && explicitAudioPaths.Count > 0)
                {
                    audiosToSave = inspected.Audios.Where(a => explicitAudioPaths.Contains(a.EntryPath)).ToList();
                }
                else if (options.AlsoExportAudio)
                {
                    audiosToSave = inspected.Audios;
                }

                foreach (var aud in audiosToSave)
                {
                    string ext = Path.GetExtension(aud.FileName);
                    if (string.IsNullOrEmpty(ext)) ext = ".mp3";
                    string audBase = options.RenameToWallpaperTitle
                        ? $"{safeTitle}_{SanitizeFileName(Path.GetFileNameWithoutExtension(aud.FileName), "bgm")}"
                        : SanitizeFileName(Path.GetFileNameWithoutExtension(aud.FileName), "bgm");
                    string outAud = GetUniqueFilePath(targetDir, audBase, ext);

                    if (aud.IsLooseFile && !string.IsNullOrEmpty(aud.LooseFullPath) && File.Exists(aud.LooseFullPath))
                    {
                        File.Copy(aud.LooseFullPath, outAud, overwrite: false);
                        res.SavedFiles.Add(outAud);
                    }
                    else if (entryMap.TryGetValue(aud.EntryPath, out var audEntry))
                    {
                        byte[] audBytes = PkgReader.ReadEntryBytes(fs, audEntry);
                        File.WriteAllBytes(outAud, audBytes);
                        res.SavedFiles.Add(outAud);
                    }
                }
            }

            // Case 2: Video wallpaper (no PKG, or video alongside)
            if (res.SavedFiles.Count == 0 && !string.IsNullOrEmpty(item.VideoPath) && File.Exists(item.VideoPath))
            {
                res.NeedsVideoFrameCapture = true;
                res.VideoPathForFrameCapture = item.VideoPath;

                if (options.ExportVideoFileForVideoWallpapers)
                {
                    string vExt = Path.GetExtension(item.VideoPath);
                    string outVid = GetUniqueFilePath(targetDir, safeTitle, vExt);
                    File.Copy(item.VideoPath, outVid, overwrite: false);
                    res.SavedFiles.Add(outVid);
                }
            }

            // Case 3: Loose images (e.g. Web wallpaper backgrounds)
            if (res.SavedFiles.Count == 0 && !res.NeedsVideoFrameCapture && item.LooseImages.Count > 0)
            {
                var toCopy = options.FilterMode == ExportFilterMode.TopSingleMain
                    ? item.LooseImages.Take(1)
                    : item.LooseImages;

                foreach (var imgPath in toCopy)
                {
                    if (!File.Exists(imgPath)) continue;
                    using var img = SixLabors.ImageSharp.Image.Load(imgPath);
                    string outPng = GetUniqueFilePath(targetDir, safeTitle, ".png");
                    using var outFs = File.Create(outPng);
                    img.Save(outFs, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
                    res.SavedFiles.Add(outPng);
                }
            }

            res.Success = res.SavedFiles.Count > 0 || res.NeedsVideoFrameCapture;
            if (!res.Success)
                res.Error = "未在该壁纸中找到可导出的贴图或媒体文件。";
        }
        catch (Exception ex)
        {
            res.Success = false;
            res.Error = ex.Message;
        }

        return res;
    }

    public static byte[] CropWallpaperToPngBytes(
        WallpaperItem item,
        string? entryPath,
        int looseIdx,
        double normX,
        double normY,
        double normW,
        double normH)
    {
        byte[] fullBytes;
        if (!string.IsNullOrEmpty(entryPath) && !string.IsNullOrEmpty(item.PkgPath) && File.Exists(item.PkgPath))
        {
            fullBytes = ReadTexturePreviewBytes(item, entryPath, maxEdge: 0, out _);
        }
        else if (looseIdx >= 0 && looseIdx < item.LooseImages.Count && File.Exists(item.LooseImages[looseIdx]))
        {
            fullBytes = File.ReadAllBytes(item.LooseImages[looseIdx]);
        }
        else if (!string.IsNullOrEmpty(item.PreviewPath) && File.Exists(item.PreviewPath))
        {
            fullBytes = File.ReadAllBytes(item.PreviewPath);
        }
        else
        {
            throw new FileNotFoundException("找不到可裁切的壁纸图像源。");
        }

        bool isFullImage = normX <= 0.001 && normY <= 0.001 && normW >= 0.998 && normH >= 0.998;
        using var img = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(fullBytes);

        if (!isFullImage)
        {
            double cx = Math.Clamp(normX, 0.0, 0.98);
            double cy = Math.Clamp(normY, 0.0, 0.98);
            double cw = Math.Clamp(normW, 0.02, 1.0 - cx);
            double ch = Math.Clamp(normH, 0.02, 1.0 - cy);

            int px = Math.Clamp((int)Math.Round(cx * img.Width), 0, img.Width - 1);
            int py = Math.Clamp((int)Math.Round(cy * img.Height), 0, img.Height - 1);
            int pw = Math.Clamp((int)Math.Round(cw * img.Width), 1, img.Width - px);
            int ph = Math.Clamp((int)Math.Round(ch * img.Height), 1, img.Height - py);

            img.Mutate(ctx => ctx.Crop(new SixLabors.ImageSharp.Rectangle(px, py, pw, ph)));
        }

        using var outMs = new MemoryStream(Math.Max(65536, fullBytes.Length / 2));
        img.Save(outMs, new SixLabors.ImageSharp.Formats.Png.PngEncoder
        {
            CompressionLevel = SixLabors.ImageSharp.Formats.Png.PngCompressionLevel.Level4
        });
        return outMs.ToArray();
    }

    public static string SaveDataUrlPng(string outputDir, string title, string base64Png)
    {
        Directory.CreateDirectory(outputDir);
        int comma = base64Png.IndexOf(',');
        string rawB64 = comma >= 0 ? base64Png[(comma + 1)..] : base64Png;
        byte[] bytes = Convert.FromBase64String(rawB64);
        string safe = SanitizeFileName(title, "Wallpaper_Frame");
        string outPath = GetUniqueFilePath(outputDir, safe, ".png");
        File.WriteAllBytes(outPath, bytes);
        return outPath;
    }

    public static string SanitizeFileName(string raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        char[] invalid = Path.GetInvalidFileNameChars();
        var chars = raw.Trim().Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        string cleaned = new string(chars).Trim(' ', '.', '_');
        if (cleaned.Length > 90) cleaned = cleaned[..90].Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    public static string GetUniqueFilePath(string dir, string baseName, string extWithDot)
    {
        string candidate = Path.Combine(dir, baseName + extWithDot);
        if (!File.Exists(candidate)) return candidate;

        int i = 2;
        while (true)
        {
            candidate = Path.Combine(dir, $"{baseName}_{i}{extWithDot}");
            if (!File.Exists(candidate)) return candidate;
            i++;
        }
    }
}

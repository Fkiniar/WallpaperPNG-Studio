namespace RePKGStudio.Core;

public enum WallpaperKind
{
    Scene,
    Video,
    Web,
    Other
}

public sealed class WallpaperItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public WallpaperKind Kind { get; set; } = WallpaperKind.Other;
    public string TypeRaw { get; set; } = "unknown";
    public string FolderPath { get; set; } = "";
    public string? PreviewPath { get; set; }
    public string? PkgPath { get; set; }
    public string? VideoPath { get; set; }
    public List<string> LooseImages { get; set; } = new();
    public List<string> AudioFiles { get; set; } = new();
    public long TotalBytes { get; set; }
    public long UpdatedUnixMs { get; set; }
    public string ContentRating { get; set; } = "Everyone";
    public List<string> Tags { get; set; } = new();
    public List<string> SubscribedByAccountIds { get; set; } = new();
    public bool IsLocalProject { get; set; }
    public bool IsExternalDrop { get; set; }
}

public sealed class SteamAccountInfo
{
    public string AccountId32 { get; set; } = "";
    public string SteamId64 { get; set; } = "";
    public string PersonaName { get; set; } = "";
    public bool IsActive { get; set; }
    public long Timestamp { get; set; }
    public int SubscribedCount { get; set; }
}

public sealed class PkgEntry
{
    public string FullPath { get; set; } = "";
    public long AbsoluteOffset { get; set; }
    public int Length { get; set; }
    public string Extension => Path.GetExtension(FullPath).ToLowerInvariant();
    public string FileName => Path.GetFileName(FullPath);
}

public sealed class TexAssetInfo
{
    public int Index { get; set; }
    public string EntryPath { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ContainerVersion { get; set; } = "";
    public int TexFormat { get; set; }
    public string FormatLabel { get; set; } = "";
    public int Flags { get; set; }
    public int TextureWidth { get; set; }
    public int TextureHeight { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public int FreeImageFormat { get; set; } = -1;
    public bool IsVideoTexture { get; set; }
    public bool IsMaskOrEffect { get; set; }
    public bool IsForegroundFragment { get; set; }
    public bool IsComposite { get; set; }
    public bool IsRecommendedMain { get; set; }
    public int CompressedBytes { get; set; }
    public long PixelArea => (long)ImageWidth * ImageHeight;
}

public sealed class PkgAudioInfo
{
    public string EntryPath { get; set; } = "";
    public string FileName { get; set; } = "";
    public int SizeBytes { get; set; }
    public bool IsLooseFile { get; set; }
    public string? LooseFullPath { get; set; }
}

public sealed class WallpaperInspectResult
{
    public string WallpaperId { get; set; } = "";
    public string PkgVersion { get; set; } = "";
    public List<TexAssetInfo> Textures { get; set; } = new();
    public List<PkgAudioInfo> Audios { get; set; } = new();
    public string? DirectVideoPath { get; set; }
    public long DirectVideoBytes { get; set; }
    public List<string> LooseImages { get; set; } = new();
    public string? Error { get; set; }
}

public enum ExportFilterMode
{
    /// <summary>只导出分辨率最高的那 1 张主壁纸 PNG（最干净，适合批量收集壁纸）</summary>
    TopSingleMain,
    /// <summary>导出所有大于阈值的彩色高清大图 PNG（排除遮罩、粒子和小碎片）</summary>
    AllHighResMain,
    /// <summary>导出包内全部贴图（含遮罩、小零件）</summary>
    AllTextures
}

public sealed class ExportOptions
{
    public string OutputDirectory { get; set; } = "";
    public ExportFilterMode FilterMode { get; set; } = ExportFilterMode.TopSingleMain;
    public int MinLongEdge { get; set; } = 960;
    public int MinShortEdge { get; set; } = 500;
    public bool RenameToWallpaperTitle { get; set; } = true;
    public bool CreateSubfolderPerWallpaper { get; set; } = false;
    public bool AlsoExportAudio { get; set; } = false;
    public bool ExportVideoFileForVideoWallpapers { get; set; } = true;
}

public sealed class ExportItemResult
{
    public string WallpaperId { get; set; } = "";
    public string Title { get; set; } = "";
    public bool Success { get; set; }
    public bool NeedsVideoFrameCapture { get; set; }
    public string? VideoPathForFrameCapture { get; set; }
    public string? PkgVideoEntryForFrameCapture { get; set; }
    public List<string> SavedFiles { get; set; } = new();
    public string? Error { get; set; }
}

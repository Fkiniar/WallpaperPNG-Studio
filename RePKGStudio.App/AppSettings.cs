using System.Text.Json;
using RePKGStudio.Core;

namespace RePKGStudio.App;

public sealed class AppSettings
{
    public string OutputDirectory { get; set; } = "";
    public List<string> CustomWorkshopDirs { get; set; } = new();
    public string FilterMode { get; set; } = "TopSingleMain"; // TopSingleMain | AllHighResMain | AllTextures
    public bool RenameToTitle { get; set; } = true;
    public bool CreateSubfolder { get; set; } = false;
    public bool AlsoExportAudio { get; set; } = false;
    public bool ExportVideoMp4 { get; set; } = false;

    private static string SettingsFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WallpaperPNG", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null)
                {
                    loaded.EnsureDefaults();
                    return loaded;
                }
            }
        }
        catch
        {
            // Ignore and use defaults
        }

        var def = new AppSettings();
        def.EnsureDefaults();
        return def;
    }

    public void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsFilePath, json);
        }
        catch
        {
            // Best effort
        }
    }

    public void EnsureDefaults()
    {
        if (string.IsNullOrWhiteSpace(OutputDirectory))
        {
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            string baseDir = !string.IsNullOrWhiteSpace(pictures) && Directory.Exists(pictures)
                ? pictures
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            OutputDirectory = Path.Combine(baseDir, "WallpaperEngine_PNG");
        }
    }

    public ExportOptions ToExportOptions()
    {
        ExportFilterMode mode = FilterMode switch
        {
            "AllHighResMain" => ExportFilterMode.AllHighResMain,
            "AllTextures" => ExportFilterMode.AllTextures,
            _ => ExportFilterMode.TopSingleMain
        };

        return new ExportOptions
        {
            OutputDirectory = OutputDirectory,
            FilterMode = mode,
            RenameToWallpaperTitle = RenameToTitle,
            CreateSubfolderPerWallpaper = CreateSubfolder,
            AlsoExportAudio = AlsoExportAudio,
            ExportVideoFileForVideoWallpapers = ExportVideoMp4
        };
    }
}

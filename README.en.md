[简体中文](README.md) · **English**

<div align="center">

<img src="assets/cover.jpg" width="100%" alt="WallpaperPNG Studio"/>

**Windows x64** · [v2.2.2](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/tag/v2.2.2) · [MIT](LICENSE)

</div>

# WallpaperPNG Studio

Extract images from local Wallpaper Engine projects, capture a video frame, or crop a wallpaper for your lock screen in a mobile browser. The application interface is in Chinese.

## Download

| Windows x64 | Which build to choose |
| --- | --- |
| [Portable](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/download/v2.2.2/WallpaperPNG-Portable-2.2.2-x64.exe) | **Recommended.** Includes .NET 10. Run the downloaded executable directly. |
| [Lite](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/download/v2.2.2/WallpaperPNG-Lite-2.2.2-x64.exe) | Smaller download. Requires the [.NET 10 Desktop Runtime for x64](https://dotnet.microsoft.com/download/dotnet/10.0). |

Both builds require the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). If you use Lite with only .NET 6 installed, download Portable to upgrade. The executables are unsigned.

## Export on Windows

1. Choose a Steam account and search by title, tag or Workshop ID. You can also drag local assets into the app.
2. Preview a wallpaper. For scenes, try the composite image or select individual layers. For videos, scrub the timeline and pause on the frame you want.
3. Choose an output folder and export to PNG. Batch jobs show progress and estimated time remaining. Pause and cancel take effect after the current item. You can retry failed items that produced no files.

| Source | Available actions |
| --- | --- |
| PKG / TEX | Unpack assets, preview textures, export PNGs and composite supported 2D scenes |
| Video | Capture frames at source resolution or save the original video when available |
| Audio | Preview and extract available tracks, including MP3 and OGG |

Scene composites are still images. Effects, scripts and some models may look different from live playback in Wallpaper Engine.

## Send a wallpaper to your phone

Open **手机伴侣** (Mobile Companion). Share the current wallpaper, a selection or your Workshop library. Library sharing excludes externally dropped files by default. Scan the new QR code after changing the selection.

- **Same Wi-Fi or PC hotspot**. Choose the PC’s local address and scan the QR code with your phone. No additional tool is required.
- **Different networks**. Select **跨网** for campus networks or mobile data. If cloudflared is missing, the app asks before downloading it from Cloudflare’s official GitHub releases. Choose **否** (No) to stay on the local network. The same page shows installation status. Confirm **卸载此工具** (Uninstall) to disconnect the tunnel and remove the tool. Wallpapers and settings are retained.

Choose a crop such as 9:19.5, 9:16 or 3:4. Drag and pinch to position the image around the lock screen clock. Video previews show the cover when available until the first frame is ready. To save a still, choose a frame and generate a PNG. Downloading the full MP4 uses additional data.

Keep the PC app running while sharing. The QR code contains an access key. Keep it private and stop the service when finished. Hiding the panel leaves sharing active.

## Updates and development

Click the version number to check for updates. The updater checks the release asset’s SHA-256 digest and attempts to roll back if startup fails. [Changelog in Chinese](CHANGELOG.md)

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows and run these commands from the repository root.

```powershell
dotnet run --project RePKGStudio.TestRunner -- --offline
dotnet publish RePKGStudio.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist/Portable
dotnet publish RePKGStudio.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/Lite
```

---

Independent third-party project, unaffiliated with Wallpaper Engine. The [MIT license](LICENSE) covers the project code. Respect the original creators’ permissions when using exported assets.

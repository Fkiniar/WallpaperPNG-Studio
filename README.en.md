[简体中文](README.md) · **English**

<div align="center">

<img src="assets/icon.png" width="108" alt="WallpaperPNG Studio Logo" />

# WallpaperPNG Studio

**Explore your Wallpaper Engine library · Composite 2D scenes · Capture 4K frames · Crop for mobile**

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20(x64)-0B335B?style=flat-square&logo=windows)](https://github.com/Fkiniar/WallpaperPNG-Studio/releases)
[![Runtime](https://img.shields.io/badge/.NET-10.0%20Desktop%20Runtime-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)
[![License](https://img.shields.io/badge/License-MIT-10B981?style=flat-square)](LICENSE)
[![Release](https://img.shields.io/github/v/release/Fkiniar/WallpaperPNG-Studio?style=flat-square&color=F6B700&label=Release)](https://github.com/Fkiniar/WallpaperPNG-Studio/releases)

<br />

<img src="assets/cover.jpg" width="900" alt="WallpaperPNG Studio Banner" />

<br />

</div>

Extract images from local Wallpaper Engine projects, capture a video frame, or crop a wallpaper for your lock screen in a mobile browser. The application interface is in Chinese.

## Download

| Windows x64 | Which build to choose |
| --- | --- |
| [Portable](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/download/v2.2.2/WallpaperPNG-Portable-2.2.2-x64.exe) | **Recommended.** Includes .NET 10. Run the downloaded executable directly. |
| [Lite](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/download/v2.2.2/WallpaperPNG-Lite-2.2.2-x64.exe) | Smaller download. Requires the [.NET 10 Desktop Runtime for x64](https://dotnet.microsoft.com/download/dotnet/10.0). |

Both builds require the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). If you use Lite with only .NET 6 installed, download Portable to upgrade. The executables are unsigned.

## Why use WallpaperPNG Studio?

| Task | Working directly with local files | In the Studio gallery |
| --- | --- | --- |
| Set up extraction | Keep a separate unpacker and front end configured | The Windows application includes its own reader and decoder |
| Find a download | Browse numeric folders under `431960` | Search titles, animated previews, IDs and tags |
| Separate accounts | Sort through files left by several accounts | Switch between subscriptions and the complete local cache |
| Recover a scene | Assemble dozens of individual textures by hand | Preview the composite and inspect individual layers |
| Identify media | Inspect unfamiliar package entries | Browse textures, embedded video and audio by type |
| Save a video still | Open another player and take a screenshot | Pause at a frame and export at source resolution |

## Feature guide

### 1. Composite layered 2D scenes

An animated portrait may store its background, hair, clothing and facial features in separate textures. If the gallery shows only a small fragment, try the composite preview first.

- **Layout.** The compositor reads canvas dimensions, parent and child relationships, coordinates, scale and rotation from `scene.json`. It uses layer order and blend modes such as Normal, Additive, Screen and Multiply.
- **Puppet models.** For supported `*_puppet.mdl` assets, it reads model and bone data to place parts in a static pose.
- **Overlays.** The compositor tries to filter decorative overlays such as clocks and visualizers. Check individual layers if a detail you need is missing.

### 2. Decode PKG archives and TEX textures

The C# core reads PKGV archive entries and TEX containers, including TEXB0004, without launching an external RePKG executable.

- **Texture data.** The decoder handles formats including RGBA8888, RG88, R8 and DXT1/3/5, plus LZ4-compressed blocks.
- **Embedded files.** A texture may contain PNG, JPEG, GIF or MP4 data. Video entries can be opened in the player.
- **Image quality.** An embedded PNG can be extracted directly when no transformation is required. Compositing and cropping produce a new PNG.

### 3. Choose a frame or keep the video

Preview a standalone MP4 or WebM file, or a supported video embedded in a package. Drag the timeline and pause before capturing the current frame. A 3840 × 2160 source can produce a 3840 × 2160 PNG even when the preview panel is smaller.

For a mixed batch, the app can capture video frames automatically. To keep motion and audio, save the original video as well. For a specific moment, open the video and select the frame manually.

### 4. Browse Steam subscriptions across accounts

Steam can leave files from multiple accounts in `workshop/content/431960`. The scanner checks Steam library locations, Windows account information and subscription records in `appworkshop_431960.acf`.

Use the account selector to switch libraries. If a downloaded wallpaper is missing from the subscription view, check the complete cache. You can also drag in a folder or an individual PKG, TEX or MP4 file.

### 5. Send a wallpaper to your phone

Open **手机伴侣** (Mobile Companion). Share the current wallpaper, a selection or your Workshop library. Library sharing excludes externally dropped files by default. Scan the new QR code after changing the selection.

- **Same Wi-Fi or PC hotspot**. Choose the PC’s local address and scan the QR code with your phone. No additional tool is required.
- **Different networks**. Select **跨网** for campus networks or mobile data. If cloudflared is missing, the app asks before downloading it from Cloudflare’s official GitHub releases. Choose **否** (No) to stay on the local network. The same page shows installation status. Confirm **卸载此工具** (Uninstall) to disconnect the tunnel and remove the tool. Wallpapers and settings are retained.

Choose a crop such as 9:19.5, 9:16 or 3:4. Drag and pinch to position the image around the lock screen clock. Video previews show the cover when available until the first frame is ready. To save a still, choose a frame and generate a PNG. Downloading the full MP4 uses additional data.

Keep the PC app running while sharing. The QR code contains an access key. Keep it private and stop the service when finished. Hiding the panel leaves sharing active.

#### Pairing and playback

- If a campus network isolates devices, connect the phone to the PC’s mobile hotspot and select its local address. When available, `192.168.137.1` is prioritized in the address list.
- The QR code carries a random 128-bit access token. Refresh the code to invalidate the previous link. Stop sharing when you finish.
- Direct video previews skip the extra inspection request. Regular files and uncompressed embedded video support HTTP byte ranges. LZ4-compressed video still requires decompression. Tap to retry a failed preview or return to the gallery to stop loading it.

### 6. Check for updates on GitHub

Click the version number to check for updates. The updater checks the release asset’s SHA-256 digest and attempts to roll back if startup fails. [Changelog in Chinese](CHANGELOG.md)

A background check runs at startup. You can still use local export offline. After a successful update, the updater retains the previous executable as a backup. If the new interface fails to initialize within 90 seconds, the updater attempts to restore the previous version.

### 7. Work with the gallery and batch queue

- **Preview.** Browse animated GIF covers, filter by wallpaper type and open individual textures at full size. Zoom with the wheel or copy an image to the clipboard.
- **Export.** Use a card’s quick action for a single PNG. Select several cards for batch export and choose whether to include audio. Title-based naming helps identify the output files.
- **Review.** The report separates completed, failed and unprocessed wallpapers from the number of files written. A single wallpaper can produce several layers and tracks. Retry items with no output and check partially saved items before exporting again.
- **Caching.** Desktop and mobile texture previews each have a 64 MiB cache. Less recently viewed images are evicted first.

## Quick start on Windows

1. Choose a Steam account and search by title, tag or Workshop ID. You can also drag local assets into the app.
2. Preview a wallpaper. For scenes, try the composite image or select individual layers. For videos, scrub the timeline and pause on the frame you want.
3. Choose an output folder and export to PNG. Batch jobs show progress and estimated time remaining. Pause and cancel take effect after the current item. You can retry failed items that produced no files.

| Source | Available actions |
| --- | --- |
| PKG / TEX | Unpack assets, preview textures, export PNGs and composite supported 2D scenes |
| Video | Capture frames at source resolution or save the original video when available |
| Audio | Preview and extract available tracks, including MP3 and OGG |

Scene composites are still images. Effects, scripts and some models may look different from live playback in Wallpaper Engine.

## Project structure

| Component | Responsibility |
| --- | --- |
| `RePKGStudio.Core/PkgReader.cs` | Read the archive directory and locate entries |
| `TexDecoder.cs` and `SceneCompositor.cs` | Decode textures and assemble 2D scenes |
| `SteamScanner.cs` and `WallpaperExporter.cs` | Discover local content, select assets and write files |
| `LanMobileServer.cs` and `CloudflareTunnelManager.cs` | Serve phone requests and manage optional cross-network access |
| `PreviewCache.cs` and `AutoUpdater.cs` | Limit preview memory and manage application updates |
| `RePKGStudio.App/MainForm.cs` | Host WebView2 and connect Windows services to the interface |
| `UI/index.html` and `UI/mobile.html` | Desktop gallery and mobile crop editor |
| `RePKGStudio.TestRunner` | Diagnostics and offline tests |

## Build and test

The offline checks use synthetic files to test range requests, resuming transfers, invalid offsets and cache eviction. Device playback and cross-network performance require separate testing.

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows and run these commands from the repository root.

```powershell
dotnet run --project RePKGStudio.TestRunner -- --offline
dotnet publish RePKGStudio.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist/Portable
dotnet publish RePKGStudio.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/Lite
```

---

Independent third-party project, unaffiliated with Wallpaper Engine. The [MIT license](LICENSE) covers the project code. Respect the original creators’ permissions when using exported assets.

**简体中文** · [English](README.en.md)

<div align="center">

<img src="assets/cover.jpg" width="100%" alt="WallpaperPNG Studio"/>

**Windows x64** · [v2.2.2](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/tag/v2.2.2) · [MIT](LICENSE)

</div>

# WallpaperPNG Studio

从 Wallpaper Engine 本地壁纸中提取图片、选取视频帧，或在手机浏览器里裁出一张适合锁屏的壁纸。

## 下载

| Windows x64 | 如何选择 |
| --- | --- |
| [Portable](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/download/v2.2.2/WallpaperPNG-Portable-2.2.2-x64.exe) | **推荐**。内含 .NET 10，下载后直接运行 |
| [Lite](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/download/v2.2.2/WallpaperPNG-Lite-2.2.2-x64.exe) | 文件更小，需安装 [.NET 10 桌面运行库 x64](https://dotnet.microsoft.com/download/dotnet/10.0) |

两版都需要 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。旧版 Lite 用户如果只装了 .NET 6，建议直接下载 Portable。程序未签名。

## 从电脑导出壁纸

1. 启动后选择 Steam 账号，按标题、标签或创意工坊 ID 搜索。也可以拖入本地素材。
2. 选择壁纸并预览。场景壁纸可以尝试合成主图或单独选取图层，视频壁纸可以拖动时间轴，暂停后导出当前帧。
3. 选择输出目录并导出 PNG。批量任务会显示进度和预计剩余时间。暂停和取消在当前项结束后生效，结束时可以重试未生成文件的失败项目。

| 素材 | 支持的操作 |
| --- | --- |
| PKG / TEX | 解包、预览贴图、导出 PNG、合成支持的 2D 场景 |
| 视频 | 按原始分辨率截帧，保存可用的原视频 |
| 音频 | 试听和提取可用的 MP3、OGG 等音轨 |

场景合成输出静态图。动态特效、脚本和部分模型可能与 Wallpaper Engine 的实时画面有差异。

## 扫码传到手机

打开「手机伴侣」，选择当前壁纸、已勾选壁纸或创意工坊。工坊范围默认排除外部拖入的文件。更换共享范围后请重新扫码。

- **同一 Wi-Fi 或电脑热点**。选电脑对应的局域网地址，用手机浏览器扫码。局域网模式无需额外下载工具。
- **跨网（校园网或者5G穿透）**。电脑缺少 cloudflared 时会先询问是否从 Cloudflare 官方 GitHub 下载。选择“否”保留局域网连接。同一页面可查看安装状态，点击「卸载此工具」并确认后会断开跨网连接，保留壁纸和设置。

手机端可切换 9:19.5、9:16、3:4 等比例，拖动、双指缩放并预览锁屏时钟。视频先显示可用封面，再切换到首帧。只要静态壁纸时，选帧后生成 PNG 即可。下载完整 MP4 会额外消耗流量。

共享期间请保持电脑端运行。二维码包含访问口令，请勿公开。完成后点击停止服务，隐藏窗口会保留连接。

## 更新与开发

点击版本号检查更新。更新器会核对 GitHub 发布文件的 SHA-256，并在新版启动失败时尝试回滚。[查看更新记录](CHANGELOG.md)

在 Windows 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，然后在仓库根目录执行以下命令。

```powershell
dotnet run --project RePKGStudio.TestRunner -- --offline
dotnet publish RePKGStudio.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist/Portable
dotnet publish RePKGStudio.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/Lite
```

---

本项目是独立的第三方工具，与 Wallpaper Engine 官方无隶属或合作关系。[MIT 许可](LICENSE)适用于项目代码。请尊重壁纸作者的授权范围。

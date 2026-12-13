<p align="center">
  <img src="assets/icon.png" width="96" alt="WallpaperPNG Studio Icon" />
</p>

<h1 align="center">WallpaperPNG Studio</h1>

<p align="center">
  <strong>新一代 Wallpaper Engine 高清壁纸提取与 2D 场景完整合成工具（单文件免配置 · 原生 C#）</strong>
</p>

<p align="center">
  <img src="assets/cover.jpg" width="880" alt="WallpaperPNG Studio Cover" />
</p>

---

> [!IMPORTANT]
> ## ⚠️ 使用前必看：运行环境要求（请务必先安装！）
>
> 本工具发布的 **精简单文件版（约 3.7 MB）** 基于微软 `.NET 6` 构建，首次运行前**必须确保你的 Windows 电脑已安装 `.NET 6.0 桌面运行时`**：
>
> 👉 **官方下载地址**：https://dotnet.microsoft.com/zh-cn/download/dotnet/6.0
>
> **下载哪一个？**
> - 打开上方微软官网后，找到 **「.NET 桌面运行时 6.0.x（.NET Desktop Runtime 6.0.x）」** -> 点击 Windows 栏右侧的 **`x64`** 下载安装即可（安装包约 55 MB，一路下一步，装完直接双击 `WallpaperPNG.exe` 秒开）。
> - 如双击程序时系统弹出 *"To run this application, you must install .NET Desktop Runtime"*，按上述链接安装后即可解决。
> - 界面渲染依赖系统自带的 **Microsoft Edge WebView2 Runtime**（Windows 11 与新版 Windows 10 均已内置；极少数精简版系统可前往 [WebView2 官网](https://developer.microsoft.com/zh-cn/microsoft-edge/webview2/) 安装）。

---

## ✨ 为什么做这个工具？

传统的 `RePKG` + 第三方套壳 GUI 在提取 Wallpaper Engine 壁纸时存在诸多痛点：
- 需要手动配置 `RePKG.exe` 路径，移动文件夹即失效；
- 创意工坊全是纯数字 ID 文件夹，根本不知道哪个对应哪张壁纸；
- 旧版 RePKG 遇到新版 **`TEXB0004`** 贴图或 **内嵌 4K MP4 视频流** 会直接崩溃报错；
- 许多动态壁纸被拆成了几十个独立 `.tex` 零件（背景、身体、头发、前景镂空片、骨骼蒙皮碎片），传统解包只能导出一堆残缺碎图和黑白遮罩。

**WallpaperPNG Studio** 将解包解码引擎、场景合成器与可视化画廊彻底融合成**单一 `.exe` 文件**，开箱即用。

## 🚀 核心功能

- **零配置单文件**：内置纯 C# 高速 `.pkg` / `.tex` 解码内核，无需外部 `RePKG.exe` 或任何配置文件。
- **全格式兼容**：支持 `PKGV0001` ~ `PKGV0024+`、`TEXB0001` ~ `TEXB0004`、`LZ4`、`RGBA8888 / DXT1 / DXT3 / DXT5 / RG88 / R8` 以及内嵌 PNG/JPG/MP4 贴图。
- **精准识别当前 Steam 账号订阅**：自动读取 Steam 注册表与 `appworkshop_431960.acf`，默认只展示你当前登录账号已订阅的壁纸，同时支持一键切换查看本机其它账号或硬盘残留缓存。
- **🌟 2D 场景完整合成渲染器**：解析 `scene.json` 画布、图层坐标/缩放/旋转/混合模式及 `*_puppet.mdl` 的 2D 骨骼蒙皮网格与动画首帧姿态（`MDLV / MDLS / MDLA / MDAT`），把拆分的多图层壁纸自动拼合成一张完整无损 4K PNG（自动过滤第三方音乐挂件黑框与遮罩碎图）。
- **4K 视频壁纸拖动选帧直出 PNG**：支持纯 `.mp4 / .webm` 视频壁纸及 `.pkg` 内嵌 4K 视频流，右侧预览台可直接播放并拖动时间轴截取任意一帧原尺寸无损 PNG，或一键导出原视频。
- **丝滑画廊体验**：
  - 暗黑毛玻璃海报墙，流畅播放创意工坊 `.gif` 动态封面；
  - 悬停一键 **`⚡ 秒导 PNG`**、支持 `Ctrl / Shift` 批量多选导出；
  - 自动按 **`[壁纸标题].png`** 命名，杜绝 `background.png` 重名覆盖；
  - 支持全屏滚轮放大检视、一键复制无损原图到剪贴板、试听并提取壁纸内置 BGM 音频、以及外部 `.pkg / .tex / .mp4` 拖入即解。

---

## 🛠️ 从源码编译

需要安装 [.NET 8 SDK](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0)（支持在 Windows 或 Linux/WSL 下直接交叉编译 `win-x64`）：

```bash
# 1. 编译精简单文件版（约 3.7 MB，需目标机已装 .NET 6 Desktop Runtime）
dotnet publish RePKGStudio.App/RePKGStudio.App.csproj \
  -c Release -r win-x64 --self-contained false \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=none -p:DebugSymbols=false

# 2. 编译零依赖独立单文件版（约 65 MB，内置运行库，发给任何人无需装 .NET 直接运行）
dotnet publish RePKGStudio.App/RePKGStudio.App.csproj \
  -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -p:DebugSymbols=false
```

---

## 📄 开源协议

本项目基于 [MIT License](LICENSE) 开源。

<div align="center">

<img src="assets/icon.png" width="108" alt="WallpaperPNG Studio Logo" />

# WallpaperPNG Studio

**重塑 Wallpaper Engine 壁纸提取体验 · 全能解包、2D 场景完整合成、4K 视频选帧与暗黑画廊工作台**

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20(x64)-0B335B?style=flat-square&logo=windows)](https://github.com/Fkiniar/WallpaperPNG-Studio/releases)
[![Runtime](https://img.shields.io/badge/.NET-6.0%20Desktop%20Runtime-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/zh-cn/download/dotnet/6.0)
[![License](https://img.shields.io/badge/License-MIT-10B981?style=flat-square)](LICENSE)
[![Release](https://img.shields.io/github/v/release/Fkiniar/WallpaperPNG-Studio?style=flat-square&color=F6B700&label=Release)](https://github.com/Fkiniar/WallpaperPNG-Studio/releases)

<br />

<img src="assets/cover.jpg" width="900" alt="WallpaperPNG Studio Banner" />

<br />

*告别黑框命令行、告别第三方套壳配置、告别千张碎图与黑白遮罩 —— 把创意工坊变成你的私人无损 4K 图库*

</div>

---

> [!IMPORTANT]
> ## ⚠️ 使用前必看：运行环境要求（请务必先安装！）
>
> 如果你下载的是 **精简单文件版（`WallpaperPNG-Lite-x64.exe` / `WallpaperPNG.exe`，约 3.7 MB）**，首次运行前**必须确保你的电脑已安装微软 `.NET 6.0 桌面运行时`**：
>
> 🔗 **微软官方直达下载地址**：https://dotnet.microsoft.com/zh-cn/download/dotnet/6.0
>
> - **下载哪一个？** 打开链接后，找到 **「.NET 桌面运行时 6.0.x（.NET Desktop Runtime 6.0.x）」** → 点击 Windows 栏右侧的 **`x64`** 下载安装（约 55 MB，安装后即可秒开所有精简版 `.exe`）。
> - **报错提示？** 若双击时弹出 *"To run this application, you must install .NET Desktop Runtime"*，按上方链接安装一次即可永久解决。
> - **不想装运行库？** 可在 [Releases 页面](https://github.com/Fkiniar/WallpaperPNG-Studio/releases) 直接下载 **`WallpaperPNG-Standalone-x64.exe`（零依赖独立版）**，内置完整运行环境，发给任何人都能开箱即用。
> - **界面组件**：程序使用 Windows 系统内置的 **Microsoft Edge WebView2 Runtime** 渲染画廊界面（Win11 及新版 Win10 已自带；极少数精简系统可从 [WebView2 官网](https://developer.microsoft.com/zh-cn/microsoft-edge/webview2/) 获取）。

---

## 🎯 痛点终结：为什么你需要 WallpaperPNG Studio？

| 对比维度 | 传统 `RePKG` + 第三方 Python GUI | **WallpaperPNG Studio** |
| :--- | :--- | :--- |
| **部署与依赖** | 双程序分离，必须保留 `RePKG.exe` 且路径一动就失效 | **单一 `.exe` 文件**，零外部依赖，双击即用不留垃圾文件 |
| **找壁纸方式** | 面对 `431960` 下几百个纯数字文件夹盲选 `.pkg` | **可视化暗黑海报墙**，自动同步封面、标题、动态 GIF 与标签 |
| **账号订阅隔离** | 硬盘里混着别的账号或早已退订的残留缓存 | **精准读取 Steam 订阅清单**，默认只显示当前账号已订阅壁纸 |
| **多图层拆分场景** | 导出一堆散落的手臂、头发、衣服和上千张黑白遮罩 | **内置 2D 场景合成引擎**，自动按骨骼与坐标拼合完整 4K 原画 |
| **新版格式兼容性** | 遇到 `TEXB0004` 或内嵌 MP4 的包直接报错或导出二维码 | **原生全格式内核**，通吃 `PKGV0001~0024` 与内嵌 4K 视频流 |
| **视频壁纸处理** | 无 `.pkg` 直接报错，无法提取静态壁纸 | **实时播放 + 拖动进度条选帧**，任意一帧直出原尺寸无损 PNG |

---

## ✨ 核心功能全景

### 1. 🌟 首创内置 2D 场景完整合成渲染器（告别“断头断手碎图”）
许多高质量创意工坊壁纸（如 WLOP、英雄联盟、星穹铁道系列）为了做 Live2D 骨骼动画，会将原画拆分成几十个独立 `.tex` 零件（背景、身体、头发、武器、前景镂空层）。
- **智能场景重绘**：直接解析包内 `scene.json` 画布尺寸、图层层级（Parent-Child）、坐标偏移、缩放、旋转与混合模式（Normal / Additive / Screen / Multiply）。
- **2D 骨骼蒙皮还原**：深入解析 `*_puppet.mdl` 二进制模型（`MDLV / MDLS / MDLA / MDAT`），自动还原动画首帧骨骼姿态与挂点位置，把散落的零件严丝合缝拼合回 **100% 完整的 4K 高清壁纸**。
- **自动净化画面**：自动剔除第三方音乐频谱条、时钟插件黑框、开场遮挡幕布以及赞助二维码图层。

### 2. 🧬 全格式原生 C# 解码内核（超越旧版 RePKG）
完全重写底层的 `.pkg` 解包与 `.tex` 解码引擎，无需调用外部 `RePKG.exe`：
- **全面兼容新版本**：原生支持 `PKGV0001` ~ `PKGV0024+` 归档，以及新版 Wallpaper Engine 广泛使用的 **`TEXB0004`** 容器（旧版工具会直接崩溃）。
- **全像素格式硬件级并行解码**：支持 `RGBA8888`、`DXT1`、`DXT3`、`DXT5`、`LZ4` 压缩块、`RG88`、`R8`，以及内嵌 `PNG / JPG / GIF` 与 **内嵌 MP4 视频流贴图**。
- **零重压缩直出**：当贴图内部本身是无损 PNG 时直接零损耗提取，保留原始画质。

### 3. 🎬 4K 视频壁纸拖动选帧 & 原视频提取
面对纯视频壁纸（`.mp4 / .webm`）或 `.pkg` 内嵌 4K 视频流壁纸，再也不会报错无解：
- **精准选帧**：右侧检视台内置高清播放器，支持自由拖动时间轴暂停，找到最心仪的一帧后点击 **`📸 截取当前画面为原尺寸 PNG`**，直接导出 3840×2160 原尺寸无损 PNG。
- **批量自动截帧**：批量导出混合列表中的视频壁纸时，后台自动跳过片头黑屏并抽取高清帧保存为 PNG，也可勾选同时保留原 `.mp4` 文件。

### 4. 👤 Steam 活跃账号精准识别与订阅隔离
同一台电脑登录过多个 Steam 账号时，`workshop\content\431960` 目录会混存所有账号的历史下载与退订残留。
- 启动自动读取 Windows 注册表与 Steam `appworkshop_431960.acf` 中的 `subscribedby` 字段，**默认只载入你当前登录账号真实订阅的壁纸**。
- 顶栏支持一键切换查看本机其它账号或硬盘全部历史缓存，也支持**将任意外部 `.pkg / .tex / .mp4` 或文件夹直接拖入窗口**即时解包。

### 5. 📱 手机无线壁纸工坊 & 校园网/5G 加密穿透（iOS / 安卓免装 App）
无需购买任何云服务器，无需插数据线，也不用装手机客户端：
- **双模式无死角连接**：
  - **📶 同一 Wi-Fi / 电脑热点极速直连**：自动识别真实无线网卡并智能置顶 **Windows 电脑移动热点（`192.168.137.1`）**，在校园网客户端隔离环境下免流量满速秒传；
  - **🌐 校园网 / 5G 跨网加密穿透**：按需调用 Cloudflare 官方 HTTPS 隧道（自动走 TCP/HTTP2 穿透校园网 UDP 封锁），手机直接用自己的 **4G/5G 流量或跨网段校园 Wi-Fi** 扫码即可远程访问，窗口关闭即刻销毁。
- **🔒 128 位一次性动态密钥保护**：每次开启自动生成随机访问口令（支持一键刷新换锁），无口令的外部请求一律 `403` 拦截，杜绝公网扫描泄露隐私。
- **灵动岛 & 锁屏时钟构图模拟器**：手机端内置 **`9:19.5 全面屏 / 9:16 标准 / 3:4 平板`** 竖屏画幅，叠加模拟灵动岛与锁屏大号时间，单指拖动、双指缩放避开时钟遮挡，并从电脑端 4K/6K 原始画质无损裁切直存手机系统相册。

### 6. 🔄 GitHub 全自动一键热更新
- 启动后台静默对比 GitHub Releases 最新版本（断网不影响使用，也可点击左上角版本号手动检查）。
- 发现新版本时顶栏亮起提醒徽章，点击 **`⚡ 一键全自动更新并重启`** 即可在软件内校验下载、自动无感替换运行中的单文件 `.exe` 并重启完成升级。

### 7. 🎨 现代暗黑毛玻璃画廊 & 极速工作流
- **动态封面海报墙**：流畅播放创意工坊 `.gif` 预览图，支持按标题/ID/标签秒搜、按类型筛选、卡片氛围背光。
- **悬停秒导与批量队列**：鼠标悬停任意卡片点击 **`⚡ 秒导 PNG`** 一键出图；按住 `Ctrl` 或 `Shift` 即可多选批量导出，自动按 **`[壁纸标题].png`** 命名，彻底杜绝 `background.png` 重名覆盖。
- **高效看图细节**：支持点击图层原图 **全屏滚轮无极放大**、**一键复制无损原图到系统剪贴板（直接 `Ctrl+V` 贴给好友）**、以及试听/提取壁纸内置的 `.mp3 / .ogg` 背景音乐。

---

## 📖 三步极简上手

1. **打开即看**：双击运行 `WallpaperPNG.exe`，自动载入你当前 Steam 账号的创意工坊壁纸库。
2. **挑图或合图**：
   - 点击任意壁纸，右侧自动置顶显示 **`🌟 场景完整合成原图`**（或可直接拖动视频进度条选帧）；
   - 想要单独某个拆分层或背景音乐，切换到「全部图层」或「音频」标签页即可预览勾选。
3. **一键导出**：点击卡片上的 **`⚡ 秒导 PNG`** 或底栏 **`⚡ 导出高清 PNG`**，自动保存至你的 `图片\WallpaperEngine_PNG` 目录（支持随时更改输出路径并一键定位文件）。

---

## 🏗️ 项目架构与源码编译

```text
RePKG-Studio/
├── RePKGStudio.Core/          # 跨平台核心库（不依赖 WinForms，可独立集成）
│   ├── PkgReader.cs           # PKGV0001~0024 二进制归档流式读取器
│   ├── TexDecoder.cs          # TEXB0001~0004 + LZ4 + DXT1/3/5 并行解码引擎
│   ├── SceneCompositor.cs     # scene.json 2D 多图层合成与 MDLV/MDLA 骨骼蒙皮渲染器
│   ├── SteamScanner.cs        # Steam 多盘符库发现、注册表账号识别与 ACF 订阅解析
│   └── WallpaperExporter.cs   # 智能滤碎图筛选、重命名与批量导出调度器
├── RePKGStudio.App/           # Windows 桌面宿主与 UI
│   ├── MainForm.cs            # WebView2 虚拟域名托管 (app.local)、Range 流媒体与系统交互
│   └── UI/index.html          # 暗黑毛玻璃画廊前端与视频 Canvas 截帧引擎
└── .github/workflows/         # GitHub Actions 自动双版本编译与 Release 发布流水线
```

### 本地编译指南（需要 [.NET 8 SDK](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0)）

```bash
# 1. 编译精简单文件版（约 3.7 MB，需目标电脑已安装 .NET 6 Desktop Runtime）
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

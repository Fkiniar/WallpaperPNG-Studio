**简体中文** · [English](README.en.md)

<div align="center">

<img src="assets/icon.png" width="108" alt="WallpaperPNG Studio Logo" />

# WallpaperPNG Studio

**重塑 Wallpaper Engine 壁纸提取体验 · 全能解包、2D 场景完整合成、4K 视频选帧与暗黑画廊工作台**

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20(x64)-0B335B?style=flat-square&logo=windows)](https://github.com/Fkiniar/WallpaperPNG-Studio/releases)
[![Runtime](https://img.shields.io/badge/.NET-10.0%20Desktop%20Runtime-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)
[![License](https://img.shields.io/badge/License-MIT-10B981?style=flat-square)](LICENSE)
[![Release](https://img.shields.io/github/v/release/Fkiniar/WallpaperPNG-Studio?style=flat-square&color=F6B700&label=Release)](https://github.com/Fkiniar/WallpaperPNG-Studio/releases)

<br />

<img src="assets/cover.jpg" width="900" alt="WallpaperPNG Studio Banner" />

<br />

*告别黑框命令行、告别第三方套壳配置、告别千张碎图与黑白遮罩 —— 把创意工坊变成你的私人无损 4K 图库*

</div>

---

WallpaperPNG Studio 是第三方独立开源工具，与 Wallpaper Engine 官方无隶属或合作关系。

## 📥 v2.2.2 下载与运行环境


| Windows x64 | 如何选择 |
| --- | --- |
| [Portable](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/download/v2.2.2/WallpaperPNG-Portable-2.2.2-x64.exe) | **推荐**。内含 .NET 10，下载后直接运行 |
| [Lite](https://github.com/Fkiniar/WallpaperPNG-Studio/releases/download/v2.2.2/WallpaperPNG-Lite-2.2.2-x64.exe) | 文件更小，需安装 [.NET 10 桌面运行库 x64](https://dotnet.microsoft.com/download/dotnet/10.0) |

两版都需要 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。旧版 Lite 用户如果只装了 .NET 6，建议直接下载 Portable。程序未签名。

[更新内容、测试范围和注意事项](CHANGELOG.md)

## 🎯 痛点终结：为什么你需要 WallpaperPNG Studio？

| 对比维度 | 传统 `RePKG` + 第三方 Python GUI | **WallpaperPNG Studio** |
| :--- | :--- | :--- |
| **部署与依赖** | 双程序分离，必须保留 `RePKG.exe` 且路径一动就失效 | **单一 `.exe` 文件**，Portable 内置 .NET，无需另装 RePKG |
| **找壁纸方式** | 面对 `431960` 下几百个纯数字文件夹盲选 `.pkg` | **可视化暗黑海报墙**，自动同步封面、标题、动态 GIF 与标签 |
| **账号订阅隔离** | 硬盘里混着别的账号或早已退订的残留缓存 | **精准读取 Steam 订阅清单**，默认只显示当前账号已订阅壁纸 |
| **多图层拆分场景** | 导出一堆散落的手臂、头发、衣服和上千张黑白遮罩 | **内置 2D 场景合成引擎**，自动按骨骼与坐标拼合完整 4K 原画 |
| **新版格式兼容性** | 遇到 `TEXB0004` 或内嵌 MP4 的包直接报错或导出二维码 | **原生 C# 解码**，支持常见 `PKGV0001~0024` 与内嵌 4K 视频流 |
| **视频壁纸处理** | 无 `.pkg` 直接报错，无法提取静态壁纸 | **实时播放 + 拖动进度条选帧**，任意一帧直出原尺寸无损 PNG |

---

## ✨ 核心功能全景

### 1. 🌟 内置 2D 场景合成渲染器（告别“断头断手碎图”）
许多高质量创意工坊壁纸（如 WLOP、英雄联盟、星穹铁道系列）为了做 Live2D 骨骼动画，会将原画拆分成几十个独立 `.tex` 零件（背景、身体、头发、武器、前景镂空层）。
- **智能场景重绘**：直接解析包内 `scene.json` 画布尺寸、图层层级（Parent-Child）、坐标偏移、缩放、旋转与混合模式（Normal / Additive / Screen / Multiply）。
- **2D 骨骼蒙皮还原**：深入解析 `*_puppet.mdl` 二进制模型（`MDLV / MDLS / MDLA / MDAT`），自动还原动画首帧骨骼姿态与挂点位置，把散落的零件按画布位置重新组合。合成输出为静态图，脚本、粒子和部分模型可能与实时画面有差异。
- **自动净化画面**：尝试过滤第三方音乐频谱条、时钟插件黑框、开场遮挡幕布以及赞助二维码图层。

### 2. 🧬 原生 C# 解包与贴图解码
完全重写底层的 `.pkg` 解包与 `.tex` 解码引擎，无需调用外部 `RePKG.exe`：
- **全面兼容新版本**：原生支持 `PKGV0001` ~ `PKGV0024+` 归档，以及新版 Wallpaper Engine 广泛使用的 **`TEXB0004`** 容器。
- **像素格式与压缩数据**：支持 `RGBA8888`、`DXT1`、`DXT3`、`DXT5`、`LZ4` 压缩块、`RG88`、`R8`，以及内嵌 `PNG / JPG / GIF` 与 **内嵌 MP4 视频流贴图**。
- **零重压缩直出**：当贴图内部本身是无损 PNG 时直接零损耗提取，保留原始画质。

### 3. 🎬 4K 视频壁纸拖动选帧 & 原视频提取
面对纯视频壁纸（`.mp4 / .webm`）或 `.pkg` 内嵌 4K 视频流壁纸，再也不会报错无解：
- **精准选帧**：右侧检视台内置高清播放器，支持自由拖动时间轴暂停，找到最心仪的一帧后点击 **`📸 截取当前画面为原尺寸 PNG`**，按视频源尺寸保存 PNG。例如 3840×2160 的视频可导出同尺寸画面。
- **批量自动截帧**：批量导出混合列表中的视频壁纸时，后台自动抽取高清帧保存为 PNG，也可勾选同时保留原 `.mp4` 文件。

### 4. 👤 Steam 活跃账号精准识别与订阅隔离
同一台电脑登录过多个 Steam 账号时，`workshop\content\431960` 目录会混存所有账号的历史下载与退订残留。
- 启动自动读取 Windows 注册表与 Steam `appworkshop_431960.acf` 中的 `subscribedby` 字段，**默认只载入你当前登录账号真实订阅的壁纸**。
- 顶栏支持一键切换查看本机其它账号或硬盘全部历史缓存，也支持**将任意外部 `.pkg / .tex / .mp4` 或文件夹直接拖入窗口**即时解包。

### 5. 📱 手机无线壁纸工坊 & 校园网/5G 加密穿透（iOS / 安卓免装 App）
无需购买任何云服务器，无需插数据线，也不用装手机客户端：
- **双模式无死角连接**：
  - **📶 同一 Wi-Fi / 电脑热点极速直连**：自动识别真实无线网卡并智能置顶 **Windows 电脑移动热点（`192.168.137.1`）**，在校园网客户端隔离环境下可尝试让手机直接连接电脑热点；
  - **🌐 跨网（校园网或者5G穿透）**：首次使用需要确认下载 Cloudflare 官方工具 cloudflared。选择“否”可继续使用局域网。手机伴侣页面可查看安装状态并卸载此工具，卸载时跨网连接会断开。
- **🔒 128 位随机访问口令**：每次开启自动生成随机访问口令（支持一键刷新换锁），无口令的外部请求一律 `403` 拦截。二维码包含访问口令，请勿公开。隐藏面板后服务仍在运行，用完请点击停止服务。
- **灵动岛 & 锁屏时钟构图模拟器**：手机端内置 **`9:19.5 全面屏 / 9:16 标准 / 3:4 平板`** 竖屏画幅，叠加模拟灵动岛与锁屏大号时间，单指拖动、双指缩放避开时钟遮挡，并从电脑端 4K/6K 原始画质无损裁切直存手机系统相册。

#### 从电脑到锁屏，怎样少等一会儿？

1. **先选共享范围**。仅分享一张时选「当前壁纸」。想让手机挑选几张时，先在画廊勾选，再选「已勾选的壁纸」。共享整个创意工坊时，默认不包含外部拖入文件。变更范围后请重新扫码。
2. **先看封面，再选帧**。普通视频跳过额外的素材分析，裁切页先显示可用封面，首帧就绪后切换。加载失败可以点击重试，返回图库会停止当前预览。
3. **分清截图和下载**。只想做锁屏，暂停视频选好构图后生成 PNG 即可。「存 MP4」会请求完整视频，下载前会再次确认。普通视频及未压缩的包内视频支持按字节范围读取，LZ4 压缩视频仍需解压。
4. **管理跨网工具**。同页显示 cloudflared 安装状态。选择「卸载此工具」并确认后，会断开跨网连接，切回局域网。只移除本应用管理的组件，保留壁纸和设置。

### 6. 🔄 GitHub 全自动一键热更新
- 启动后台静默对比 GitHub Releases 最新版本（断网不影响使用，也可点击左上角版本号手动检查）。
- 发现新版本时顶栏亮起提醒徽章，点击 **`⚡ 一键全自动更新并重启`** 即可在软件内校验下载、自动无感替换运行中的单文件 `.exe` 并重启完成升级。

- **更新包校验与恢复**：v2.2.2 会检查 GitHub 发布文件的 SHA-256。新版初始化失败或超时会尝试回滚，成功升级后保留上一版备份。若旧版 Lite 只安装了 .NET 6，建议直接下载 Portable。

### 7. 🎨 现代暗黑毛玻璃画廊 & 极速工作流
- **动态封面海报墙**：流畅播放创意工坊 `.gif` 预览图，支持按标题/ID/标签秒搜、按类型筛选、卡片氛围背光。
- **悬停秒导与批量队列**：鼠标悬停任意卡片点击 **`⚡ 秒导 PNG`** 一键出图；按住 `Ctrl` 或 `Shift` 即可多选批量导出，自动按 **`[壁纸标题].png`** 命名，减少 `background.png` 重名覆盖。
- **高效看图细节**：支持点击图层原图 **全屏滚轮无极放大**、**一键复制无损原图到系统剪贴板（直接 `Ctrl+V` 贴给好友）**、以及试听/提取壁纸内置的 `.mp3 / .ogg` 背景音乐。

---

### 批量导出时怎样处理失败项目？

进度窗口显示当前项目、完成比例和预计剩余时间。暂停或取消会等当前项结束再生效。完成后分别统计成功、异常、未处理项和实际写入的文件数。一张壁纸可能生成多张图或附带音轨，因此文件数和壁纸数不一定相同。

如果部分项目未生成文件，可在结果对话框中单独重试。已经输出部分文件的异常项请先检查输出目录，避免重复保存。

## 📖 三步极简上手

1. **打开即看**：双击运行 `WallpaperPNG.exe`，自动载入你当前 Steam 账号的创意工坊壁纸库。
2. **挑图或合图**：
   - 点击任意壁纸，右侧自动置顶显示 **`🌟 场景完整合成原图`**（或可直接拖动视频进度条选帧）；
   - 想要单独某个拆分层或背景音乐，切换到「全部图层」或「音频」标签页即可预览勾选。
3. **一键导出**：点击卡片上的 **`⚡ 秒导 PNG`** 或底栏 **`⚡ 导出高清 PNG`**，自动保存至你的 `图片\WallpaperEngine_PNG` 目录（支持随时更改输出路径并一键定位文件）。

---

## 🏗️ 项目架构与源码编译

```text
WallpaperPNG-Studio/
├── RePKGStudio.Core/          # 跨平台核心库（不依赖 WinForms，可独立集成）
│   ├── PkgReader.cs           # PKGV0001~0024 二进制归档流式读取器
│   ├── TexDecoder.cs          # TEXB0001~0004 + LZ4 + DXT1/3/5 并行解码引擎
│   ├── SceneCompositor.cs     # scene.json 2D 多图层合成与 MDLV/MDLA 骨骼蒙皮渲染器
│   ├── SteamScanner.cs        # Steam 多盘符库发现、注册表账号识别与 ACF 订阅解析
│   ├── LanMobileServer.cs     # 手机共享和视频分段传输
│   ├── CloudflareTunnelManager.cs # 跨网工具安装、连接与卸载
│   ├── PreviewCache.cs        # 按内存上限淘汰最近最少使用的预览
│   ├── AutoUpdater.cs         # 更新校验与回滚
│   └── WallpaperExporter.cs   # 智能滤碎图筛选、重命名与批量导出调度器
├── RePKGStudio.App/           # Windows 桌面宿主与 UI
│   ├── MainForm.cs            # WebView2 虚拟域名托管 (app.local)、Range 流媒体与系统交互
│   ├── UI/index.html          # 暗黑毛玻璃画廊前端与视频 Canvas 截帧引擎
│   └── UI/mobile.html         # 手机图库、锁屏预览、手势裁切及视频选帧
└── RePKGStudio.TestRunner/    # 诊断与离线测试
```

### 本地编译指南（需要 [.NET 10 SDK](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)）

```bash
# 1. 编译精简单文件版（需目标电脑已安装 .NET 10 Desktop Runtime）
dotnet publish RePKGStudio.App/RePKGStudio.App.csproj \
  -c Release -r win-x64 --self-contained false \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=none -p:DebugSymbols=false

# 2. 编译独立单文件版（包含 .NET 运行库）
dotnet publish RePKGStudio.App/RePKGStudio.App.csproj \
  -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -p:DebugSymbols=false
```

---

### 离线测试

在仓库根目录执行 `dotnet run --project RePKGStudio.TestRunner -- --offline`。测试使用合成数据检查视频首段、尾段、续传、越界请求和缓存淘汰。手机解码兼容性和跨网速度需在真实设备上验证。

## 📄 开源协议

本项目基于 [MIT License](LICENSE) 开源。

壁纸、音频和视频的权利归各自权利人所有。请按作者的授权范围使用导出的素材。

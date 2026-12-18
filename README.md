# QuickLook.Plugin.NxCreoViewer

> **一句话介绍**：本插件由 [**QuickLook.Plugin.StepViewer**](https://github.com/Mostafa214/QuickLook.Plugin.StepViewer) 与 [**cadmpeg**](https://github.com/cadmpeg/cadmpeg) 两个项目经 **AI 融合**而成 —— **只接管 StepViewer 能浏览格式之外的、而 cadmpeg 能转换的全部格式**，让 NX/UG、Creo、CATIA、Inventor 等原生 `.prt`/`.asm` 也能按空格直接预览。

给 [QuickLook](https://github.com/QL-Win/QuickLook) 加一个**能真正预览 NX/UG、Creo 原生 `.prt`** 的插件：
两个上游分工很清晰——**cadmpeg 负责把原生 CAD 转成 STEP**，**StepViewer 的前端负责用 OpenCASCADE 把 STEP 画出来**（带测量、剖切、模型树、质量、分析、导出等面板），本项目负责把这两头接起来，并补上格式分派、缓存与转换器更新。

![界面总览](docs/screenshots/界面总览.png)

> 截图为本机（Windows 11 + QuickLook 4.6.0）实拍，原始文件在 `docs/screenshots/`。

## 来源声明 / Attribution & Disclaimer

**请先读这一段再判断这个项目"是谁的作品"。**

本项目是由 **AI 辅助完成的一次"融合"**，不是从零手写的原创 CAD 内核，也不声称对下面这两块内容拥有著作权：

| 组成 | 来自 | 本项目做了什么 |
| --- | --- | --- |
| 3D 显示层（`viewer.html` + js + css + OpenCASCADE 的 wasm） | [**QuickLook.Plugin.StepViewer**](https://github.com/Mostafa214/QuickLook.Plugin.StepViewer)（MIT，作者 Mostafa Azimi / Mostafa214）v3.0.2 的前端资源 | 在其基础上做**中文本地化与少量默认显示调整**（属于 MIT 允许的衍生使用，改动清单见 `THIRD-PARTY-NOTICES.txt` 第 1 节），渲染与解析管线没有重写 |
| 格式转换引擎 `cadmpeg.exe` | 开源项目 [**cadmpeg**](https://github.com/cadmpeg/cadmpeg)（Apache-2.0） | 以子进程方式调用，通过脚本从官方 Release 下载，仓库不存放 |

**两个上游项目的地址：**

| 项目 | 地址 | 许可 |
| --- | --- | --- |
| QuickLook.Plugin.StepViewer（显示层前端资源） | https://github.com/Mostafa214/QuickLook.Plugin.StepViewer | MIT © 2026 Mostafa Azimi（Mostafa214） |
| cadmpeg（格式转换引擎） | https://github.com/cadmpeg/cadmpeg | Apache-2.0 |
| QuickLook（宿主程序，非本项目所有） | https://github.com/QL-Win/QuickLook | GPL-3.0 |

**本项目的定位（也是它唯一的功能边界）：**

- StepViewer 能浏览的格式（`.step .stp .p21 .iges .igs .brep .sldprt .sldasm .stl .3mf .obj .ply .glb .gltf` 等）**一律不碰**，装在一起由 StepViewer 自己接单；
- 本插件只接管 **StepViewer 认不出、但 cadmpeg 能转换**的 31 种原生格式（NX/UG、Creo、CATIA、SolidEdge、Inventor、Fusion、Rhino、Parasolid、ACIS、FreeCAD、USD……），完整后缀清单就在 `src\FormatCatalog.cs` 的 `NativeExtensions` 里；
- 转换完的 STEP 走的是**与 StepViewer 同一套前端显示**：同一套 `Assets\` 结构、同一套面板与抽屉、同一套快捷键和鼠标手势。

**一句话说清和原版的关系：这是 StepViewer 的中文汉化版。**

- 显示层（3D 视口、模型树、测量/剖切/质量/分析/导出六个抽屉）的**功能与渲染逻辑来自 StepViewer v3.0.2**，几何解析、三角化与渲染管线没有重写；
- 它**不是逐字节原样**：包内 `Assets\` 有 22 个文件带中文汉化与少量默认显示调整（如默认关闭地面投影与背景网格、浅色主题白底、移除自动更新入口），另新增 3 个文件（`js/buttonClickHint.js`、`js/hostMessageZh.js`、`plugin-icon.png`）；逐项说明见 `THIRD-PARTY-NOTICES.txt` 第 1 节；
- 汉化与上述改动由本项目完成，同样以 MIT 提供；上游原始部分的著作权归 Mostafa Azimi（Mostafa214），按 MIT 保留署名与许可全文；
- 底部布局也有调整：右下角多了「更新转换器 v0.7.8」入口，快捷键提示条与「?」随之重排，抽屉展开时这一组跟着左移——这几处是宿主运行时注入 CSS/JS 实现的，没有改 `Assets` 的样式表结构。

**本项目自己的产出**只有中间的"胶水层"：QuickLook 插件生命周期与 31 种后缀的分派、WebView2 宿主与页面通信协议、转换调度与两级缓存、转换器在线更新，以及中文本地化改动与底部布局的注入样式/脚本。

因此：

- 上述两块上游内容的著作权归各自作者所有，本项目**不对其主张任何权利**；本仓库**不分发**这两块内容（`.gitignore` 已排除 `Assets\` 与 `tools\`），构建时由使用者从 StepViewer 官方仓库与 cadmpeg 官方 Release 准备。
- 本项目的 MIT 许可**只覆盖** `src\`、`scripts\`、`build.ps1` 与本文档等自有部分，不能理解为对上游资源的授权；StepViewer 的 MIT 许可与作者署名见 `NOTICE.md`。
- 如果上述任一上游作者认为本项目对其作品的使用方式不妥，请在本仓库开 issue 说明，我会**立即移除**相关引用与产物，不做争辩。
- 本项目与 QuickLook、Siemens（NX/UG）、PTC（Creo）、Dassault（CATIA/SolidWorks）、Autodesk（Inventor/Fusion）等公司**均无隶属、赞助或背书关系**；文中出现的产品名仅为说明兼容性。

## 它解决什么问题

QuickLook 本身默认只处理图片、Office、压缩包这类常见文件；`QuickLook.Plugin.StepViewer` 补上了 14 种工程格式——但它读的是 STEP / IGES / BREP / SolidWorks 这类它自己解析得了的容器，NX 与 Creo 的私有二进制不在其中。
设计院、模具厂里最常见的交付物恰恰是 NX 的 `零件.prt`、Creo 的 `asm.asm`——按空格却没反应，只能开 UG/Creo 等十几秒。

本插件的做法是：**只接手 StepViewer 不认识、而 cadmpeg 能解码的原生格式**，在预览前用几百毫秒把它转成 STEP，之后走和 StepViewer 同一套前端显示。
两边扩展名有意做成不重叠，装在一起互不打架：

| 格式 | 归谁 |
| --- | --- |
| `.step .stp .p21 .iges .igs .brep .sldprt .sldasm .stl .obj .ply .glb .gltf .3mf` | 原版 `QuickLook.Plugin.StepViewer`（本插件主动让出，代码里硬排除） |
| `.prt .asm .creo .pvz .easm .eprt .catpart .par .psm .ics .3dm .sat .sab .smt .smb .x_b .x_t .ipt .iam .f3d .f3z .fcstd .sc .solidcraft .ad_prt .ad_asm .usd .usda .usdc .usdz .cadir` | 本插件（31 种，全部由 cadmpeg 转换） |

`.prt` 两家都用：Siemens NX 与 PTC Creo 都喊 `.prt`，本插件按文件头判断家族，并支持 Creo 的版本号写法（`part.prt.1`…`part.prt.9`、`asm.asm.12`）。

## 支持的格式（31 种后缀）

| 家族 | 后缀 |
| --- | --- |
| Siemens NX / PTC Creo | `.prt .asm .creo` |
| PTC Creo View 视图包 | `.pvz` |
| SolidWorks eDrawings 包 | `.easm .eprt` |
| CATIA | `.catpart` |
| SolidEdge | `.par .psm` |
| IronCAD | `.ics` |
| Rhino | `.3dm` |
| ACIS | `.sat .sab .smt .smb` |
| Parasolid | `.x_b .x_t` |
| Inventor | `.ipt .iam` |
| Fusion 360 | `.f3d .f3z` |
| FreeCAD | `.fcstd` |
| Solidcraft | `.sc .solidcraft` |
| Alibre Design | `.ad_prt .ad_asm` |
| USD / USDZ | `.usd .usda .usdc .usdz` |
| cadmpeg CADIR | `.cadir` |

## 功能

预览窗口里除了旋转/平移/缩放，还有：等轴/顶/前/右视图与视角立方体、线框/带边着色/真实渲染、爆炸、包围盒、单位切换、量测（距离/角度/半径）、剖切（沿 X/Y/Z 或任意面，可封盖）、模型树、质量与物理属性估算、干涉分析、导出（截图、多角度截图包、四视图图纸、STL/OBJ/GLB）、深浅主题。界面全中文。

![剖切抽屉](docs/screenshots/剖切抽屉.png)

右下角还有一个「更新转换器 vX.Y.Z」文字按钮：点它去 cadmpeg 的 Release 查最新版，有新版就下载（4 段并行 + 断点续传）、按官方 `.sha256` 校验、自检 `--version` 后替换 `tools\cadmpeg.exe`，全程不打断预览。

## 安装

### 方式 A：直接下成品包（最省事）

到 [**Releases**](https://github.com/tandiguo/QuickLook.Plugin.NxCreoViewer/releases/latest) 下载最新一版的 `QuickLook.Plugin.NxCreoViewer_v*.qlplugin`（约 101 MB，单文件，不用合并），放到资源管理器里按空格 → 点「安装」→ 重启 QuickLook。

（QuickLook 4.x 的内置安装器会读包里的 `QuickLook.Plugin.Metadata.config`：`/Metadata/Namespace` 必须以 `QuickLook.Plugin.` 开头、`/Metadata/Version` 必须有值，否则会报 `Invalid plugin, Version not defined`。）

成品包里已经带了 `THIRD-PARTY-NOTICES.txt`、`tools\cadmpeg-LICENSE.txt`、`tools\LGPL-2.1.txt` 三份许可文件，转发给别人时别只挑 `.dll` 发。

### 方式 B：自己构建（想改源码时用）

需要：Windows 10/11、.NET Framework 4.x（Win10 自带 `csc.exe`）、已安装 QuickLook、已安装 `QuickLook.Plugin.StepViewer` 3.x（提供前端资源）。

```powershell
git clone https://github.com/tandiguo/QuickLook.Plugin.NxCreoViewer.git
cd QuickLook.Plugin.NxCreoViewer

pwsh -File .\scripts\prepare-lib.ps1        # 取 WebView2 SDK + System.* 依赖到 lib\（12 个 DLL）
pwsh -File .\scripts\prepare-assets.ps1     # 从本机已装的 StepViewer 复制 Assets（约 9.5 MB）
pwsh -File .\scripts\fetch-cadmpeg.ps1      # 从 cadmpeg 官方 Release 下载引擎并校验 sha256
pwsh -File .\build.ps1                      # 编译 QuickLook.Plugin.NxCreoViewer.dll（87 KB）
pwsh -File .\scripts\package.ps1            # 产出 dist\QuickLook.Plugin.NxCreoViewer_v<版本号>.qlplugin
```

> 仓库里**不带任何二进制**（`lib\`、`Assets\`、`tools\` 都在 `.gitignore` 里），全部由上面三个脚本按需准备；`prepare-lib.ps1` 会从你本机已装的 StepViewer 或 NuGet 缓存里取 DLL，取齐 12 个后 `build.ps1` 即可编译通过。

然后按空格安装 `dist\*.qlplugin`，或直接把工程目录整体复制到
`%APPDATA%\pooi.moe\QuickLook\QuickLook.Plugin\QuickLook.Plugin.NxCreoViewer\` 后重启 QuickLook。

## 目录结构

```
src\                         C# 源码（9 个文件）
  Plugin.cs                  插件入口：实现 IPlugin，接管上面的后缀
  ViewerControl.cs           WebView2 宿主 + 与页面通信 + 界面注入脚本
  ConversionService.cs       转换流水线：缓存键 → 复用 → cadmpeg 解码 → STEP 落盘
  CadmpegUpdater.cs          转换器在线更新（查版本 / 下载 / 校验 / 替换）
  CadDialect.cs              按文件头判断 NX / Creo 等家族
  FormatCatalog.cs           接管哪些后缀、排除哪些
  CacheDb.cs                 缓存索引（SQLite）
  AppPaths.cs                独立的数据目录约定（缓存/日志/WebView2 配置）
  Log.cs                     运行日志
lib\                         WebView2 SDK 与 System.* 依赖（由 prepare-lib.ps1 取，不进 git）
scripts\                     prepare-lib / prepare-assets / fetch-cadmpeg / package
docs\                        截图与说明
build.ps1                    用 csc 编译
QuickLook.Plugin.Metadata.config  QuickLook 插件元数据
Assets\  tools\  runtimes\  lib\   构建时准备，不进 git
```

## 实现要点

- **第三方前端只做汉化这一层改动**：显示层基于 StepViewer v3.0.2 的 `Assets`（43 个文件，其中 22 个带中文汉化与少量默认显示调整、3 个为新增文件，逐项见 `THIRD-PARTY-NOTICES.txt`），渲染与解析管线没有重写；界面上的底部布局调整走宿主注入 CSS/JS，不改 `Assets` 的样式表结构。上游升级界面时重新 `prepare-assets` 后，汉化改动需要按清单重新套一遍。
- **两级缓存**：`缓存键 = 路径 + 大小 + 修改时间 + cadmpeg 版本`，命中直接复用 STEP；换个路径的同一份文件再走一次「头尾部分哈希」（SHA-1，只读首尾各若干 KB），避免对大文件做全量哈希。
- **负结果也缓存**：解不出实体（比如只有面/空装配）的文件会落一个标记，下次直接给同样结论，不再白跑一遍 300 MB 的引擎。
- **完全独立**：数据目录是 `%LOCALAPPDATA%\QuickLook.Plugin.NxCreoViewer\`（缓存、日志、`cache.db`、WebView2 profile 全在这里），与 StepViewer 的缓存/数据库互不可见，删目录即卸载干净。
- **启动不拖慢宿主**：插件 `Init` 只做后缀登记；WebView2Loader 预加载、页面主资源读进内存、cadmpeg 版本探测都放在后台线程（实测 41–66 ms，常驻约 9 MB）。

## 性能（本机实测，i5 级桌面 CPU / NVMe）

| 场景 | 耗时 |
| --- | --- |
| cadmpeg 转换 126 KB 实体件 | 27–41 ms |
| cadmpeg 转换 99.8 MB 真实工作件 | 1.5 s |
| 点开文件 → 模型交给页面（缓存命中） | 11–13 ms |
| 冷启动点开文件 → 渲染完成（含 WebView2 建窗 + OCCT 初始化） | 682–701 ms |
| 转换器在线更新（96 MB 安装包） | 约 290 s（4 段续传；单连接约 1157 s） |

## 已知限制

- 转换依赖 cadmpeg 的解码能力：某些格式（如 `.pvz`、`.easm`）只有网格/视图级别的数据，出来的是外壳而不是 B-rep，测量与剖切会受限。
- 装配体按 cadmpeg 解出的层级显示，暂不支持按装配体做「只显示某几个零件」的批量切换。
- 图纸导出采用第一角投影。
- 只支持 Windows（依赖 WebView2 与 QuickLook 4.x）。

## 许可与第三方资源

自有代码 MIT，见 `LICENSE`。上游依赖各自适用自己的许可，完整清单与许可全文见 `NOTICE.md` 与包内 `THIRD-PARTY-NOTICES.txt`：

- **cadmpeg**（Apache-2.0）：转换引擎，脚本现下现用，`cadmpeg.exe` 不进仓库；随包分发时带 `tools\cadmpeg-LICENSE.txt`。
- **QuickLook.Plugin.StepViewer 的 Assets**（MIT，© 2026 Mostafa Azimi / Mostafa214，基线 v3.0.2）：MIT 允许修改与再分发，但须保留版权声明与许可全文。本仓库出于体积与版本跟随的考虑不含 `Assets\`，构建时用 `prepare-assets.ps1` 从你本机已装的 StepViewer 复制；本仓库发布的成品包内已附声明，并如实写明其中含本项目的本地化改动。
- **OpenCASCADE / occt-import-js**（LGPL-2.1）：`Assets\occt-import-js.wasm/.js`，未修改、以独立文件加载，可直接用自编译版本替换；随包分发时带 `tools\LGPL-2.1.txt`。
- **three.js / three-mesh-bvh**（MIT）：`Assets\three.min.js`、`Assets\js\vendor\*`，文件头保留原始版权声明。
- **QuickLook**（GPL-3.0）：宿主程序，插件以独立程序集加载、走公开插件接口；若连同 QuickLook 整体再分发，按 GPL-3.0 处理（本项目 MIT 与其兼容）。

## 变更记录

见 [CHANGELOG.md](CHANGELOG.md)。

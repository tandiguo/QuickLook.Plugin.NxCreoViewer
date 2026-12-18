# 变更记录

版本号的规则很简单：`v1.x` 是"照着 StepViewer 3.02 一点一点复刻"的阶段，`v2.x` 是"直接复用原版前端、只做宿主与提速"的阶段。

## v2.7.5 — 许可与声明修订（合规复查）

- 复查上游许可后修正了此前两处**不准确**的表述：包内 `Assets` 并非逐字节原样，而是基于 StepViewer v3.0.2 的衍生物——43 个文件里 22 个带中文本地化与默认显示调整、3 个为本项目新增（`js/buttonClickHint.js`、`js/hostMessageZh.js`、`plugin-icon.png`），几何解析与渲染管线未重写。README、NOTICE.md、THIRD-PARTY-NOTICES.txt 全部改成这一口径。
- `THIRD-PARTY-NOTICES.txt` 重写：StepViewer 的 MIT 版权行按上游原文更正为 `Copyright (c) 2026 Mostafa Azimi (Mostafa214)`；新增 three.js / three-mesh-bvh 的 MIT 署名；QuickLook（GPL-3.0）的关系描述改成"独立程序集 + 公开插件接口"，并说明与 GPL-3.0 整体分发时的处理方式。
- 补齐 LGPL 合规：包内新增 `tools\LGPL-2.1.txt`（LGPL-2.1 全文），并写明 `occt-import-js.wasm/.js` 未修改、以独立文件加载、可直接用自编译版本替换、附源码地址。
- 版本号升到 2.7.5，重新打包并对公开发布包替换成这一版。

## v2.7.4 — 首发公开包：包内补第三方许可声明

- 新增 `THIRD-PARTY-NOTICES.txt` 并打进 `.qlplugin`：逐项写明 StepViewer 前端资源（MIT，附许可全文）、cadmpeg（Apache-2.0）、occt-import-js（LGPL-2.1）、three.js 生态（MIT）、QuickLook（GPL-3.0）与微软运行时组件，便于对外公开发布。
- `scripts\package.ps1` 打包时自动带上该声明，收尾提示由"不要公开分发"改为"公开分发须带上声明与 cadmpeg 许可"。
- 元数据 `Description` 补一句"包内附第三方许可声明"。

## v2.7.3 — 补两个上游项目地址 + 重写项目介绍

- 确认并写入两个上游项目地址：显示层 [Mostafa214/QuickLook.Plugin.StepViewer](https://github.com/Mostafa214/QuickLook.Plugin.StepViewer)（**MIT**，© Mostafa214）、转换引擎 [cadmpeg/cadmpeg](https://github.com/cadmpeg/cadmpeg)（Apache-2.0）。
- README 首屏改为"两个项目 AI 融合"的说法，并把功能边界写成一句话：**只接管 StepViewer 能浏览格式之外的、cadmpeg 能转换的全部格式**（31 种）；StepViewer 支持的 14 种后缀主动让出、代码里硬排除。
- `NOTICE.md` 第 2 节随之修正：上游是 MIT，允许再分发但要保留版权声明；仓库不含 `Assets\` 是出于轻量考虑，不是许可禁止。
- `LICENSE` 的第三方排除清单补上 StepViewer 的 MIT 署名与地址。
- 元数据 `Description` 换成同一口径（版本 2.7.3）。

## v2.7.2 — 补"来源与性质声明"

- README 顶部新增「来源声明 / Attribution & Disclaimer」：明确本项目是**AI 辅助把两个既有项目融合起来**的结果 —— 显示层原样复用 `QuickLook.Plugin.StepViewer` 3.x 的前端资源（不修改字节、仓库不分发），格式转换调用开源 `cadmpeg`（Apache-2.0），自有部分只有宿主桥接、转换调度、缓存与界面注入。
- `NOTICE.md` 增补第 0 节，写清三块内容的来源边界、MIT 许可的覆盖范围（不延伸到上游资源）、以及"上游作者如有异议立即移除"的处理方式。
- 插件元数据 `Description` 也把这段声明写进去，装好后在 QuickLook 的插件列表里直接可见。
- 新增非官方声明：与 QuickLook、Siemens、PTC、Dassault、Autodesk 均无隶属或背书关系。

## v2.7.1 — 修 `Invalid plugin, Version not defined`

- 元数据从自造的 `<PluginMetadata>/<Title>` 结构改成 QuickLook 4.x 安装器认的 `<Metadata>` 结构：`/Metadata/Namespace`（必须以 `QuickLook.Plugin.` 开头，且与 DLL 同名）、`/Metadata/Version`、`/Metadata/Description`。
- 之前 `.qlplugin` 按空格会显示「Invalid plugin. Version not defined」，安装按钮点不了；原因是安装器按 `/Metadata/Version` 取版本，旧结构里根本没有这个节点。运行时只扫目录加载 DLL，不看元数据，所以这个坑一直没暴露。
- 原来那份把全部更新说明塞进 `<Description>` 的 72 KB 元数据不再使用，历史内容留在 README。

## v2.7.0 — 底部一整行重排

- 顺序固定为：右端「更新转换器 vX.Y.Z」→ 左 8 px 的「?」快捷键按钮 → 再往左 12 px 的快捷键提示条，三者竖向中心同一行。
- 提示条不再缩窄（会裁掉尾部「?: 快捷键」），改为整体平移让位，位移量按「?」左缘解析计算并夹在屏幕内。
- 抽屉展开时三者一起左移，更新按钮停在抽屉左边缘外 16 px；更新过程中的长文案（「下载中 42%…」）会即时重排，间隙始终 8 / 12 px。
- 实测：关闭态三者中心 y 全为 718（差 0 px）；抽屉态按钮右缘距抽屉 16 px。

## v2.6.0 — 更新按钮跟随抽屉

- 抽屉展开时按钮随抽屉左移 380 px（0.25 s 缓动），收起后自动回位；不再压在抽屉上。
- 左移后仍保持可点击（z-index 最高、`elementFromPoint` 命中）。

## v2.5.0 — 更新按钮改文案、去外框

- 文案 `更新转换器 v0.7.8`；去掉胶囊底色/边框/阴影，只留文字。
- 字号字重与底部信息条一致（11 px / 400），常态 `#334155`，悬停与更新中只变字色 `#1477c8`。

## v2.4.0 — 「?」贴底

- 快捷键按钮 `bottom:2px; right:8px`，与快捷键提示条同一行、中心对齐（实测差 0 px）。

## v2.3.0 — 转换器在线更新

- 右下角显示 `cadmpeg vX.Y.Z`，点击查 `github.com/cadmpeg/cadmpeg` 的 Release，下载 Windows 包（96.4 MB）、按官方 `.sha256` 校验、解压、`--version` 自检后替换 `tools\cadmpeg.exe`。
- 下载改成 **4 段并行 + 断点续传 + 进度只增不减**：同一 96 MB 包从 1157 s（单连接）降到 290 s。
- 踩过的坑：`/releases/latest` 返回的不一定是最新 tag（返回 v0.7.5、实际 v0.7.8），改为取 `releases?per_page=10` 按 tag 块判断；曾把 aarch64 资产的 digest 当成 Windows 包的，导致"安装包校验失败"。

## v2.2.0 — 提速

- 转换路径：`--limits desktop` 常规档 + 失败才升 `--limits service --full-decode`；进程优先级提到 High。
- 启动路径：WebView2Loader 预加载、页面主资源预读进内存、后台线程预热，插件 `Init` 只做后缀登记。
- 打开路径：两级缓存（路径键 + 头尾部分哈希），负结果也缓存。
- 实测：插件启动预热 41–66 ms；打开缓存命中的模型 682–701 ms（含 WebView2 建窗与 OCCT 初始化）。

## v2.1.0 — 格式范围拉通

- cadmpeg 能读的原生 CAD 全部接过来（31 个后缀），只让开原版 StepViewer 自己就能看的格式（`.step/.stp/.iges/.brep/.stl/.obj/.ply/.glb/.gltf/.3mf/.sldprt/.sldasm` 等）。
- 新增 Creo 版本号写法识别（`part.prt.1`…`asm.asm.12`）。

## v2.0.0 — 不再逐项复刻，直接复用原版前端

- 显示层整套换成 StepViewer 3.0.2 的 `Assets`（43 个文件），本项目的界面调整全部改为宿主注入 CSS/JS。（原文此处写作"逐字节一致、不改任何字节"，与事实不符，已在 v2.7.5 更正为"衍生物 + 22 个文件带汉化与默认显示改动"。）
- 宿主按原版协议驱动页面：`VIEWPORT_READY` → `LOAD_MODEL/LOAD_URL` → 页面 OCCT/wasm 出图 → `LOADED`。
- 数据目录完全独立（`%LOCALAPPDATA%\QuickLook.Plugin.NxCreoViewer\`），与原版缓存/数据库/WebView2 profile 互不可见，可与原版共存。

## v1.x — 界面 1:1 复刻阶段（摘要）

从 v1.14 到 v1.69，按 StepViewer 3.02 中文版逐块对齐：顶栏工具条、右侧浮条、右侧抽屉六个页面（模型树 / 测量 / 剖切 / 质量 / 分析 / 导出）、底部信息条与快捷键提示条、右下「?」开关、左下坐标轴、3D 视角立方体、隔离横幅与吐司、2D 蓝图工作室、外观材料弹层、量测悬停提示、深浅主题与窄窗口断点。

其中几个有代表性的节点：

- v1.33.0 — 按 3.02 中文版 1:1 重做外壳与操作方式。
- v1.40.0–v1.54.0 — 六个抽屉页面逐项对齐（含抽屉宽度 380 px、字体栈纠偏等系统性偏差）。
- v1.57.0 — 底部信息条 1:1（文件名 | 分隔线 | 尺寸 | 状态 + 加载进度条）。
- v1.66.0 — 启动提速。
- v1.67.0 — STEP 三角化搬进 Web Worker。
- v1.68.0 — 测量 1:1 收口，补「不能测量」兜底。
- v1.69.0 — 分析页 1:1 收口（拔模颜色一定变、预览/导出四键可用、热图不再互踢）。

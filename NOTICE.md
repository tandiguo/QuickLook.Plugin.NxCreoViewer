# 第三方组件与资源说明

本项目的**自有代码**（`src\`、`scripts\`、`build.ps1`、文档）以 MIT 许可发布，见 `LICENSE`。
下面这些东西不是本项目所有，仓库里不放，构建/运行时另行准备，各有各的许可。

## 0. 来源与性质声明（AI 辅助融合）

本项目由一个 AI 编程助手在用户驱动下完成，性质是**把两个既有项目"接起来"**，不是自研 CAD 内核：

- **显示层**（3D 视口、测量/剖切/质量/分析/导出界面、OpenCASCADE 的 WebAssembly 解析器）来自 [QuickLook.Plugin.StepViewer](https://github.com/Mostafa214/QuickLook.Plugin.StepViewer)（MIT，© Mostafa Azimi / Mostafa214）**v3.0.2 的前端资源**。本项目在它基础上做了**中文本地化与少量默认显示调整**，属于 MIT 允许的衍生使用，不是逐字节原样：包内 `Assets` 43 个文件里，22 个带汉化/默认显示改动，3 个为本项目新增，几何解析、三角化与渲染管线没有重写。逐项清单见 `THIRD-PARTY-NOTICES.txt` 第 1 节。
  - 上游地址与署名：https://github.com/Mostafa214/QuickLook.Plugin.StepViewer ，MIT License，作者 Mostafa Azimi（Mostafa214）。
  - 汉化与上述改动部分由本项目完成，同样以 MIT 提供；上游原始部分的权利归上游作者。
- **格式转换**来自开源项目 [cadmpeg](https://github.com/cadmpeg/cadmpeg)（Apache-2.0），以独立进程调用，不做反编译、不做代码抽取。
- **宿主程序**为 [QuickLook](https://github.com/QL-Win/QuickLook)（GPL-3.0），本项目只是它的一个插件，不复制其代码。
- **功能边界**：StepViewer 自己能浏览的 14 种后缀（`.step .stp .p21 .iges .igs .brep .sldprt .sldasm .stl .obj .ply .glb .gltf .3mf`）本插件**主动让出**，代码里硬排除；本插件只接管"StepViewer 不认识、cadmpeg 能转换"的 31 种原生格式。
- **本项目的原创部分**仅限中间那层胶水：QuickLook 插件生命周期与 31 种后缀的分派、WebView2 宿主与页面的通信协议、转换调度与两级缓存、转换器在线更新、以及界面注入脚本。
- 本项目**不主张**对上述两块上游内容的任何著作权；仓库**不分发**它们（`Assets\`、`tools\` 均在 `.gitignore` 中）。
- 本项目与 QuickLook、Siemens、PTC、Dassault、Autodesk 等公司无隶属或背书关系。

**两个上游项目地址一览：**

| 项目 | 地址 | 许可 |
| --- | --- | --- |
| QuickLook.Plugin.StepViewer | https://github.com/Mostafa214/QuickLook.Plugin.StepViewer | MIT © 2026 Mostafa Azimi（Mostafa214） |
| cadmpeg | https://github.com/cadmpeg/cadmpeg | Apache-2.0 |

## 1. cadmpeg —— CAD 格式转换引擎

- 项目：https://github.com/cadmpeg/cadmpeg
- 许可：Apache License 2.0
- 使用方式：本插件把 NX/UG、Creo、CATIA、SolidWorks、Inventor 等原生文件交给 `cadmpeg.exe` 转成 STEP，再由 OpenCASCADE（前端 wasm）显示。
- 获取方式：`pwsh -File .\scripts\fetch-cadmpeg.ps1`（从官方 Release 下载并按官方 `.sha256` 校验）。
- 重新分发注意：Apache-2.0 允许随包分发二进制，但必须保留其 `LICENSE`（本项目放在 `tools\cadmpeg-LICENSE.txt`）并注明修改。**请勿把 `cadmpeg.exe` 提交进 git**（300 MB，`.gitignore` 已排除）。

## 2. QuickLook.Plugin.StepViewer 的前端资源（Assets）

- 来源：https://github.com/Mostafa214/QuickLook.Plugin.StepViewer （作者 Mostafa214）的前端资源：`Assets\viewer.html`、`Assets\js`、`Assets\css`、OpenCASCADE 的 `occt-import-js.wasm`。
- 许可：上游仓库为 **MIT License（© 2026 Mostafa Azimi / Mostafa214）**。MIT 允许修改与再分发，条件是保留其版权声明与许可文本——本仓库把这份声明放在本节与 `README.md` 的来源声明中。
- 本项目仍然**不把 `Assets\` 提交进 git**，主要原因是让仓库保持轻量（这些资源约 9.4 MB），其次也避免与上游版本脱钩，不是因为许可禁止：
  - 构建前用 `pwsh -File .\scripts\prepare-assets.ps1` 从你本机已装的 StepViewer 复制，或直接从上游仓库取；
  - 若要分发带 Assets 的成品包（`.qlplugin`），包内必须附 StepViewer 的 MIT 许可全文与作者署名，并如实说明其中含本项目的本地化改动（本项目发布的成品包已这样做，见 `THIRD-PARTY-NOTICES.txt`）。
- 界面上的底部布局调整（右下角「更新转换器」入口、提示条与「?」重排、抽屉联动）通过宿主注入 CSS/JS 完成，不改 `Assets` 的样式表结构；中文本地化与默认显示调整则直接落在 `Assets` 文件里，两者不要混淆。

## 3. QuickLook

- 项目：https://github.com/QL-Win/QuickLook
- 许可：GPL-3.0
- 关系：本插件作为 QuickLook 的插件运行，编译时引用其 `QuickLook.Common.dll`，运行时分发形态是独立 DLL，不包含、不链接 QuickLook 的源码。

## 4. Microsoft.Web.WebView2 与 System.* 依赖

- 来源：NuGet `Microsoft.Web.WebView2`（`Microsoft.Web.WebView2.Core.dll`、`Microsoft.Web.WebView2.Wpf.dll`、`WebView2Loader.dll`）与 .NET Framework 的可再分发程序集（`System.Text.Json`、`System.Memory` 等）。
- 许可：Microsoft 软件许可条款，允许随应用再分发这些运行时组件。
- 位置：`lib\`（构建引用用），打包时复制到插件根目录与 `runtimes\win-x64|win-x86\native\`。

## 5. OpenCASCADE / occt-import-js

- 前端 `Assets` 里的 `occt-import-js.js` / `occt-import-js.wasm` 来自 [occt-import-js](https://github.com/kovacsv/occt-import-js)（OpenCASCADE 的 WebAssembly 封装），许可 **LGPL-2.1**；其内部为 [OpenCASCADE Technology](https://dev.opencascade.org/)（LGPL-2.1 + 例外条款）。
- 本仓库不分发这两个文件（随 `Assets` 一起由本机准备）；本项目发布的成品包会随包带上 `tools\LGPL-2.1.txt` 与合规说明（可替换、未修改、源码地址），见 `THIRD-PARTY-NOTICES.txt` 第 3 节。

## 6. 图标

- `icon.ico` 为本项目自制，随 MIT 许可发布。

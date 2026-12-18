# 仓库维护说明

仓库地址：**https://github.com/tandiguo/QuickLook.Plugin.NxCreoViewer**（Public，MIT）

当前状态（2026-12-18）：源码、脚本、文档、元数据、截图、图标全部在库；**仓库里不放二进制**，成品包通过 Release 分发，最新为 **v2.7.5**（单文件 `QuickLook.Plugin.NxCreoViewer_v2.7.5.qlplugin`，约 101 MB）。

## 1. 为什么仓库里没有二进制

| 内容 | 处理方式 | 原因 |
| --- | --- | --- |
| `lib\*.dll`（12 个） | `scripts\prepare-lib.ps1` 从本机已装插件或 NuGet 取 | 微软可再分发运行时组件，版本跟随 SDK，不必进 git |
| `Assets\`（43 个文件，约 9.4 MB） | `scripts\prepare-assets.ps1` 从本机已装 StepViewer 复制 | 体积大、跟上游版本走；上游 MIT 可再分发，但要保留署名与许可全文，并如实说明本项目在其上做了本地化改动 |
| `tools\cadmpeg.exe`（286 MB） | `scripts\fetch-cadmpeg.ps1` 下官方 Release 并按 `.sha256` 校验 | 300 MB 二进制不进仓库 |
| `runtimes\`、`dist\`、编译出的 DLL | `.gitignore` 排除 | 构建产物 |

## 2. 构建（本机实测可跑通）

```powershell
git clone https://github.com/tandiguo/QuickLook.Plugin.NxCreoViewer.git
cd QuickLook.Plugin.NxCreoViewer

pwsh -File .\scripts\prepare-lib.ps1        # 取回 12 个依赖 DLL → lib\
pwsh -File .\scripts\prepare-assets.ps1     # 从已装 StepViewer 复制 Assets
pwsh -File .\scripts\fetch-cadmpeg.ps1      # 下载 cadmpeg 并校验 sha256
pwsh -File .\build.ps1                      # → QuickLook.Plugin.NxCreoViewer.dll（87,040 字节）
pwsh -File .\scripts\package.ps1            # → dist\QuickLook.Plugin.NxCreoViewer_v<版本号>.qlplugin
```

实测结果：`prepare-lib` 12/12、`build` 87,040 字节、`package` 约 101 MB / 63 条目。

打包时 `package.ps1` 会自动把这三份许可文件放进包里，别删：
`THIRD-PARTY-NOTICES.txt`、`tools\cadmpeg-LICENSE.txt`、`tools\LGPL-2.1.txt`。

## 3. 发布 Release

**注意 GitHub 网页上传的硬限制：单个文件 64 MB。** 成品包约 101 MB，网页上传会被拒，所以要么用 API 直传，要么先切片再让用户合并（不推荐，用户要多做一步）。

用官方接口直传（推荐）：

```powershell
# 只需 public_repo 权限
$tok  = '<你的 PAT 或 GitHub CLI 令牌>'
$h    = @{Authorization="Bearer $tok";'User-Agent'='nxcreo';Accept='application/vnd.github+json'}
$repo = 'tandiguo/QuickLook.Plugin.NxCreoViewer'

# 1) 建 release（会自动打 tag）
$body   = @{tag_name='v2.7.6'; target_commitish='main'; name='v2.7.6 — 说明'; body='发布说明…'} | ConvertTo-Json
$rel    = Invoke-RestMethod -Method Post "https://api.github.com/repos/$repo/releases" -Headers $h `
          -Body ([Text.Encoding]::UTF8.GetBytes($body)) -ContentType 'application/json; charset=utf-8'

# 2) 挂成品包（上限 2 GB）
$file = '.\dist\QuickLook.Plugin.NxCreoViewer_v2.7.6.qlplugin'
Invoke-RestMethod -Method Post -Headers ($h + @{'Content-Type'='application/zip'}) -InFile $file `
  "https://uploads.github.com/repos/$repo/releases/$($rel.id)/assets?name=$(Split-Path -Leaf $file)"
```

发布说明里请固定写上：单文件、按空格安装、MD5 校验值、许可出处（StepViewer MIT / cadmpeg Apache-2.0 / OCCT LGPL-2.1 / three.js MIT）。

## 4. 改动的合规要点（别漏）

- 只要动了 `Assets\` 里的汉化或默认显示设置，`THIRD-PARTY-NOTICES.txt` 第 1 节里"22 个文件带改动、3 个新增"这个数字要跟着核对更新，README 与 NOTICE.md 里同一口径也一起改。
- 升级基线到 StepViewer 新版本时，先重新 `prepare-assets`，再把本地化改动按清单套一遍；同时更新声明里写的基线版本号。
- `occt-import-js.wasm/.js` 不要改：LGPL 允许分发的前提是能替换、能拿到源码，声明里已写明这两点。

## 5. 日常维护

- 仓库 **Settings → Topics**：`quicklook quicklook-plugin cad nx creo catia stepviewer webview2 cadmpeg`。
- **About** 里贴简介与一条命令安装说明。
- 开 Issue 模板，让报格式问题的用户附：文件后缀、cadmpeg 版本（插件右下角按钮可见）、`%LOCALAPPDATA%\QuickLook.Plugin.NxCreoViewer\Logs\nxcreo-viewer.log` 最后 20 行。

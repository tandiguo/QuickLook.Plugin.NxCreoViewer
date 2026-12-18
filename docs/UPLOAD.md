# 仓库维护说明（已建库并推送）

仓库地址：**https://github.com/tandiguo/QuickLook.Plugin.NxCreoViewer**（Public，MIT）

当前状态：源码、脚本、文档、元数据已通过 GitHub 连接器推送完成。**二进制文件不在仓库里**，原因见下。

## 1. 为什么仓库里没有二进制

| 内容 | 处理方式 | 原因 |
| --- | --- | --- |
| `lib\*.dll`（12 个） | `scripts\prepare-lib.ps1` 从本机已装插件或 NuGet 取 | 微软可再分发运行时组件，版本跟随 SDK，不必进 git |
| `Assets\`（43 个文件，9.4 MB） | `scripts\prepare-assets.ps1` 从本机已装 StepViewer 复制 | 体积大、跟上游版本走；上游是 MIT，可再分发但要保留署名 |
| `tools\cadmpeg.exe`（286 MB） | `scripts\fetch-cadmpeg.ps1` 下官方 Release 并按 `.sha256` 校验 | 300 MB 二进制不进仓库 |
| `runtimes\`、`dist\`、编译出的 DLL | `.gitignore` 排除 | 构建产物 |

## 2. 还差哪 4 个文件（需要你手动拖一次）

这几个是纯二进制，文本接口传不了，用网页拖拽 30 秒搞定：

1. 打开 https://github.com/tandiguo/QuickLook.Plugin.NxCreoViewer/upload/main
2. 把本机这几份拖进去（保持目录结构）：
   - `docs\screenshots\界面总览.png`
   - `docs\screenshots\剖切抽屉.png`
   - `icon.ico`（打包时用，可放仓库根）
   - `assets-extra\plugin-icon.png`
3. 提交信息写 `docs: 补截图与图标`。

拖完 README 首屏的截图就能正常显示（现在如果显示裂图，就是这步还没做）。

## 3. 在你自己的电脑上构建（已验证可跑通）

```powershell
git clone https://github.com/tandiguo/QuickLook.Plugin.NxCreoViewer.git
cd QuickLook.Plugin.NxCreoViewer

pwsh -File .\scripts\prepare-lib.ps1        # 取回 12 个依赖 DLL → lib\
pwsh -File .\scripts\prepare-assets.ps1     # 从已装 StepViewer 复制 Assets
pwsh -File .\scripts\fetch-cadmpeg.ps1      # 下载 cadmpeg 0.7.8 并校验
pwsh -File .\build.ps1                      # → QuickLook.Plugin.NxCreoViewer.dll（87,040 字节）
pwsh -File .\scripts\package.ps1            # → dist\QuickLook.Plugin.NxCreoViewer_v2.7.3.qlplugin
```

这四步在本机实测通过：`prepare-lib` 12/12、`build` 87,040 字节、`package` 101 MB / 61 条目。

## 4. 发布 Release（可选）

```powershell
git tag v2.7.3
git push origin v2.7.3
```

然后 **Releases → Draft a new release** 选 `v2.7.3`，把 `CHANGELOG.md` 对应一段贴进去。

> 成品 `.qlplugin` 里打包了 StepViewer 的 `Assets`（MIT，© Mostafa214）和 cadmpeg（Apache-2.0）。要挂到公开 Release 的话，包内请附上这两份许可全文与署名；只想先稳妥一点，就先不发 Release，让使用者按第 3 节自己构建。

## 5. 第一次提交后建议顺手做的事

- 仓库 **Settings → Topics**：`quicklook quicklook-plugin cad nx creo catia stepviewer webview2 cadmpeg`。
- **About** 里贴上简介与一条命令安装说明。
- 开 Issue 模板，让报格式问题的用户附：文件后缀、cadmpeg 版本（插件右下角按钮可见）、`%LOCALAPPDATA%\QuickLook.Plugin.NxCreoViewer\Logs\nxcreo-viewer.log` 最后 20 行。

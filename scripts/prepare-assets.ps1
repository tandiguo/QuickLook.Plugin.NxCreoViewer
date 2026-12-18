#!/usr/bin/env pwsh
<#
准备前端资源：把 QuickLook.Plugin.StepViewer 的 Assets 复制到本工程。

为什么要这一步：本插件的显示层直接复用 StepViewer 3.x 的 web 前端（viewer.html + js + css
+ OpenCASCADE 的 wasm），那份资源不是本项目的代码、也没有可再分发的许可证，所以仓库里
不放，改成构建时从你本机已安装的 StepViewer 里取用（等同你自己在本地使用它）。

用法：
  pwsh -File .\scripts\prepare-assets.ps1
  pwsh -File .\scripts\prepare-assets.ps1 -SourceDir "D:\x\QuickLook.Plugin.StepViewer"
#>
param(
    [string]$SourceDir = ''
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$dest = Join-Path $root 'Assets'

if (-not $SourceDir) {
    $candidates = @(
        (Join-Path $env:APPDATA 'pooi.moe\QuickLook\QuickLook.Plugin\QuickLook.Plugin.StepViewer'),
        (Join-Path $env:LOCALAPPDATA 'Packages\21090PaddyXu.QuickLook_egxr34yet59cg\LocalCache\Roaming\pooi.moe\QuickLook\QuickLook.Plugin\QuickLook.Plugin.StepViewer'),
        (Join-Path $env:USERPROFILE 'Desktop\QuickLook.Plugin.StepViewer')
    )
    $SourceDir = $candidates | Where-Object { Test-Path (Join-Path $_ 'Assets\viewer.html') } | Select-Object -First 1
}

if (-not $SourceDir -or -not (Test-Path (Join-Path $SourceDir 'Assets\viewer.html'))) {
    throw "找不到 StepViewer 的 Assets。请先安装 QuickLook.Plugin.StepViewer 3.x，再用 -SourceDir 指定其目录。"
}

foreach ($n in @('viewer.html', 'css', 'js')) {
    if (-not (Test-Path (Join-Path $SourceDir "Assets\$n"))) { throw "来源 Assets 缺少 $n：$SourceDir" }
}

if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
Copy-Item (Join-Path $SourceDir 'Assets') $dest -Recurse -Force

$files = Get-ChildItem $dest -Recurse -File
Write-Host ("已复制 Assets：{0} 个文件，{1} MB" -f $files.Count, [math]::Round(($files | Measure-Object Length -Sum).Sum / 1MB, 1))

# 本项目自制的图标（不是 StepViewer 的东西）补进 Assets
$extra = Join-Path $root 'assets-extra'
if (Test-Path $extra) {
    Get-ChildItem $extra -File | Copy-Item -Destination $dest -Force
    Write-Host ("已补入自制资源：" + ((Get-ChildItem $extra -File).Name -join ', '))
}

Write-Host ("来源：" + $SourceDir)
Write-Host "注意：Assets 目录只在你本机使用，不要提交到公开仓库（.gitignore 已排除）。"

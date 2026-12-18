#!/usr/bin/env pwsh
<#
打安装包：把工程目录打包成 dist\QuickLook.Plugin.NxCreoViewer_v<版本>.qlplugin
（.qlplugin 就是 zip，QuickLook 4.x 对文件按空格即可调出安装面板。）

前置：src 可编译、Assets 已由 prepare-assets.ps1 就位、tools\cadmpeg.exe 已由 fetch-cadmpeg.ps1 就位。

用法：
  pwsh -File .\scripts\package.ps1
#>
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$dll  = Join-Path $root 'QuickLook.Plugin.NxCreoViewer.dll'
$meta = Join-Path $root 'QuickLook.Plugin.Metadata.config'

foreach ($need in @($dll, $meta, (Join-Path $root 'Assets\viewer.html'), (Join-Path $root 'tools\cadmpeg.exe'))) {
    if (-not (Test-Path -LiteralPath $need)) {
        throw "缺少 $need —— 先跑 build.ps1 / prepare-assets.ps1 / fetch-cadmpeg.ps1"
    }
}

[xml]$x = Get-Content -LiteralPath $meta
$ver = $x.Metadata.Version
if ([string]::IsNullOrWhiteSpace($ver)) { throw "元数据里没有 Version" }

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$out = Join-Path $dist ("QuickLook.Plugin.NxCreoViewer_v" + $ver + ".qlplugin")
if (Test-Path $out) { Remove-Item $out -Force }

# 只装运行期需要的东西，源码/脚本/工程文件不进包
$stage = Join-Path $env:TEMP ('nxcreo-pack-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $stage | Out-Null

Copy-Item $dll $stage -Force
Copy-Item $meta $stage -Force
Copy-Item (Join-Path $root 'icon.ico') $stage -Force -ErrorAction SilentlyContinue
# 第三方许可声明随包分发：StepViewer(MIT)、cadmpeg(Apache-2.0)、occt-import-js(LGPL)、three.js(MIT) 等
$notices = Join-Path $root 'THIRD-PARTY-NOTICES.txt'
if (Test-Path $notices) { Copy-Item $notices $stage -Force }
Get-ChildItem (Join-Path $root 'lib') -File | Copy-Item -Destination $stage -Force
Copy-Item (Join-Path $root 'Assets') (Join-Path $stage 'Assets') -Recurse -Force
Copy-Item (Join-Path $root 'tools')  (Join-Path $stage 'tools')  -Recurse -Force
# WebView2 的加载器按位数分目录：lib\WebView2Loader.dll 是 x64 版本，只放到 win-x64。
# QuickLook 官方安装包是 64 位宿主，不需要 x86 那一份。
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'runtimes\win-x64\native') | Out-Null
Copy-Item (Join-Path $root 'lib\WebView2Loader.dll') (Join-Path $stage 'runtimes\win-x64\native\WebView2Loader.dll') -Force

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $out, [IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item $stage -Recurse -Force

$z = [IO.Compression.ZipFile]::OpenRead($out)
$count = $z.Entries.Count
$z.Dispose()

Write-Host ("已生成：" + $out)
Write-Host ("{0} MB，{1} 条目，MD5 {2}" -f [math]::Round((Get-Item $out).Length / 1MB, 1), $count, (Get-FileHash $out -Algorithm MD5).Hash)
Write-Host "提示：包内含 StepViewer 的 Assets（MIT © Mostafa214）与 cadmpeg（Apache-2.0），对外分发时务必同时带上包内的 THIRD-PARTY-NOTICES.txt 与 tools\cadmpeg-LICENSE.txt。"

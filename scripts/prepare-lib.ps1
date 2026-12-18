#!/usr/bin/env pwsh
# 准备编译/打包所需的运行期依赖 DLL（lib\）
#
# 为什么不把这些 DLL 提交进 git：
#   它们全是微软可再分发运行时组件（WebView2 SDK + System.*），体积不小、版本跟随 SDK，
#   更适合由脚本按需从你本机已安装的插件或 NuGet 缓存里取，而不是把二进制塞进仓库。
#
# 用法：pwsh -File .\scripts\prepare-lib.ps1 [-Source <目录>]
#   不带 -Source 时自动依次尝试：
#     1) 本机已装 QuickLook.Plugin.StepViewer 插件目录（里面这套 DLL 与本项目完全相同）
#     2) 本机已装 QuickLook.Plugin.NxCreoViewer 插件目录
#     3) NuGet 包缓存里的 Microsoft.Web.WebView2
param(
    [string]$Source
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$lib  = Join-Path $root 'lib'
New-Item -ItemType Directory -Force -Path $lib | Out-Null

# 需要 12 个：2 个用于编译，其余是运行期依赖
$needed = @(
    'Microsoft.Web.WebView2.Core.dll',
    'Microsoft.Web.WebView2.Wpf.dll',
    'WebView2Loader.dll',
    'Microsoft.Bcl.AsyncInterfaces.dll',
    'System.Buffers.dll',
    'System.Memory.dll',
    'System.Numerics.Vectors.dll',
    'System.Runtime.CompilerServices.Unsafe.dll',
    'System.Text.Encodings.Web.dll',
    'System.Text.Json.dll',
    'System.Threading.Tasks.Extensions.dll',
    'System.ValueTuple.dll'
)

function Get-CandidateDirs {
    $pluginRoot = Join-Path $env:APPDATA 'pooi.moe\QuickLook\QuickLook.Plugin'
    $dirs = @()
    foreach ($name in @('QuickLook.Plugin.StepViewer', 'QuickLook.Plugin.NxCreoViewer')) {
        $dirs += (Join-Path $pluginRoot $name)
    }
    $nuget = Join-Path $env:USERPROFILE '.nuget\packages\microsoft.web.webview2'
    if (Test-Path $nuget) {
        $dirs += (Get-ChildItem $nuget -Directory | Sort-Object Name -Descending |
                  ForEach-Object { Join-Path $_.FullName 'lib\net45' })
        $dirs += (Get-ChildItem $nuget -Directory | Sort-Object Name -Descending |
                  ForEach-Object { Join-Path $_.FullName 'runtimes\win-x64\native' })
    }
    return $dirs | Where-Object { Test-Path $_ }
}

$sources = if ($Source) { @($Source) } else { Get-CandidateDirs }
if (-not $sources) {
    throw '找不到可用的依赖来源。请先安装 QuickLook.Plugin.StepViewer，或用 -Source 指定一个含这些 DLL 的目录。'
}

$copied = 0; $missing = @()
foreach ($name in $needed) {
    $hit = $null
    foreach ($dir in $sources) {
        $p = Join-Path $dir $name
        if (Test-Path $p) { $hit = $p; break }
    }
    # WebView2Loader 在 runtimes\win-x64\native 里
    if (-not $hit) {
        foreach ($dir in $sources) {
            $p = Join-Path $dir 'runtimes\win-x64\native\' + $name
            if (Test-Path $p) { $hit = $p; break }
        }
    }
    if ($hit) {
        Copy-Item $hit (Join-Path $lib $name) -Force
        Write-Host ("  取到 " + $name.PadRight(44) + [math]::Round((Get-Item $hit).Length/1KB,0) + " KB")
        $copied++
    } else {
        $missing += $name
    }
}

Write-Host ""
Write-Host ("已放入 lib\：" + $copied + " / " + $needed.Count + " 个")
if ($missing.Count) {
    Write-Host ("缺少：" + ($missing -join ', ')) -ForegroundColor Yellow
    Write-Host '这几个 DLL 只影响"打包成品"和少数运行期路径，编译 DLL 本身只需要 WebView2.Core 与 WebView2.Wpf。'
    exit 1
}
Write-Host "下一步：pwsh -File .\build.ps1"

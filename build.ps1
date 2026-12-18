#!/usr/bin/env pwsh
# 构建 QuickLook.Plugin.NxCreoViewer.dll（用 .NET Framework 自带的 csc，无需 SDK）
# 用法：pwsh -File .\build.ps1
$ErrorActionPreference = 'Stop'

$root   = Split-Path -Parent $MyInvocation.MyCommand.Path
$src    = Join-Path $root 'src'
$lib    = Join-Path $root 'lib'
$outDll = Join-Path $root 'QuickLook.Plugin.NxCreoViewer.dll'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "找不到 csc.exe：$csc（需要 .NET Framework 4.x 运行时/开发包）" }

$quickLookCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\QuickLook'),
    (Join-Path $env:ProgramFiles 'QuickLook'),
    (Join-Path ${env:ProgramFiles(x86)} 'QuickLook')
)
$qlDir = $quickLookCandidates | Where-Object { $_ -and (Test-Path (Join-Path $_ 'QuickLook.Common.dll')) } | Select-Object -First 1
if (-not $qlDir) { throw '没找到 QuickLook.Common.dll，请先安装 QuickLook（https://github.com/QL-Win/QuickLook）' }
Write-Host ("引用 QuickLook.Common.dll： " + $qlDir)

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf       = Join-Path $framework 'WPF'

$refs = @(
    (Join-Path $qlDir 'QuickLook.Common.dll'),
    (Join-Path $framework 'System.dll'),
    (Join-Path $framework 'System.Core.dll'),
    (Join-Path $framework 'System.Drawing.dll'),
    (Join-Path $framework 'System.IO.Compression.dll'),
    (Join-Path $framework 'System.IO.Compression.FileSystem.dll'),
    (Join-Path $framework 'System.Xaml.dll'),
    (Join-Path $wpf 'PresentationFramework.dll'),
    (Join-Path $wpf 'PresentationCore.dll'),
    (Join-Path $wpf 'WindowsBase.dll'),
    (Join-Path $lib 'Microsoft.Web.WebView2.Core.dll'),
    (Join-Path $lib 'Microsoft.Web.WebView2.Wpf.dll')
)
foreach ($r in $refs) { if (-not (Test-Path -LiteralPath $r)) { throw "缺少引用：$r" } }

$sources = Get-ChildItem -Path $src -Filter *.cs | ForEach-Object { $_.FullName }

$cscArgs = @('/target:library', '/platform:anycpu', '/optimize+', '/warn:4', '/nologo', "/out:$outDll")
foreach ($r in $refs) { $cscArgs += "/r:$r" }
$cscArgs += $sources

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

Write-Host ("已生成：" + $outDll + "  (" + (Get-Item -LiteralPath $outDll).Length + " 字节)")

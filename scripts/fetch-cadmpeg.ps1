#!/usr/bin/env pwsh
<#
下载 cadmpeg 转换引擎到 tools\ 目录，并校验官方 .sha256。

cadmpeg 是第三方开源项目（Apache-2.0）： https://github.com/cadmpeg/cadmpeg
仓库里不放这个 300 MB 的可执行文件，需要时现下。

用法：
  pwsh -File .\scripts\fetch-cadmpeg.ps1              # 取最新版
  pwsh -File .\scripts\fetch-cadmpeg.ps1 -Tag v0.7.8  # 指定版本
#>
param(
    [string]$Tag = ''
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$root  = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$tools = Join-Path $root 'tools'
New-Item -ItemType Directory -Force -Path $tools | Out-Null

$headers = @{ 'User-Agent' = 'QuickLook.Plugin.NxCreoViewer-build'; 'Accept' = 'application/vnd.github+json' }
$api = 'https://api.github.com/repos/cadmpeg/cadmpeg/releases?per_page=15'
Write-Host "查询 cadmpeg 发布页…"
$releases = Invoke-RestMethod $api -Headers $headers -TimeoutSec 30

$assets = @()
foreach ($rel in $releases) {
    if ($Tag -and $rel.tag_name -ne $Tag) { continue }
    $nameTag = $rel.tag_name
    $assets = @($rel.assets | Where-Object { $_.name -match 'windows' -and $_.name -like '*.zip' })
    foreach ($a in $rel.assets) { $a | Add-Member -NotePropertyName '__tag' -NotePropertyValue $nameTag -Force }
    if ($assets) { break }
}

# 优先 x86_64 windows 包
$zipAsset = $assets | Where-Object { $_.name -match 'x86_64.*windows' } | Select-Object -First 1
if (-not $zipAsset) { $zipAsset = $assets | Select-Object -First 1 }
if (-not $zipAsset) { throw "没在发布页找到 Windows 包（tag=$Tag）" }

$tagName = $zipAsset.__tag
$shaAsset = $null
if ($rel.assets) { $shaAsset = $rel.assets | Where-Object { $_.name -eq ($zipAsset.name + '.sha256') } | Select-Object -First 1 }

$tmp = Join-Path $env:TEMP ('nxcreo-cadmpeg-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
$zipPath = Join-Path $tmp $zipAsset.name

Write-Host ("下载 " + $zipAsset.name + "（" + [math]::Round($zipAsset.size / 1MB, 1) + " MB，tag=" + $tagName + "）")
Invoke-WebRequest -Uri $zipAsset.browser_download_url -OutFile $zipPath -Headers @{ 'User-Agent' = 'QuickLook.Plugin.NxCreoViewer-build' } -TimeoutSec 1800

$actual = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLower()
$expected = ''
if ($shaAsset) {
    $shaText = Invoke-WebRequest -Uri $shaAsset.browser_download_url -Headers @{ 'User-Agent' = 'QuickLook.Plugin.NxCreoViewer-build' } -TimeoutSec 120
    $expected = (($shaText.Content -split '\s+')[0]).ToLower()
} elseif ($zipAsset.digest) {
    $expected = ($zipAsset.digest -replace '^sha256:', '').ToLower()
}
if ($expected) {
    if ($actual -ne $expected) { throw "校验失败：期望 $expected，实际 $actual" }
    Write-Host "sha256 校验通过：$actual"
} else {
    Write-Host "警告：没有可用的 sha256，跳过校验（实际 $actual）" -ForegroundColor Yellow
}

Expand-Archive -LiteralPath $zipPath -DestinationPath $tmp -Force
$exe = Get-ChildItem $tmp -Recurse -Filter 'cadmpeg.exe' -File | Select-Object -First 1
if (-not $exe) { throw "压缩包里没有 cadmpeg.exe" }

Copy-Item $exe.FullName (Join-Path $tools 'cadmpeg.exe') -Force
$lic = Get-ChildItem $tmp -Recurse -Include 'LICENSE*','*.LICENSE' -File | Select-Object -First 1
if ($lic) { Copy-Item $lic.FullName (Join-Path $tools 'cadmpeg-LICENSE.txt') -Force }
else {
    @(
        'cadmpeg - Convert all CAD formats',
        'Copyright (c) cadmpeg contributors',
        'Licensed under the Apache License, Version 2.0',
        'https://github.com/cadmpeg/cadmpeg  |  http://www.apache.org/licenses/LICENSE-2.0'
    ) | Set-Content (Join-Path $tools 'cadmpeg-LICENSE.txt') -Encoding utf8
}

Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
$ver = (& (Join-Path $tools 'cadmpeg.exe') --version) 2>&1 | Select-Object -First 1
Write-Host ("完成：" + (Join-Path $tools 'cadmpeg.exe') + "  (" + $ver + ")")

<#
  打包脚本：构建 + 生成便携版 zip

  用法：
    .\tools\package.ps1                 # Release 构建
    .\tools\package.ps1 -Configuration Debug

  产物：
    dist\LenovoLegionToolkit-Enhancements\     可直接运行的目录
    dist\LenovoLegionToolkit-Enhancements.zip  便携包
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'LenovoLegionToolkit.WPF\LenovoLegionToolkit.WPF.csproj'
$outDir = Join-Path $root "LenovoLegionToolkit.WPF\bin\$Configuration\net8.0-windows\win-x64"
$distDir = Join-Path $root 'dist'
$stageDir = Join-Path $distDir 'LenovoLegionToolkit-Enhancements'
$zipPath = Join-Path $distDir 'LenovoLegionToolkit-Enhancements.zip'

Write-Host "[1/4] 构建 $Configuration ..." -ForegroundColor Cyan
& dotnet build $project -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw "构建失败" }

if (-not (Test-Path (Join-Path $outDir 'Lenovo Legion Toolkit.exe'))) {
    throw "找不到构建输出：$outDir"
}

Write-Host "[2/4] 准备 dist 目录 ..." -ForegroundColor Cyan
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
Copy-Item (Join-Path $outDir '*') $stageDir -Recurse -Force

Write-Host "[2.5/4] 补齐增强组件（publish 可能漏掉 .sys）..." -ForegroundColor Cyan
$binSources = Join-Path $root 'LenovoLegionToolkit.Lib\Enhancements\Binaries'
$enhOut = Join-Path $outDir 'Enhancements'
New-Item -ItemType Directory -Force -Path $enhOut | Out-Null
if (Test-Path $binSources) {
    Get-ChildItem $binSources | ForEach-Object { Copy-Item $_.FullName (Join-Path $enhOut $_.Name) -Force }
    Write-Host "  已同步 $((Get-ChildItem $binSources | Measure-Object).Count) 个组件"
}

Write-Host "[3/4] 校验增强组件 ..." -ForegroundColor Cyan
$required = @('Enhancements\ryzenadj.exe', 'Enhancements\WinRing0x64.sys', 'Enhancements\WinRing0x64.dll', 'Enhancements\inpoutx64.dll')
foreach ($item in $required) {
    if (-not (Test-Path (Join-Path $stageDir $item))) {
        throw "缺少增强组件：$item"
    }
}

Write-Host "[4/4] 生成 zip ..." -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $stageDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

$size = [math]::Round((Get-Item $zipPath).Length / 1MB, 1)
Write-Host ""
Write-Host "完成：" -ForegroundColor Green
Write-Host "  目录 $stageDir"
Write-Host "  压缩包 $zipPath（$size MB）"
Write-Host ""
Write-Host "使用方式：解压后双击 Lenovo Legion Toolkit.exe（会请求管理员权限）" -ForegroundColor Yellow
Write-Host "注意：与已安装的 LLT 共用配置目录，首次运行前建议备份 %LOCALAPPDATA%\LenovoLegionToolkit" -ForegroundColor Yellow

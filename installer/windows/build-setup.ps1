#requires -Version 5.1
<#
.SYNOPSIS
    发布 Paradrop（win-x64）并编译成 Windows 安装包（Inno Setup）。

.DESCRIPTION
    1. dotnet publish 生成单文件 exe
    2. 调用 ISCC.exe 编译 installer\windows\paradrop.iss -> dist\<AppName>_<版本>_win_x64_Setup.exe

    需要先安装 Inno Setup 6.3+：
        winget install -e --id JRSoftware.InnoSetup
    或从 https://jrsoftware.org/isdl.php 下载安装。

.PARAMETER AppName
    安装包显示名（也是安装目录、快捷方式名与安装包文件名前缀），默认取 .iss 里的 Paradrop。

.PARAMETER DefaultDir
    安装向导里的默认安装目录（需是完整的 Inno 目标，不能只写子目录名）。
    不传则用 {autopf}\<AppName>，即 C:\Program Files\<AppName>。

.EXAMPLE
    .\installer\windows\build-setup.ps1
    .\installer\windows\build-setup.ps1 -SkipPublish        # 已发布过，只重新打安装包
    .\installer\windows\build-setup.ps1 -Version 1.1.1      # 临时指定版本号
    .\installer\windows\build-setup.ps1 -AppName AirBridge  # 改产品名/安装包文件名
    .\installer\windows\build-setup.ps1 -DefaultDir "{autopf}\MyVendor\Paradrop"
#>
param(
    [string]$Version,
    [string]$AppName,
    [string]$DefaultDir,
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$csproj   = Join-Path $repoRoot 'paradrop.csproj'
$iss      = Join-Path $PSScriptRoot 'paradrop.iss'
$publish  = Join-Path $repoRoot 'bin\Release\net10.0\win-x64\publish'
$dist     = Join-Path $repoRoot 'dist'

if (-not $Version) {
    $xml = [xml](Get-Content $csproj)
    $Version = $xml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    if (-not $Version) { $Version = '1.0.0' }
}
if (-not $AppName) { $AppName = 'Paradrop' }
Write-Host "版本号: $Version，产品名: $AppName" -ForegroundColor Cyan

# 1) 发布
if (-not $SkipPublish) {
    Write-Host "发布 win-x64 ..." -ForegroundColor Cyan
    dotnet publish $csproj -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败（$LASTEXITCODE）" }
}

$exe = Join-Path $publish 'paradrop.exe'
if (-not (Test-Path $exe)) { throw "未找到 $exe，请先执行发布（去掉 -SkipPublish）" }
Write-Host ("exe 大小: {0:N1} MB" -f ((Get-Item $exe).Length / 1MB)) -ForegroundColor DarkGray

# 2) 找 ISCC.exe
$candidates = @(
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) {
    throw @"
未找到 Inno Setup 的 ISCC.exe。请先安装（任选其一）：
    1) winget install -e --id JRSoftware.InnoSetup
    2) 从 https://jrsoftware.org/isdl.php 下载并安装 Inno Setup 6
安装后重新运行本脚本即可。
"@
}

# 3) 编译安装包
if (-not (Test-Path $dist)) { New-Item -ItemType Directory -Path $dist -Force | Out-Null }
# 注意：PowerShell 里下划线是合法变量字符，"$AppName_$Version" 会被当成变量 $AppName_，必须用 ${}
$setupName = "${AppName}_${Version}_win_x64_Setup.exe"
Write-Host "编译安装包 ($iscc) ..." -ForegroundColor Cyan

$defines = @("/DMyAppVersion=$Version", "/DMyAppName=$AppName", "/DMyOutputDir=$dist")
if ($DefaultDir) {
    $defines += "/DMyDefaultDirName=$DefaultDir"
    Write-Host "默认安装目录: $DefaultDir" -ForegroundColor Cyan
}
else {
    Write-Host "默认安装目录: {autopf}\$AppName（未指定 -DefaultDir）" -ForegroundColor DarkGray
}

& $iscc @defines $iss
if ($LASTEXITCODE -ne 0) { throw "ISCC 编译失败（$LASTEXITCODE）" }

$setup = Get-ChildItem $dist -Filter $setupName | Select-Object -First 1
if (-not $setup) { throw "未生成 $setupName，请检查 ISCC 输出" }
Write-Host ("`n安装包: {0} ({1:N1} MB)" -f $setup.FullName, ($setup.Length / 1MB)) -ForegroundColor Green

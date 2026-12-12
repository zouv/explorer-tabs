param(
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'ExplorerTabs.sln'
$appProject = Join-Path $root 'src\ExplorerTabs.App\ExplorerTabs.App.csproj'
$appOutput = Join-Path $root 'src\ExplorerTabs.App\bin'
$distDir = Join-Path $root 'dist'
$devDir = Join-Path $distDir 'dev'
$releaseDir = Join-Path $distDir 'release'
. (Join-Path $PSScriptRoot 'PackageTransaction.ps1')
$stagingRoot = Join-Path $root '.runtime\staging'
$stagingDir = Assert-PackagePath (Join-Path $stagingRoot ('package-' + [Guid]::NewGuid().ToString('N'))) $root
$finalDevDir = $devDir; $finalReleaseDir = $releaseDir
$devDir = Join-Path $stagingDir 'dev'; $releaseDir = Join-Path $stagingDir 'release'

# Version is single-sourced from Directory.Build.props (imported by every project).
$version = (& dotnet msbuild $appProject -getProperty:Version -nologo 2>$null | Select-Object -Last 1)
if ($null -ne $version) { $version = $version.Trim() }
if ([string]::IsNullOrEmpty($version) -or $version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Cannot read <Version> from Directory.Build.props via $appProject."
}

$devUnpack = Join-Path $stagingDir "debug-source\ExplorerTabs_${version}_x64-unpack-debug"
$devLogs = Join-Path $devUnpack 'logs'
$devZip = Join-Path $devDir "ExplorerTabs_${version}_x64-unpack-debug.zip"
$relUnpack = Join-Path $releaseDir 'unpack'
$relZip = Join-Path $releaseDir "ExplorerTabs_${version}_x64-unpack.zip"
$relSetup = Join-Path $releaseDir "ExplorerTabs_${version}_x64-setup.exe"

# A running host may hold files under dist and may have attached Explorer windows.
# Never close one silently: ask first, and only continue after an explicit Y.
$running = @(Get-Process -Name ExplorerTabs -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    Write-Host ""
    Write-Host "[WARN] 检测到 ExplorerTabs 正在运行：" -ForegroundColor Yellow
    foreach ($process in $running) {
        $processPath = $null
        try { $processPath = $process.Path } catch { }
        if ([string]::IsNullOrEmpty($processPath)) { $processPath = '(无法读取路径)' }
        Write-Host ("       PID {0}  {1}" -f $process.Id, $processPath)
    }
    Write-Host "       关闭宿主后，已嵌入的标签窗口可能一并关闭且无法恢复。"
    if ([Console]::IsInputRedirected) {
        throw "ExplorerTabs is still running. Exit it before packaging (non-interactive input, cannot confirm closing it)."
    }
    $answer = Read-Host "是否强制关闭并继续打包？输入 Y 确认，其它任意输入取消"
    if ($answer -notmatch '^\s*[Yy]([Ee][Ss])?\s*$') {
        Write-Host "[INFO] 已取消打包，请先手动退出 ExplorerTabs。" -ForegroundColor Yellow
        exit 1
    }
    foreach ($process in $running) {
        try { $null = $process.CloseMainWindow() } catch { }
    }
    # Give the normal close (session windows / settings) a bounded chance first.
    $deadline = (Get-Date).AddSeconds(12)
    while ((Get-Process -Name ExplorerTabs -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
    }
    foreach ($process in @(Get-Process -Name ExplorerTabs -ErrorAction SilentlyContinue)) {
        try { $process.Kill(); $process.WaitForExit(5000) } catch { }
    }
    if (@(Get-Process -Name ExplorerTabs -ErrorAction SilentlyContinue).Count -gt 0) {
        throw "无法关闭运行中的 ExplorerTabs（可能需要管理员权限）。请手动退出后重试。"
    }
    Write-Host "[INFO] 已关闭运行中的 ExplorerTabs，继续打包。" -ForegroundColor Green
}

if (Test-Path -LiteralPath (Join-Path $root 'LICENSE')) {
    $license = Join-Path $root 'LICENSE'
} else {
    $license = $null
}

Write-Host "Package | Version = $version"
Write-Host "  dev zip : $devZip"
Write-Host "  unpack  : $relUnpack"
Write-Host "  zip     : $relZip"
Write-Host "  setup   : $relSetup"

# Serialize builds/publication. Keep the common lock file (unlinking would race waiters).
New-Item -ItemType Directory -Force -Path $stagingRoot | Out-Null
$packageLock = [IO.File]::Open((Join-Path $stagingRoot 'package.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
try {
New-Item -ItemType Directory -Force -Path $devLogs, $relUnpack, $devDir, $releaseDir | Out-Null

function Invoke-Build([string]$configuration, [string]$log) {
    if ($SkipBuild) { return }
    & dotnet build $solution -c $configuration --nologo -v:minimal 2>&1 | Out-File -LiteralPath $log -Encoding utf8
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath $log -Tail 40
        throw "$configuration build failed. Log: $log"
    }
}

function Find-Iscc {
    $candidates = @()
    if ($env:LOCALAPPDATA) { $candidates += (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe') }
    if (${env:ProgramFiles(x86)}) { $candidates += (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe') }
    if ($env:ProgramFiles) { $candidates += (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe') }
    $found = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if ($found) { return $found }
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    throw '找不到 Inno Setup 6 的 ISCC.exe。请先安装：winget install JRSoftware.InnoSetup'
}

function Copy-AppFiles([string]$source, [string]$destination, [bool]$includeSymbols) {
    $names = @('ExplorerTabs.exe', 'ExplorerTabs.exe.config', 'ExplorerTabs.Core.dll')
    if ($includeSymbols) { $names += @('ExplorerTabs.pdb', 'ExplorerTabs.Core.pdb') }
    foreach ($name in $names) {
        $file = Join-Path $source $name
        if (-not (Test-Path -LiteralPath $file)) { throw "Missing build output: $file" }
        if ($name -eq 'ExplorerTabs.exe' -or $name -eq 'ExplorerTabs.Core.dll') {
            $builtVersion = [Reflection.AssemblyName]::GetAssemblyName($file).Version.ToString(3)
            if ($builtVersion -ne $version) { throw "Stale build version: $file ($builtVersion != $version)" }
        }
        Copy-Item -LiteralPath $file -Destination (Join-Path $destination $name) -Force
    }
}

function Write-BuildInfo([string]$path) {
    $git = 'unknown'
    try { $git = (& git -C $root rev-parse --short HEAD 2>$null | Select-Object -First 1) } catch { }
    $sdk = (& dotnet --version 2>$null | Select-Object -First 1)
    @(
        "ExplorerTabs $version (dev)"
        "Built: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
        "Git: $git"
        "Dotnet: $sdk"
        "OS: $([Environment]::OSVersion.VersionString)"
    ) | Set-Content -LiteralPath $path -Encoding UTF8
}

# Create a zip whose entries are relative to $source; $prefix adds a top-level
# folder (dev keeps one, release does not, matching the release convention).
function New-Zip([string]$source, [string]$zipPath, [string]$prefix) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    $archive = [System.IO.Compression.ZipFile]::Open($zipPath, 'Create')
    try {
        $base = [IO.Path]::GetFullPath($source).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
        foreach ($file in Get-ChildItem -LiteralPath $source -Recurse -File) {
            $relative = $file.FullName.Substring($base.Length).Replace('\', '/')
            $entry = if ([string]::IsNullOrEmpty($prefix)) { $relative } else { "$prefix/$relative" }
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry) | Out-Null
        }
    } finally {
        $archive.Dispose()
    }
}

# 1) dev: Debug build with PDB, build log and build metadata for troubleshooting.
Write-Host "[1/5] Debug build..."
Invoke-Build 'Debug' (Join-Path $devLogs 'dev-build.log')
Copy-AppFiles (Join-Path $appOutput 'Debug\net48') $devUnpack $true
if ($license) { Copy-Item -LiteralPath $license -Destination (Join-Path $devUnpack 'LICENSE') -Force }

@(
    "ExplorerTabs $version (Debug, x64)"
    "================================="
    ""
    "Debug build for development and troubleshooting."
    "Requires Windows 10 1703+ x64 and .NET Framework 4.8 (included with Windows 10/11)."
    ""
    "Debug info: ExplorerTabs.pdb, ExplorerTabs.Core.pdb, build-info.txt, logs\"
    "User data: %LOCALAPPDATA%\ExplorerTabHost (legacy identity is kept on purpose)."
) | Set-Content -LiteralPath (Join-Path $devUnpack 'README.txt') -Encoding UTF8
Write-BuildInfo (Join-Path $devUnpack 'build-info.txt')

# 2) release: Release build without PDB, runnable in place.
Write-Host "[2/5] Release build..."
Invoke-Build 'Release' (Join-Path $devLogs 'release-build.log')
Copy-AppFiles (Join-Path $appOutput 'Release\net48') $relUnpack $false
if ($license) { Copy-Item -LiteralPath $license -Destination (Join-Path $relUnpack 'LICENSE') -Force }
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $relUnpack 'README.md') -Force
# README references these assets with relative paths; include them so the
# packaged README also renders offline.
foreach ($relative in @('assets\icons\explorer-tabs-a.svg', 'assets\screenshots\main-window.png', 'assets\screenshots\multi-row.png')) {
    $target = Join-Path $relUnpack $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    Copy-Item -LiteralPath (Join-Path $root $relative) -Destination $target -Force
}

@(
    "ExplorerTabs $version (x64)"
    "==========================="
    ""
    "Portable release: double-click ExplorerTabs.exe. No installer or admin rights needed."
    "Requires Windows 10 1703+ x64 and .NET Framework 4.8 (included with Windows 10/11)."
    ""
    "See README.md for usage. User data: %LOCALAPPDATA%\ExplorerTabHost"
    "(legacy identity is kept on purpose)."
) | Set-Content -LiteralPath (Join-Path $relUnpack 'README.txt') -Encoding UTF8

# 3) Installer: per-user setup.exe built from the runnable unpack directory.
Write-Host "[3/5] Creating installer..."
$iscc = Find-Iscc
& $iscc "/DMyVersion=$version" "/DSourceDir=$relUnpack" "/DOutputDir=$releaseDir" (Join-Path $root 'installer\ExplorerTabs.iss') 2>&1 | Out-File -LiteralPath (Join-Path $devLogs 'installer.log') -Encoding utf8
if ($LASTEXITCODE -ne 0) {
    Get-Content -LiteralPath (Join-Path $devLogs 'installer.log') -Tail 40
    throw "Inno Setup failed. Log: $(Join-Path $devLogs 'installer.log')"
}
if (-not (Test-Path -LiteralPath $relSetup)) { throw "Missing installer output: $relSetup" }
$setupVersion = (Get-Item -LiteralPath $relSetup).VersionInfo.FileVersion
if ([string]::IsNullOrEmpty($setupVersion) -or -not $setupVersion.StartsWith($version)) {
    throw "Installer version mismatch: $relSetup ($setupVersion != $version)"
}

# 4) Zip: dev keeps its folder root; release entries sit directly at zip root.
Write-Host "[4/5] Creating dev zip..."
New-Zip $devUnpack $devZip "ExplorerTabs_${version}_x64-unpack-debug"

# 5) Release zip and checksums. Staging is removed only after both zips succeed;
#    dist\release\unpack is the official runnable output and stays.
Write-Host "[5/5] Creating release zip and checksums..."
New-Zip $relUnpack $relZip ''
Test-PackageZip $devUnpack $devZip "ExplorerTabs_$($version)_x64-unpack-debug"
Test-PackageZip $relUnpack $relZip ''
$releaseHash = (Get-FileHash -LiteralPath $relZip -Algorithm SHA256).Hash.ToLowerInvariant()
$setupHash = (Get-FileHash -LiteralPath $relSetup -Algorithm SHA256).Hash.ToLowerInvariant()
@(
    "$releaseHash  $(Split-Path -Leaf $relZip)"
    "$setupHash  $(Split-Path -Leaf $relSetup)"
) | Set-Content -LiteralPath (Join-Path $releaseDir 'SHA256SUMS.txt') -Encoding ASCII
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
# A host can be launched from dist while the build/staging is running. Detect it once
# more right before the directory swap; never replace a running release in place.
foreach ($process in @(Get-Process -Name ExplorerTabs -ErrorAction SilentlyContinue)) {
    $processPath = $null
    try { $processPath = $process.Path } catch { }
    if ([string]::IsNullOrEmpty($processPath)) { continue }
    foreach ($directory in @($finalDevDir, $finalReleaseDir)) {
        $prefix = [IO.Path]::GetFullPath($directory).TrimEnd('\') + '\'
        if ($processPath.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw "ExplorerTabs 正在从发布目录运行（PID $($process.Id)：$processPath）。请先退出该实例（包括隐藏到托盘）再重新打包；本次未替换 dist。"
        }
    }
}
Publish-PackageSet $root $stagingDir $distDir
# Both published successfully. Remove only this invocation's checked backup/source tree.
$cleanupPath = Assert-PackagePath $stagingDir $root
Remove-Item -LiteralPath $cleanupPath -Recurse -Force
$devDir = $finalDevDir; $releaseDir = $finalReleaseDir
$devZip = Join-Path $devDir "ExplorerTabs_$($version)_x64-unpack-debug.zip"
$relUnpack = Join-Path $releaseDir 'unpack'
$relZip = Join-Path $releaseDir "ExplorerTabs_$($version)_x64-unpack.zip"
$relSetup = Join-Path $releaseDir "ExplorerTabs_$($version)_x64-setup.exe"

Write-Host ""
Write-Host "Output files:"
foreach ($file in Get-ChildItem -LiteralPath $devDir, $releaseDir -File | Sort-Object FullName) {
    Write-Host ("  {0}  {1} bytes" -f $file.FullName.Substring($distDir.Length + 1), $file.Length)
}
Write-Host ""
Write-Host "[SUCCESS] Package complete (version $version)."
Write-Host "  dev    : $devZip"
Write-Host "  unpack : $relUnpack"
Write-Host "  zip    : $relZip"
Write-Host "  setup  : $relSetup"

} finally { $packageLock.Dispose() }

# Isolated checks for PackageTransaction.ps1; never touches the real dist directory.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'PackageTransaction.ps1')
$fixture = Assert-PackagePath (Join-Path $root ('.runtime\package-tests-' + [Guid]::NewGuid().ToString('N'))) $root
New-Item -ItemType Directory -Force -Path $fixture | Out-Null
$checks = 0
function Check-Package([bool]$condition, [string]$message) {
    if (-not $condition) { throw "FAIL: $message" }
    $script:checks++; Write-Host "PASS $message"
}
function New-DistFixture([string]$name) {
    $case = Join-Path $fixture $name
    foreach ($dir in @('dist\dev', 'dist\release', 'dist\v-old-release')) {
        New-Item -ItemType Directory -Path (Join-Path $case $dir) -Force | Out-Null
        $leaf = Split-Path -Leaf $dir
        [IO.File]::WriteAllText((Join-Path $case "$dir\old.txt"), "old-$leaf")
    }
    foreach ($dir in @('dev', 'release')) {
        New-Item -ItemType Directory -Path (Join-Path $case "stage\$dir") -Force | Out-Null
        [IO.File]::WriteAllText((Join-Path $case "stage\$dir\new.txt"), 'new')
    }
    return $case
}
try {
    $case = New-DistFixture 'success'
    Publish-PackageSet $case (Join-Path $case 'stage') (Join-Path $case 'dist')
    Check-Package ((Test-Path -LiteralPath (Join-Path $case 'dist\dev\new.txt')) -and (Test-Path -LiteralPath (Join-Path $case 'dist\release\new.txt'))) 'success publishes dev and release'
    Check-Package (Test-Path -LiteralPath (Join-Path $case 'stage\previous\dev\old.txt')) 'success preserves previous dev in staging backup'
    Check-Package (Test-Path -LiteralPath (Join-Path $case 'dist\v-old-release\old.txt')) 'unrelated dist sibling survives success'

    $case = New-DistFixture 'rollback'
    $stage = Join-Path $case 'stage'
    $script:promotionFailed = $false
    & {
        param($case, $stage)
        function Move-Item {
            param([string]$LiteralPath, [string]$Destination)
            if ($LiteralPath -eq (Join-Path $stage 'release')) { throw 'injected second promotion failure' }
            Microsoft.PowerShell.Management\Move-Item -LiteralPath $LiteralPath -Destination $Destination
        }
        try { Publish-PackageSet $case $stage (Join-Path $case 'dist') } catch { $script:promotionFailed = $true }
    } $case $stage
    Check-Package $script:promotionFailed 'second promotion failure detected'
    foreach ($name in @('dev', 'release')) {
        Check-Package (([IO.File]::ReadAllText((Join-Path $case "dist\$name\old.txt"))) -eq "old-$name") "transaction rolls back $name"
    }

    $escape = $false
    try { Assert-PackagePath (Join-Path $fixture '..\..\escape') $fixture | Out-Null } catch { $escape = $true }
    Check-Package $escape 'workspace escape rejected before filesystem mutation'

    $badZip = Join-Path $fixture 'bad.zip'
    [IO.File]::WriteAllText($badZip, 'not-a-zip')
    $bad = $false
    try { Test-PackageZip (Join-Path $case 'dist\dev') $badZip '' } catch { $bad = $true }
    Check-Package $bad 'corrupt ZIP rejected'

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zipSource = Join-Path $fixture 'zip-source'
    New-Item -ItemType Directory -Path $zipSource -Force | Out-Null
    $content = Join-Path $zipSource 'hello.txt'
    [IO.File]::WriteAllText($content, 'hello')
    $goodZip = Join-Path $fixture 'good.zip'
    $archive = [IO.Compression.ZipFile]::Open($goodZip, [IO.Compression.ZipArchiveMode]::Create)
    try { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $content, 'pkg/hello.txt') | Out-Null } finally { $archive.Dispose() }
    Test-PackageZip $zipSource $goodZip 'pkg'
    Check-Package $true 'valid ZIP with prefix accepted'

    Write-Host "PASS: $checks isolated package checks. Real dist and running hosts untouched."
}
finally {
    $cleanup = Assert-PackagePath $fixture $root
    Remove-Item -LiteralPath $cleanup -Recurse -Force
}

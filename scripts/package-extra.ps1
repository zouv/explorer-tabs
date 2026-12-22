param(
    [Parameter(Mandatory = $true)][string]$Directory,
    [Parameter(Mandatory = $true)][string]$Mode,
    [Parameter(Mandatory = $true)][string]$Root,
    [Parameter(Mandatory = $true)][string]$AppName
)
$ErrorActionPreference = 'Stop'
if ($Mode -ne 'Release') { return }
foreach ($relative in @('assets\icons\explorer-tabs-a.svg', 'assets\screenshots\main-window.png', 'assets\screenshots\multi-row.png')) {
    $source = Join-Path $Root $relative
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { continue }
    $target = Join-Path $Directory $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    Copy-Item -LiteralPath $source -Destination $target -Force
}

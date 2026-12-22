[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [switch]$NativeSmoke,
    [switch]$CrossProcessSmoke,
    [switch]$TabUiSmoke,
    [switch]$CreationUiSmoke,
    [switch]$WorkspaceUiSmoke,
    [switch]$SkipPackageChecks
)
. (Join-Path $PSScriptRoot '_common.ps1')

Write-Step "build solution ($Configuration)"
Invoke-Tool 'dotnet' @('build', $Sln, '-c', $Configuration, '--nologo')
$tests = Get-ChildItem -LiteralPath (Join-Path $Root "tests/$AppName.Tests/bin/$Configuration") -Filter "$AppName.Tests.exe" -Recurse -File |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $tests) { throw "Test executable not found under tests/$AppName.Tests/bin/$Configuration" }
Write-Step 'run console tests'
& $tests.FullName
if ($LASTEXITCODE -ne 0) { throw "Unit checks failed with exit code $LASTEXITCODE" }

$smokeFlags = [ordered]@{
    NativeSmoke       = '--native-smoke'
    CrossProcessSmoke = '--cross-process-smoke'
    TabUiSmoke        = '--tab-ui-smoke'
    CreationUiSmoke   = '--creation-ui-smoke'
    WorkspaceUiSmoke  = '--workspace-ui-smoke'
}
foreach ($entry in $smokeFlags.GetEnumerator()) {
    if (-not (Get-Variable -Name $entry.Key -ValueOnly)) { continue }
    Write-Step "run $($entry.Value)"
    & $tests.FullName $entry.Value
    if ($LASTEXITCODE -ne 0) { throw "Smoke failed ($($entry.Value)) with exit code $LASTEXITCODE" }
}
if (-not $SkipPackageChecks) {
    Write-Step 'isolated package checks'
    & (Join-Path $PSScriptRoot 'test-package.ps1')
}
Write-Ok 'Tests passed.'

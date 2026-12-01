#Requires -Version 7.0
param([switch]$NoRestore, [string]$Python = 'python')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/BuildPaths.ps1')
$env:SpaceEngineersBin64 = Resolve-EmmaGameBin
& (Join-Path $PSScriptRoot 'FbGyroCompatibility/Generate.ps1')
foreach ($name in 'BDetectorCoverage','BVoxelScannerRange','BVisualizationScope','PublicPolicy','FbGyroCompatibility') {
    $project = Join-Path $PSScriptRoot $name
    $arguments = @('build',$project,'-c','Release','-v','quiet','-p:NuGetAudit=false')
    if ($NoRestore) { $arguments += '--no-restore' }
    & dotnet @arguments
    if ($LASTEXITCODE) { throw "$name build failed." }
    $framework = if ($name -eq 'PublicPolicy') { 'net8.0' } else { 'net48' }
    $binary = Get-ChildItem (Join-Path $project "bin/Release/$framework") -File |
        Where-Object { if ($framework -eq 'net48') { $_.Extension -eq '.exe' } else { $_.Name -like '*.runtimeconfig.json' } } |
        Select-Object -First 1
    if (!$binary) { throw "$name executable missing." }
    if ($framework -eq 'net48') { & $binary.FullName }
    else { & dotnet ($binary.FullName -replace '\.runtimeconfig\.json$','.dll') }
    if ($LASTEXITCODE) { throw "$name failed." }
}
& $Python (Join-Path $PSScriptRoot 'BVoxelScannerRange/verify-entrypoints.py') (Join-Path $PSScriptRoot '../plugin/src')
if ($LASTEXITCODE) { throw 'Scanner entrypoint coverage checks failed.' }

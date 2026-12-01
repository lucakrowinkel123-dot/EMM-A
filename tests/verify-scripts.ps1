param(
    [switch]$Legacy,
    [string]$SpaceEngineersBin64 = $env:SpaceEngineersBin64,
    [string]$RoslynCsc = $env:EmmaRoslynCsc,
    [string]$Net48References = "$env:USERPROFILE\.nuget\packages\microsoft.netframework.referenceassemblies.net48\1.0.3\build\.NETFramework\v4.8"
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/BuildPaths.ps1')
$SpaceEngineersBin64 = Resolve-EmmaGameBin $SpaceEngineersBin64
$RoslynCsc = Resolve-EmmaRoslyn $RoslynCsc
$versionRoot = Split-Path -Parent $PSScriptRoot
if($Legacy) { & (Join-Path $versionRoot 'scripts/build-legacy-scripts.ps1') -Check }
else {
    $saved=Get-Content -LiteralPath (Join-Path $versionRoot 'scripts/build-inputs.json') -Raw|ConvertFrom-Json
    $current=@(& (Join-Path $versionRoot 'scripts/get-module-inputs.ps1'))
    if(@(Compare-Object $saved $current -Property path,sha256).Count -ne 0){throw 'Generated modules are stale. Run scripts/build-modules.ps1.'}
    foreach($entry in (Get-Content -LiteralPath (Join-Path $versionRoot 'scripts/module-build.json') -Raw|ConvertFrom-Json)) {
        if((Get-FileHash -LiteralPath (Join-Path $versionRoot ('scripts/'+$entry.file))).Hash -ne $entry.sha256){throw "Packed module changed: $($entry.file)"}
    }
}
$generated = Join-Path $PSScriptRoot 'generated'
New-Item -ItemType Directory -Path $generated -Force | Out-Null
$header = @'
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Sandbox.ModAPI.Ingame;
using Sandbox.ModAPI.Interfaces;
using SpaceEngineers.Game.ModAPI.Ingame;
using VRage.Game;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI.Ingame;
using VRage.Game.ModAPI.Ingame.Utilities;
using VRageMath;
using VRage;
public class Program : MyGridProgram {
'@

$managedGameReferences = @()
Get-ChildItem -LiteralPath $SpaceEngineersBin64 -Filter '*.dll' | ForEach-Object {
    try {
        [Reflection.AssemblyName]::GetAssemblyName($_.FullName) | Out-Null
        $managedGameReferences += $_.FullName
    } catch { }
}
$frameworkReferences = @()
Get-ChildItem -LiteralPath $Net48References -Filter '*.dll' | ForEach-Object {
    try {
        [Reflection.AssemblyName]::GetAssemblyName($_.FullName) | Out-Null
        $frameworkReferences += $_.FullName
    } catch { }
}

$packedSources = [Collections.Generic.List[string]]::new()
function Test-ProgrammableBlockScript([string]$name) {
    $stem = [IO.Path]::GetFileNameWithoutExtension($name).Replace(' ', '-')
    $sourcePath = Join-Path $generated ($stem + '.verify.cs')
    $outputPath = Join-Path $generated ($stem + '.verify.dll')
    $responsePath = Join-Path $generated ($stem + '.verify.rsp')
    $body = [IO.File]::ReadAllText((Join-Path $versionRoot ('scripts\' + $name)), (New-Object Text.UTF8Encoding($false, $true)))
    if(!$Legacy -and $body.Length -ge 100000) { throw "$name has $($body.Length) characters; limit is strictly below 100000." }
    [IO.File]::WriteAllText($sourcePath, $header + $body + "`n}", (New-Object Text.UTF8Encoding($false)))
    $arguments = @('/nologo', '/target:library', '/langversion:7.3', '/nostdlib+', "/out:`"$outputPath`"")
    foreach ($reference in ($frameworkReferences + $managedGameReferences)) {
        $arguments += "/r:`"$reference`""
    }
    $arguments += "`"$sourcePath`""
    [IO.File]::WriteAllLines($responsePath, $arguments, (New-Object Text.UTF8Encoding($false)))
    & dotnet $RoslynCsc "@$responsePath"
    if ($LASTEXITCODE -ne 0) {
        throw "$name failed programmable-block compilation."
    }
    Write-Host "$name compile OK"
    $packedSources.Add($sourcePath)
}

Test-ProgrammableBlockScript 'EMM-A Carrier.txt'
Test-ProgrammableBlockScript 'EMM-A Miner.txt'
if(!$Legacy) {
    Test-ProgrammableBlockScript 'EMM-A Carrier Pilot.txt'
    Test-ProgrammableBlockScript 'EMM-A Carrier LCD.txt'
    Test-ProgrammableBlockScript 'EMM-A Carrier Fleet.txt'
    & (Join-Path $PSScriptRoot '../scripts/build-station.ps1')
    Test-ProgrammableBlockScript 'EMM-A Station Ledger.txt'
    Test-ProgrammableBlockScript 'EMM-A Miner Pilot.txt'
    $checker = Join-Path $generated 'VerifyProgrammableBlocks.exe'
    $checkerRefs = @(foreach ($name in 'mscorlib','System','System.Core') { "/r:$Net48References/$name.dll" }) +
        @(foreach ($name in 'netstandard','VRage','VRage.Scripting','SpaceEngineers.Game','Sandbox.Game','VRage.Library') { "/r:$SpaceEngineersBin64/$name.dll" })
    & dotnet $RoslynCsc /nologo /nostdlib+ /platform:x64 "/out:$checker" @checkerRefs (Join-Path $versionRoot 'tools/VerifyProgrammableBlocks.cs')
    if ($LASTEXITCODE) { throw 'Could not build the game PB compiler check.' }
    # Roslyn needs the same assembly binding redirects as the game to run its whitelist analyzer.
    Copy-Item -LiteralPath (Join-Path $SpaceEngineersBin64 'SpaceEngineers.exe.config') -Destination "$checker.config" -Force
    & $checker $SpaceEngineersBin64 @packedSources
    if ($LASTEXITCODE) { throw 'Packed scripts failed the Space Engineers programmable-block check.' }
}

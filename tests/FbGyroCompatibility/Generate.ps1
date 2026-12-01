param([string]$WorkshopSource)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../../scripts/BuildPaths.ps1')
$bin=Resolve-EmmaGameBin
if (!$WorkshopSource) {
    $steamapps=[IO.Directory]::GetParent($bin).Parent.Parent.FullName
    $WorkshopSource=Join-Path $steamapps 'workshop/content/244850/2832248541/Data/Scripts/FlipAndBurn/SpeedController.cs'
}
$out=Join-Path $PSScriptRoot 'obj/Stock.generated.cs'
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $out) | Out-Null
if (!(Test-Path -LiteralPath $WorkshopSource -PathType Leaf)) {
    [IO.File]::WriteAllText($out,'')
    Write-Host 'Flip & Burn is absent. Running matcher and authority fixtures without a native mod-body receipt.'
    return
}
$source=[IO.File]::ReadAllText($WorkshopSource)
$start=$source.IndexOf('private Vector3D UpdatePhysicsVelocity()',[StringComparison]::Ordinal)
if ($start -lt 0){throw 'Installed Flip & Burn physics method is unavailable.'}
$opening=$source.IndexOf('{',$start)
$end=$opening+1
$depth=1
while ($depth -gt 0 -and $end -lt $source.Length) {
    if ($source[$end] -eq '{') {$depth++}
    if ($source[$end] -eq '}') {$depth--}
    $end++
}
if ($depth -ne 0){throw 'Could not bound installed physics method.'}
$body=$source.Substring($start,$end-$start)
$prefix=@"
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;
namespace FlipAndBurn {
static class Session { public static class Profiler { public static void Push(ProfileType p){} public static void Pop(){} } }
enum ProfileType { Damping }
class SpeedController {
    public class Settings { public float LargeShipMaxSpeed=300,SmallShipMaxSpeed=300; }
    public class Definitions { public Settings EnvironmentDefinition=new Settings(); }
    static class MyDefinitionManager { public static Definitions Static=new Definitions(); }
    public class GridSize { public MyCubeSize GridSizeEnum=MyCubeSize.Large; }
    public GridSize Grid=new GridSize();
    readonly List<IMyCubeGrid> _connectedGrids=new List<IMyCubeGrid>();
    public void AddGrid(IMyCubeGrid grid) { _connectedGrids.Add(grid); }
    public class SyncVector { public Vector3 Value=new Vector3(500,0,0); }
    public SyncVector Velocity=new SyncVector();
"@
[IO.File]::WriteAllText($out,$prefix+[Environment]::NewLine+$body+[Environment]::NewLine+'}}',[Text.UTF8Encoding]::new($false))
Write-Host "Installed Flip & Burn physics source SHA256 $((Get-FileHash -LiteralPath $WorkshopSource).Hash)"

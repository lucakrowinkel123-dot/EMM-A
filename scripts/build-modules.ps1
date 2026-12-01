#Requires -Version 7.0
[CmdletBinding()]
param([string]$Python = "$env:USERPROFILE\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe", [switch]$NoRestore)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'BuildWorkflow.ps1')
. (Join-Path $PSScriptRoot 'BuildPaths.ps1')
$env:SpaceEngineersBin64 = Resolve-EmmaGameBin
Push-Location $PSScriptRoot
try {
    $roles=Get-Content -LiteralPath 'roles.json' -Raw | ConvertFrom-Json
    $logs=Join-Path (Split-Path -Parent $PSScriptRoot) 'tests\generated\module-build'
    New-Item -ItemType Directory -Path $logs -Force | Out-Null
    foreach($tool in @('ModuleBuilder','PackTransforms','PackedWhitespace')) {
        Invoke-EmmaWorkflowCommand -Step @{name="$tool build";executable='dotnet';arguments=@('build',"tools/$tool",'-c','Release','-v','quiet');restore=$true} -Root $PSScriptRoot -LogDirectory $logs -NoRestore:$NoRestore | Out-Null
    }
    foreach($entry in $roles) {
        Invoke-EmmaWorkflowCommand -Step @{name="$($entry.role) generation";executable='dotnet';arguments=@('tools/ModuleBuilder/bin/Release/net9.0/ModuleBuilder.dll',$PSScriptRoot,$entry.role);generatedDirectories=@('generated')} -Root $PSScriptRoot -LogDirectory $logs | Out-Null
        Invoke-EmmaWorkflowCommand -Step @{name="$($entry.role) packing preparation";executable='python';arguments=@('tools/prepare-module-pack.py',$entry.role);generatedDirectories=@("pack/$($entry.role)")} -Root $PSScriptRoot -LogDirectory $logs -Python $Python | Out-Null
        $project=Join-Path $PSScriptRoot "pack\$($entry.role)\$($entry.role).csproj"
        Invoke-EmmaWorkflowCommand -Step @{name=$entry.role;executable='dotnet';arguments=@('build',$project,'-c','Release','-v','quiet');restore=$true} -Root $PSScriptRoot -LogDirectory $logs -NoRestore:$NoRestore | Out-Null
        $packed=Join-Path $PSScriptRoot "packed\$($entry.role)\script.cs"
        if(([IO.File]::ReadAllText($packed)).Length -ge 98000) {
            Copy-Item -LiteralPath $packed -Destination (Join-Path $logs "$($entry.role).before-whitespace.cs") -Force
            Invoke-EmmaWorkflowCommand -Step @{name="$($entry.role) verified whitespace";executable='dotnet';arguments=@('tools/PackedWhitespace/bin/Release/net9.0/PackedWhitespace.dll',$packed,$packed,(Join-Path $logs "$($entry.role).whitespace.json"))} -Root $PSScriptRoot -LogDirectory $logs | Out-Null
        }
    }
    $utf8=New-Object Text.UTF8Encoding($false,$true)
    $version=[IO.File]::ReadAllText((Join-Path $PSScriptRoot '../VERSION')).Trim()
    $counts=@()
    foreach($entry in $roles) {
        $packed=Join-Path $PSScriptRoot "packed\$($entry.role)\script.cs"
        $text=[IO.File]::ReadAllText($packed,$utf8)
        $header="// EMM-A $version $($entry.role)`n"
        if (!$text.StartsWith($header,[StringComparison]::Ordinal)) {
            $text=$header+$text
            [IO.File]::WriteAllText($packed,$text,$utf8)
        }
        if($text.Length -ge 100000) {throw "$($entry.role) has $($text.Length) characters; every module must be below 100000."}
        $record = [ordered]@{role=$entry.role;version=$version;file=$entry.file;block=$entry.block;characters=$text.Length;sha256=(Get-FileHash -LiteralPath $packed -Algorithm SHA256).Hash}
        if ($entry.displayName) { $record.displayName = $entry.displayName }
        $counts += [pscustomobject]$record
    }
    # Publish only after every module compiled and passed the same strict cap.
    foreach($entry in $roles) {
        Copy-EmmaFileIfDifferent -Source (Join-Path $PSScriptRoot "packed\$($entry.role)\script.cs") -Destination (Join-Path $PSScriptRoot $entry.file)
    }
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'module-build.json'),($counts|ConvertTo-Json -Depth 5),$utf8)
    $inputs=@(& (Join-Path $PSScriptRoot 'get-module-inputs.ps1'))
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'build-inputs.json'),($inputs|ConvertTo-Json -Depth 5),$utf8)
    $counts | Format-Table role,characters,file -AutoSize
} finally { Pop-Location }

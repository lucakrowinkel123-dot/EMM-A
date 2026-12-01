function Resolve-EmmaGameBin([string]$Override = $env:SpaceEngineersBin64) {
    if ($Override) {
        $roots = @([IO.Path]::GetFullPath($Override))
    } else {
        $libraries = @()
        $steam = (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
        foreach ($client in @($steam, (Join-Path ${env:ProgramFiles(x86)} 'Steam')) | Where-Object {$_}) {
            $libraries += $client
            $vdf = Join-Path $client 'steamapps/libraryfolders.vdf'
            if (Test-Path -LiteralPath $vdf) {
                foreach ($line in [IO.File]::ReadLines($vdf)) {
                    if ($line -match '^\s*"path"\s+"([^"]+)"') { $libraries += $Matches[1].Replace('\\','\') }
                }
            }
        }
        $installed = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 244850' -ErrorAction SilentlyContinue).InstallLocation
        $roots = @(if ($installed) {Join-Path $installed 'Bin64'})
        foreach ($drive in Get-PSDrive -PSProvider FileSystem) { $libraries += Join-Path $drive.Root 'SteamLibrary' }
        $roots += @(foreach ($library in $libraries | Select-Object -Unique) { Join-Path $library 'steamapps/common/SpaceEngineers/Bin64' })
    }
    foreach ($root in $roots) {
        if ((Test-Path -LiteralPath (Join-Path $root 'VRage.Game.dll') -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $root 'Sandbox.Game.dll') -PathType Leaf)) { return [IO.Path]::GetFullPath($root) }
    }
    throw 'Could not find the game assemblies. Set SpaceEngineersBin64 to your Space Engineers Bin64 folder.'
}

function Resolve-EmmaRoslyn([string]$Override = $env:EmmaRoslynCsc) {
    if ($Override) { $path = $Override }
    else {
        $version = (& dotnet --version).Trim()
        $sdk = @(& dotnet --list-sdks | Where-Object { $_.StartsWith($version + ' [') }) | Select-Object -Last 1
        if (!$sdk -or $sdk -notmatch '\[([^\]]+)\]$') { throw "Cannot locate active .NET SDK $version." }
        $path = Join-Path $Matches[1] "$version/Roslyn/bincore/csc.dll"
    }
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Could not find Roslyn compiler: $path" }
    return [IO.Path]::GetFullPath($path)
}

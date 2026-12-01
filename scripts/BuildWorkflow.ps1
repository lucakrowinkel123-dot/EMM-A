#Requires -Version 7.0
# Shared by the complete offline gate and the focused preflight. No test result is cached.
$script:EmmaWorkflowHelper = $PSCommandPath
function Copy-EmmaFileIfDifferent {
    param([string]$Source,[string]$Destination)
    if ((Test-Path -LiteralPath $Destination -PathType Leaf) -and (Get-FileHash -LiteralPath $Source).Hash -eq (Get-FileHash -LiteralPath $Destination).Hash) { return }
    Copy-Item -LiteralPath $Source -Destination $Destination -Force
}
function Assert-EmmaFullTestEnvironment {
    foreach ($name in @('EMMA_SPEED_ONLY','EMMA_DOCK_ONLY','EMMA_AUDIT41_ONLY','EMMA_AUDIT40_ONLY','EMMA_UNLOAD57_ONLY','EMMA_ARRIVAL58_ONLY','EMMA_FLEET61_ONLY','EMMA_FALLBACK61_ONLY','EMMA_DIRECT_HAUL_ONLY')) {
        if ([Environment]::GetEnvironmentVariable($name)) {
            throw "Full offline checks require $name to be unset. Selective test runs cannot certify a release."
        }
    }
}

function Invoke-EmmaWorkflowCommand {
    param([Parameter(Mandatory)]$Step, [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$LogDirectory, [switch]$NoRestore,
        [string]$Python = "$env:USERPROFILE/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe")
    $ErrorActionPreference = 'Stop'
    New-Item -ItemType Directory -Path $LogDirectory -Force | Out-Null
    $log = Join-Path $LogDirectory (($Step.name -replace '[^a-zA-Z0-9_.-]','_') + '.log')
    # Always regenerate from current source. Preserve timestamps only after byte-equivalence
    # is established, allowing MSBuild to reuse a valid unchanged compilation normally.
    $before = @{}
    foreach ($directory in @($Step.generatedDirectories)) {
        if (!$directory) { continue }
        $path = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($directory)) { $directory } else { Join-Path $Root $directory }))
        if (!(Test-Path -LiteralPath $path -PathType Container)) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $path -File) {
            if ($file.Extension -in @('.cs','.csproj','.ini','.json')) {
                $before[$file.FullName] = @{hash=(Get-FileHash -LiteralPath $file.FullName).Hash;time=$file.LastWriteTimeUtc}
            }
        }
    }
    $arguments = @($Step.arguments)
    $executable = $Step.executable
    if ($executable -eq 'powershell') {
        $executable = (Get-Process -Id $PID).Path
        $arguments = @('-NoLogo','-NoProfile','-NonInteractive','-File') + $arguments
    } elseif ($executable -eq 'python') { $executable = $Python }
    if ($NoRestore -and $Step.restore) { $arguments += '--no-restore' }
    if ($NoRestore -and $Step.forwardNoRestore) { $arguments += '-NoRestore' }
    if ($Step.applicationArguments) { $arguments += @('--') + @($Step.applicationArguments | ForEach-Object { if ($_ -eq '$PSScriptRoot') { $Root } else { $_ } }) }
    $info = [Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $executable
    $info.WorkingDirectory = $Root
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $info.RedirectStandardError = $true
    foreach ($argument in $arguments) { $info.ArgumentList.Add([string]$argument) }
    Write-Host ("START {0}" -f $Step.name)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::new(); $process.StartInfo = $info
    try {
        if (!$process.Start()) { throw "Could not start $($Step.name)" }
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $text = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
        $exitCode = $process.ExitCode
    } finally { $watch.Stop(); $process.Dispose() }
    [IO.File]::WriteAllText($log, $text, [Text.UTF8Encoding]::new($false))
    if ($text.Trim().Length) { Write-Host $text.TrimEnd() }
    if ($exitCode -ne 0) { throw "$($Step.name) failed (exit $exitCode). Log: $log" }
    foreach ($path in $before.Keys) {
        if ((Test-Path -LiteralPath $path -PathType Leaf) -and (Get-FileHash -LiteralPath $path).Hash -eq $before[$path].hash) {
            [IO.File]::SetLastWriteTimeUtc($path, $before[$path].time)
        }
    }
    $summary = @($text -split '\r?\n' | Where-Object { $_ -match '(?i)\b(PASS|passed|checks|tests|assertions)\b' })
    Write-Host ("PASS {0} ({1:N2}s)" -f $Step.name, $watch.Elapsed.TotalSeconds)
    [pscustomobject]@{name=$Step.name;seconds=[Math]::Round($watch.Elapsed.TotalSeconds,3);summary=$summary;output=$text;log=$log}
}

function Invoke-EmmaWorkflowBatch {
    param([Parameter(Mandatory)][array]$Pipelines, [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$LogDirectory, [ValidateRange(1,4)][int]$Workers=2, [switch]$NoRestore,
        [string]$Python = "$env:USERPROFILE/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe")
    $ErrorActionPreference='Stop'
    $jobs = [Collections.Generic.List[object]]::new()
    $next=0; $failure=$null
    try {
        while ($next -lt $Pipelines.Count -or $jobs.Count -gt 0) {
            while (!$failure -and $next -lt $Pipelines.Count -and $jobs.Count -lt $Workers) {
                $pipeline=$Pipelines[$next++]
                $job=Start-ThreadJob -ArgumentList @($script:EmmaWorkflowHelper,$pipeline,$Root,$LogDirectory,([bool]$NoRestore),$Python) -ScriptBlock {
                    param($helper,$pipeline,$root,$logs,$noRestore,$python)
                    . $helper
                    try {
                        $results=@(foreach($command in $pipeline.commands) {
                            Invoke-EmmaWorkflowCommand -Step $command -Root $root -LogDirectory $logs -NoRestore:$noRestore -Python $python
                        })
                        [pscustomobject]@{name=$pipeline.name;success=$true;commands=$results}
                    } catch { [pscustomobject]@{name=$pipeline.name;success=$false;error=$_.Exception.Message} }
                }
                $jobs.Add($job)
            }
            if ($jobs.Count -eq 0) { break }
            $completed=@($jobs | Where-Object State -in @('Completed','Failed','Stopped'))
            if ($completed.Count -eq 0) { Wait-Job -Job $jobs.ToArray() -Any -Timeout 1 | Out-Null; continue }
            foreach ($job in $completed) {
                $result=Receive-Job -Job $job -ErrorAction Continue
                if ($job.State -ne 'Completed' -or !$result.success) {
                    $failure=if($result.error){$result.error}else{"Workflow worker failed: $($job.JobStateInfo.Reason)"}
                } else { $result }
                Remove-Job -Job $job
                [void]$jobs.Remove($job)
            }
        }
        if ($failure) { throw $failure }
    } finally {
        # Drain running native commands before returning a failure; never leave a compiler
        # writing outputs after the caller believes the gate has finished.
        foreach($job in $jobs) { Wait-Job -Job $job | Out-Null; Receive-Job -Job $job -ErrorAction SilentlyContinue | Out-Null; Remove-Job -Job $job }
    }
}

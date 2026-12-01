param([string]$OutputPath = (Join-Path $PSScriptRoot 'EMM-A Station Ledger.txt'))
$ErrorActionPreference = 'Stop'
$station = Join-Path $PSScriptRoot 'station'
$body = (Get-Content -Raw (Join-Path $station 'EntryPoints.cs')) + "`n" +
    ((Get-Content -Raw (Join-Path $station 'Accounting.cs')) -replace '(?m)^using [^\r\n]+;\r?\n','')
$body = $body.Replace('CultureInfo.', 'System.Globalization.CultureInfo.').Replace('NumberStyles.', 'System.Globalization.NumberStyles.')
[IO.File]::WriteAllText($OutputPath, $body, [Text.UTF8Encoding]::new($false))

<#
.SYNOPSIS
  Runs VMap selftest scenarios against fresh copies of the frozen fixtures and prints
  one line per run. Exit code 0 only when every run passed.

.EXAMPLE
  tools\Run-Selftests.ps1                 # every scenario
  tools\Run-Selftests.ps1 -Only m4-areas  # one scenario
  tools\Run-Selftests.ps1 -Published      # the same runs against publish\VMap.exe
#>
[CmdletBinding()]
param(
    [string[]]$Only = @(),
    [string]$Configuration = 'Debug',
    [switch]$Published
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$exe = if ($Published) { Join-Path $repo 'publish\VMap.exe' } else { Join-Path $repo "src\VMap\bin\$Configuration\net10.0-windows\VMap.exe" }
if (-not (Test-Path -LiteralPath $exe)) { throw "Build first: $exe not found." }

# scenario, fixture (or '' for none), extra arguments
$runs = @(
    @('m0-map', '', @()),
    @('m0-map', '', @('--basemap', 'osm')),
    @('m2-view', 'TH', @()),
    @('m2-view', 'CH', @()),
    @('m3-edit', 'TH', @()),
    @('m3-edit', 'TH', @('--culture', 'de-DE')),
    @('m4-areas', 'CH', @()),
    @('m5-paths', 'BOE', @()),
    @('m5-paths', 'CH', @()),
    @('m6-images', 'TH', @()),
    @('m7-csv', 'TH', @()),
    @('m8-export', 'CH', @()),
    @('m8-export', 'BOE', @()),
    @('m9-snip', 'CH', @()),
    @('m10-search', 'TH', @()),
    @('m11-prompt', '', @()),
    @('m12-basemap', '', @()),
    @('m12-fallback', '', @('--block-host', 'tiles.openfreemap.org')),
    @('m12-fallback', '', @('--block-host', 'tiles.openfreemap.org/planet/')),
    @('m12-cycle', '', @()),
    @('m13-live', 'CH', @())
)

$failed = 0
foreach ($r in $runs) {
    $scenario, $fixture, $extra = $r
    if ($Only.Count -gt 0 -and $Only -notcontains $scenario) { continue }
    $tag = ($scenario, $fixture, ($extra -join '')) -join '-' -replace '[^A-Za-z0-9-]', ''
    if ($Published) { $tag = "pub-$tag" }
    $out = Join-Path $repo ".sandbox\selftest\run-$tag"
    if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
    $cmd = @('--selftest', $scenario, '--out', $out) + $extra
    if ($fixture) {
        $xlsx = & (Join-Path $PSScriptRoot 'New-VMapSandbox.ps1') -Fixture $fixture -Name "run-$tag"
        $cmd += @('--project', $xlsx)
    }
    $p = Start-Process -FilePath $exe -ArgumentList $cmd -Wait -PassThru
    $report = Join-Path $out 'report.json'
    $line = "{0,-28} exit {1}" -f $tag, $p.ExitCode
    if (Test-Path -LiteralPath $report) {
        $j = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
        $pass = @($j.Checks | Where-Object { $_.Pass }).Count
        $line += "  {0} {1}/{2}" -f $j.Result, $pass, @($j.Checks).Count
        foreach ($c in @($j.Checks | Where-Object { -not $_.Pass })) { $line += "`n    FAIL $($c.Name) | $($c.Detail)" }
    }
    if ($p.ExitCode -ne 0) { $failed++ }
    Write-Output $line
}
if ($failed -gt 0) { Write-Output "$failed run(s) failed."; exit 1 }
Write-Output 'All runs passed.'

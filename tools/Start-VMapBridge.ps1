<# .SYNOPSIS
Starts the locally built VMap with its direct application bridge enabled.
The app opens visibly. No project is opened unless -Project is supplied.+#>
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9-]{1,64}$')][string]$Endpoint = 'desktop',
    [string]$Project
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $repo 'src\VMap\bin\Debug\net10.0-windows\VMap.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'Build VMap.slnx first: dotnet build VMap.slnx' }
$launchArgs = @('--bridge', $Endpoint)
if ($Project) {
    $resolved = (Resolve-Path -LiteralPath $Project).Path
    if ($resolved.Contains('"')) { throw 'Invalid project path.' }
    $launchArgs += @('--project', ('"' + $resolved + '"'))
}
# This is the interactive application requested by the user, so its window is visible.
Start-Process -FilePath $exe -ArgumentList $launchArgs -WorkingDirectory $repo

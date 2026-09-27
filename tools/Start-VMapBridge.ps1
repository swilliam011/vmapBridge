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
# WebView2 can outlive a closed VMap and hold its profile, making the next map
# initialization hang or fail with 0x800700AA. Only recover our own orphaned
# browser processes, never a browser belonging to a running VMap or another app.
if (-not (Get-Process -Name VMap -ErrorAction SilentlyContinue)) {
    $processes = @(Get-CimInstance Win32_Process)
    $profile = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'VMap\WebView2'
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $orphans = @($processes | Where-Object {
        $_.Name -eq 'msedgewebview2.exe' -and
        $_.CommandLine -like '*--webview-exe-name=VMap.exe*' -and
        $_.CommandLine -like ('*' + $profile + '*') -and
        $_.CommandLine -notlike '*--type=*'
    })
    foreach ($browser in $orphans) {
        $owner = Invoke-CimMethod -InputObject $browser -MethodName GetOwner
        if (($owner.Domain + '\' + $owner.User) -ne $identity) { continue }
        if (Get-Process -Name VMap -ErrorAction SilentlyContinue) { break }
        $browserIds = @($browser.ProcessId)
        do {
            $before = $browserIds.Count
            $browserIds += @($processes | Where-Object {
                $_.Name -eq 'msedgewebview2.exe' -and
                $browserIds -contains $_.ParentProcessId -and $browserIds -notcontains $_.ProcessId
            } | Select-Object -ExpandProperty ProcessId)
        } while ($browserIds.Count -gt $before)
        foreach ($browserId in $browserIds) {
            $stale = Get-Process -Id $browserId -ErrorAction SilentlyContinue
            if ($stale -and $stale.ProcessName -eq 'msedgewebview2') {
                Stop-Process -InputObject $stale -ErrorAction Stop
                if (-not $stale.WaitForExit(15000)) {
                    throw 'The previous VMap browser is still closing. Wait briefly, then launch VMap Bridge again.'
                }
            }
        }
    }
}
$launchArgs = @('--bridge', $Endpoint)
if ($Project) {
    $resolved = (Resolve-Path -LiteralPath $Project).Path
    if ($resolved.Contains('"')) { throw 'Invalid project path.' }
    $launchArgs += @('--project', ('"' + $resolved + '"'))
}
# This is the interactive application requested by the user, so its window is visible.
Start-Process -FilePath $exe -ArgumentList $launchArgs -WorkingDirectory $repo

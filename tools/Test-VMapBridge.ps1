<# .SYNOPSIS
Read-only smoke test of the actual stdio MCP process and running VMap application.
#>
[CmdletBinding()]
param([ValidatePattern('^[A-Za-z0-9-]{1,64}$')][string]$Endpoint = 'desktop')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$start = [Diagnostics.ProcessStartInfo]::new((Join-Path $repo 'src\VMap.Mcp\bin\Debug\net10.0-windows\VMap.Mcp.exe'))
$start.ArgumentList.Add('--endpoint')
$start.ArgumentList.Add($Endpoint)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardInput = $true
$start.RedirectStandardOutput = $true
$client = [Diagnostics.Process]::Start($start)
try {
    function Invoke-Rpc([int]$Id, [string]$Method, [hashtable]$Parameters) {
        $request = @{ jsonrpc = '2.0'; id = $Id; method = $Method; params = $Parameters } | ConvertTo-Json -Depth 20 -Compress
        $client.StandardInput.WriteLine($request)
        $client.StandardInput.Flush()
        $read = $client.StandardOutput.ReadLineAsync()
        if (-not $read.Wait(35000)) { throw 'MCP response timed out.' }
        if ($null -eq $read.Result) { throw 'MCP process exited.' }
        $read.Result | ConvertFrom-Json
    }
    $null = Invoke-Rpc 1 'initialize' @{ protocolVersion = '2025-11-25'; capabilities = @{}; clientInfo = @{ name = 'vmap-smoke'; version = '1' } }
    $reply = Invoke-Rpc 2 'tools/call' @{ name = 'vmap_state'; arguments = @{} }
    $state = $reply.result.structuredContent
    $state | ConvertTo-Json -Depth 15
    if (-not $state.ok) { throw "VMap connection failed: $($state.message)" }
} finally {
    $client.StandardInput.Close()
    if (-not $client.WaitForExit(2000)) { $client.Kill() }
    $client.Dispose()
}

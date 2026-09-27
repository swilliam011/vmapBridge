<# .SYNOPSIS
Registers the built local stdio MCP connector with Codex. Does not launch VMap.
#>
[CmdletBinding()]
param([ValidatePattern('^[A-Za-z0-9-]{1,64}$')][string]$Endpoint = 'desktop', [string]$Name = 'vmap')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $repo 'src\VMap.Mcp\bin\Debug\net10.0-windows\VMap.Mcp.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'Build VMap.slnx first: dotnet build VMap.slnx' }
# Refuse to silently replace an entry the user already configured.
& codex mcp get $Name 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) { throw "MCP entry '$Name' already exists. Inspect it with codex mcp get $Name." }
& codex mcp add $Name -- $exe --endpoint $Endpoint
if ($LASTEXITCODE -ne 0) { throw 'Codex MCP registration failed.' }
Write-Output 'Registered. Restart the MCP server in Codex settings, or restart Codex and open a new chat to load its tools.'

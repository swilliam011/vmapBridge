<#
.SYNOPSIS
  Builds VMap test projects in the NEW layout (X.xlsx + X_data\) under VMap\.sandbox.

.DESCRIPTION
  Read-only on its sources. Three modes:
    -Xlsx <old project xlsx> -Name <n> [-Freeze] [-Golden <docx>]
        Converts an old videoMap project: copies the xlsx and the old store's
        images\<key>\ folder (areas.json, paths.json, lookedat.txt -> X_data\,
        PNGs -> X_data\images\). With -Freeze it goes to .sandbox\fixtures\<n>
        and a manifest.json of SHA-256 hashes is written; -Golden copies an
        exported .docx alongside as the reference output.
    -Fixture <n> -Name <run>
        Fresh working copy of a frozen fixture at .sandbox\<run> (selftests
        mutate these, never the fixture).
    -Xlsx <path> -KeyOnly
        Prints videoMap's old project key: uppercase hex of the first 4 bytes of
        SHA-256 over the UTF-8 path string exactly as given (cs:2176).
#>
[CmdletBinding()]
param(
    [string]$Xlsx,
    [string]$Name,
    [string]$Fixture,
    [switch]$Freeze,
    [string[]]$Golden = @(),
    [switch]$KeyOnly,
    [string]$OldImagesRoot = 'C:\Users\swill\source\repos\videoMap\videoMap\bin\Debug\net8.0-windows\images'
)
$ErrorActionPreference = 'Stop'

function Get-OldKey([string]$Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $h = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($Path)) } finally { $sha.Dispose() }
    return (($h[0..3] | ForEach-Object { $_.ToString('X2') }) -join '')
}

if ($KeyOnly) { Get-OldKey $Xlsx; return }

$repo = Split-Path $PSScriptRoot -Parent
$sandbox = Join-Path $repo '.sandbox'

function Reset-Dir([string]$Dir) {
    # Only ever clears folders inside VMap\.sandbox.
    $full = [System.IO.Path]::GetFullPath($Dir)
    if (-not $full.StartsWith([System.IO.Path]::GetFullPath($sandbox) + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clear $full (outside .sandbox)."
    }
    if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Recurse -Force }
    New-Item -ItemType Directory -Path $full -Force | Out-Null
    return $full
}

if ($Fixture) {
    if (-not $Name) { throw '-Name is required with -Fixture.' }
    $src = Join-Path $sandbox "fixtures\$Fixture"
    if (-not (Test-Path -LiteralPath $src)) { throw "No frozen fixture '$Fixture' at $src." }
    $dest = Reset-Dir (Join-Path $sandbox $Name)
    Get-ChildItem -LiteralPath $src -Force | Where-Object { $_.Name -ne 'manifest.json' } |
        Copy-Item -Destination $dest -Recurse -Force
    $x = Get-ChildItem -LiteralPath $dest -Filter *.xlsx | Select-Object -First 1
    Write-Output $x.FullName
    return
}

if (-not $Xlsx -or -not $Name) { throw 'Use -Xlsx <path> -Name <n> [-Freeze], -Fixture <n> -Name <run>, or -Xlsx <path> -KeyOnly.' }
if (-not (Test-Path -LiteralPath $Xlsx)) { throw "No such xlsx: $Xlsx" }

$dest = if ($Freeze) { Reset-Dir (Join-Path $sandbox "fixtures\$Name") } else { Reset-Dir (Join-Path $sandbox $Name) }
$leaf = Split-Path $Xlsx -Leaf
$base = [System.IO.Path]::GetFileNameWithoutExtension($leaf)
Copy-Item -LiteralPath $Xlsx -Destination (Join-Path $dest $leaf)

$data = Join-Path $dest ($base + '_data')
$images = Join-Path $data 'images'
New-Item -ItemType Directory -Path $images -Force | Out-Null

$key = Get-OldKey $Xlsx
$old = Join-Path $OldImagesRoot $key
$pngs = 0
if (Test-Path -LiteralPath $old) {
    foreach ($f in 'areas.json', 'paths.json', 'lookedat.txt') {
        $p = Join-Path $old $f
        if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination (Join-Path $data $f) }
    }
    Get-ChildItem -LiteralPath $old -Filter *.png -File | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $images $_.Name)
        $pngs++
    }
}

foreach ($g in $Golden) {
    if (-not (Test-Path -LiteralPath $g)) { throw "No such golden docx: $g" }
    $gd = Join-Path $dest 'golden'
    New-Item -ItemType Directory -Path $gd -Force | Out-Null
    Copy-Item -LiteralPath $g -Destination (Join-Path $gd (Split-Path $g -Leaf))
}

if ($Freeze) {
    $files = Get-ChildItem -LiteralPath $dest -Recurse -File | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            path   = $_.FullName.Substring($dest.Length + 1)
            bytes  = $_.Length
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        }
    }
    $manifest = [ordered]@{
        fixture   = $Name
        source    = $Xlsx
        oldKey    = $key
        frozen    = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
        files     = @($files)
    }
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $dest 'manifest.json') -Encoding utf8
}

Write-Output ("{0}: {1} (old key {2}, {3} PNGs, data folder {4})" -f $Name, (Join-Path $dest $leaf), $key, $pngs, ($(if (Test-Path -LiteralPath $old) { 'found' } else { 'none' })))

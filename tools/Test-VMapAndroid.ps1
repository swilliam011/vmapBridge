param([string]$JavaHome = 'C:\Users\swill\Downloads\claudeSession\android-tools\jdk\jdk-17.0.20+8')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
Push-Location $repo
try { node android/tests/colours.test.cjs; if ($LASTEXITCODE -ne 0) { throw 'Desktop colour parity failed.' } } finally { Pop-Location }
$out = Join-Path $repo '.sandbox\mobile-tests'
$classes = Join-Path $out 'classes'
New-Item -ItemType Directory -Force $classes | Out-Null
& (Join-Path $JavaHome 'bin\javac.exe') -d $classes (Join-Path $repo 'android\app\src\main\java\uk\vmap\companion\WorkbookReader.java') (Join-Path $repo 'android\tests\WorkbookReaderTest.java')
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
& (Join-Path $JavaHome 'bin\java.exe') -cp $classes uk.vmap.companion.WorkbookReaderTest $out
if ($LASTEXITCODE -ne 0) { throw 'Workbook tests failed.' }
dotnet build (Join-Path $repo 'src\VMap.MobileExport') -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Exporter build failed.' }
$exporter = Join-Path $repo 'src\VMap.MobileExport\bin\Release\net10.0\VMap.MobileExport.exe'
$source = Join-Path $out 'Phone Test.xlsx'
$paths = Join-Path $out 'Phone Test_data\paths.json'
$sourceHash = (Get-FileHash -LiteralPath $source).Hash
$pathsHash = (Get-FileHash -LiteralPath $paths).Hash
$destination = Join-Path $out ('Mobile-' + [Guid]::NewGuid().ToString('N') + '.xlsx')
& $exporter $source $destination
if ($LASTEXITCODE -ne 0) { throw 'Mobile export failed.' }
& (Join-Path $JavaHome 'bin\java.exe') -cp $classes uk.vmap.companion.WorkbookReaderTest --read $destination 1 1 sample
if ($LASTEXITCODE -ne 0) { throw 'Mobile round-trip failed.' }
& $exporter $source $destination
if ($LASTEXITCODE -ne 1) { throw 'Exporter did not refuse overwrite.' }
if ((Get-FileHash -LiteralPath $source).Hash -ne $sourceHash -or (Get-FileHash -LiteralPath $paths).Hash -ne $pathsHash) { throw 'Source data changed.' }
Write-Output 'PASS overwrite refused and both source files unchanged'
$global:LASTEXITCODE = 0

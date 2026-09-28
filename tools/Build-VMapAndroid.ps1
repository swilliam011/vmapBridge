param(
    [string]$AndroidTools = 'C:\Users\swill\Downloads\claudeSession\android-tools',
    [string]$SigningDirectory,
    [string]$RotateFromKeystore,
    [switch]$SkipLint
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$android = Join-Path $repo 'android'
$env:JAVA_HOME = Join-Path $AndroidTools 'jdk\jdk-17.0.20+8'
$sdk = Join-Path $AndroidTools 'sdk'
$gradle = Join-Path $AndroidTools 'gradle-8.7\bin\gradle.bat'
if (!$SigningDirectory) { $SigningDirectory = Join-Path $repo '.sandbox\mobile\signing' }
New-Item -ItemType Directory -Force $SigningDirectory | Out-Null
$key = Join-Path $SigningDirectory 'vmap-release.jks'
$passwordFile = Join-Path $SigningDirectory 'password.txt'
if (!(Test-Path -LiteralPath $key)) {
    if (Test-Path -LiteralPath $passwordFile) { throw 'Signing password exists without its key. Restore the original key before continuing.' }
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $rng.GetBytes($bytes)
    $rng.Dispose()
    [IO.File]::WriteAllText($passwordFile, [Convert]::ToBase64String($bytes))
    & (Join-Path $env:JAVA_HOME 'bin\keytool.exe') -genkeypair -keystore $key -storepass:file $passwordFile -keypass:file $passwordFile -alias vmap -keyalg RSA -keysize 3072 -validity 10000 -dname 'CN=VMap Companion'
    if ($LASTEXITCODE -ne 0) { throw 'Signing key creation failed.' }
}
if (!(Test-Path -LiteralPath $passwordFile)) { throw 'Signing password file is missing.' }
[IO.File]::WriteAllText((Join-Path $android 'local.properties'), 'sdk.dir=' + $sdk.Replace('\','/'))
Push-Location $android
try {
    $tasks = @(':app:assembleRelease')
    if (!$SkipLint) { $tasks += ':app:lintRelease' }
    & $gradle --no-daemon @tasks
    if ($LASTEXITCODE -ne 0) { throw 'Android build failed.' }
} finally { Pop-Location }
$output = Join-Path $repo 'publish\VMapAndroid'
New-Item -ItemType Directory -Force $output | Out-Null
$apk = Join-Path $output 'VMap-1.0.apk'
$signer = Join-Path $sdk 'build-tools\34.0.0\apksigner.bat'
$lineage = Join-Path $SigningDirectory 'lineage.bin'
$oldKey = Join-Path $SigningDirectory 'initial-test.keystore'
if ($RotateFromKeystore -and !(Test-Path -LiteralPath $lineage)) {
    Copy-Item -LiteralPath $RotateFromKeystore -Destination $oldKey
    & $signer rotate --out $lineage --old-signer --ks $oldKey --ks-pass pass:android --new-signer --ks $key --ks-key-alias vmap --ks-pass "file:$passwordFile"
    if ($LASTEXITCODE -ne 0) { throw 'Signing certificate rotation failed.' }
}
$signArgs = @('sign')
if (Test-Path -LiteralPath $lineage) { $signArgs += @('--lineage', $lineage, '--rotation-min-sdk-version', '28', '--ks', $oldKey, '--ks-pass', 'pass:android', '--next-signer') }
$signArgs += @('--ks', $key, '--ks-key-alias', 'vmap', '--ks-pass', "file:$passwordFile", '--out', $apk, (Join-Path $android 'app\build\outputs\apk\release\app-release-unsigned.apk'))
& $signer @signArgs
if ($LASTEXITCODE -ne 0) { throw 'APK signing failed.' }
& $signer verify --verbose $apk
if ($LASTEXITCODE -ne 0) { throw 'APK signature verification failed.' }
Get-FileHash -Algorithm SHA256 -LiteralPath $apk | Format-List

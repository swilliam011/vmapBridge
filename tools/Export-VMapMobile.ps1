param([string]$Source, [string]$Destination)
$ErrorActionPreference = 'Stop'
if (!$Source) {
    Add-Type -AssemblyName System.Windows.Forms
    $open = New-Object System.Windows.Forms.OpenFileDialog
    $open.Filter = 'VMap workbook (*.xlsx)|*.xlsx'
    if ($open.ShowDialog() -ne 'OK') { exit }
    $Source = $open.FileName
}
if (!$Destination) {
    Add-Type -AssemblyName System.Windows.Forms
    $save = New-Object System.Windows.Forms.SaveFileDialog
    $save.Filter = 'Mobile workbook (*.xlsx)|*.xlsx'
    $save.FileName = [IO.Path]::GetFileNameWithoutExtension($Source) + '-mobile.xlsx'
    if ($save.ShowDialog() -ne 'OK') { exit }
    $Destination = $save.FileName
}
$exporter = Join-Path $PSScriptRoot '..\src\VMap.MobileExport\bin\Release\net10.0\VMap.MobileExport.exe'
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Exporter\VMap.MobileExport.exe')) { $exporter = Join-Path $PSScriptRoot 'Exporter\VMap.MobileExport.exe' }
if (!(Test-Path -LiteralPath $exporter)) { throw 'Build VMap.MobileExport in Release first.' }
& $exporter $Source $Destination
if ($LASTEXITCODE -ne 0) { throw 'Mobile export failed. See the error above.' }

param(
    [string]$RevitVersion = '2025'
)

$dest = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$RevitVersion"
foreach ($name in 'BeamRebarBasic.addin', 'BeamRebarBasic.dll') {
    $p = Join-Path $dest $name
    if (Test-Path $p) {
        Remove-Item $p -Force
        Write-Host "Da xoa: $p"
    }
}
$settings = Join-Path $env:APPDATA 'BeamRebarBasic'
if (Test-Path $settings) {
    Remove-Item $settings -Recurse -Force
    Write-Host "Da xoa cau hinh: $settings"
}
Write-Host 'Go cai dat xong. Khoi dong lai Revit de ap dung.'

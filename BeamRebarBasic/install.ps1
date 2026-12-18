param(
    [string]$RevitDir = 'E:\revit2025\Revit 2025',
    [string]$RevitVersion = '2025',
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root 'BeamRebarBasic.csproj'

Write-Host "==> Build ($Configuration) ..."
dotnet build $proj -c $Configuration --nologo "-p:RevitDir=$RevitDir"
if ($LASTEXITCODE -ne 0) { throw 'Build that bai.' }

$dll  = Join-Path $root "bin\$Configuration\BeamRebarBasic.dll"
$addin = Join-Path $root 'BeamRebarBasic.addin'
if (-not (Test-Path $dll)) { throw "Khong tim thay $dll" }

$dest = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$RevitVersion"
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item $dll   (Join-Path $dest 'BeamRebarBasic.dll')   -Force
Copy-Item $addin (Join-Path $dest 'BeamRebarBasic.addin') -Force

$size = (Get-Item $dll).Length
Write-Host ("==> Da cai dat vao: {0}" -f $dest)
Write-Host ("    BeamRebarBasic.dll ({0:N0} bytes) + BeamRebarBasic.addin" -f $size)
Write-Host "==> Khoi dong lai Revit de add-in duoc nap. Tab moi: 'Rebar Basic' > nut 'Thep dam'."

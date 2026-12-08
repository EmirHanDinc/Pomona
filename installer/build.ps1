# dist\VMManager-Setup-<surum>.exe dosyasini uretir.
# .NET calisma zamani pakete dahildir; hedef bilgisayara .NET kurmak gerekmez.
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'VMManager\VMManager.csproj'
$publish = Join-Path $root 'dist\publish'

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) { throw 'Inno Setup 6 bulunamadi: winget install JRSoftware.InnoSetup' }

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

# DebugType=None: paket, gelistirme bilgisayarinin klasor yollarini icermesin.
dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=None -o $publish -nologo
if ($LASTEXITCODE -ne 0) { throw 'Yayin derlemesi basarisiz.' }

$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version
& $iscc "/DAppVersion=$version" /Q (Join-Path $PSScriptRoot 'VMManager.iss')
if ($LASTEXITCODE -ne 0) { throw 'Setup derlemesi basarisiz.' }

Get-Item (Join-Path $root "dist\VMManager-Setup-$version.exe") |
    Select-Object FullName, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }

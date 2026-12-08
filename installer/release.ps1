# Yeni surum yayinlar: setup'i derler, etiketi gonderir, GitHub'da surum acar.
# Once: Pomona.csproj icindeki <Version> degerini artirin, CHANGELOG.md'ye
# "## <surum>" basligi ekleyin ve degisiklikleri commit edin.
#   powershell -ExecutionPolicy Bypass -File installer\release.ps1
param([switch]$DryRun)

$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

$version = (([xml](Get-Content 'Pomona\Pomona.csproj')).Project.PropertyGroup.Version | Out-String).Trim()
$tag = "v$version"

# CHANGELOG.md icinden bu surumun bolumu
$notes = @()
$inside = $false
foreach ($line in Get-Content 'CHANGELOG.md' -Encoding UTF8) {
    if ($line -like '## *') { $inside = $line.Trim() -eq "## $version"; continue }
    if ($inside) { $notes += $line }
}
if (-not ($notes -join '').Trim()) { throw "CHANGELOG.md icinde '## $version' bolumu yok." }

if (git status --porcelain) { throw 'Commit edilmemis degisiklik var; once commit edin.' }
git fetch --quiet --tags origin
if (git tag --list $tag) { throw "$tag zaten var; Pomona.csproj icindeki surumu artirin." }

# Ayri cikti klasoru: program acikken de testler derlenebilir.
dotnet run --project 'tests\Pomona.Tests' --artifacts-path (Join-Path $env:TEMP 'pomona-release-tests') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Testler basarisiz; yayinlanmadi.' }

& (Join-Path $PSScriptRoot 'build.ps1') | Out-Host
$setup = Join-Path $root "dist\Pomona-Setup-$version.exe"
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()

$notesFile = Join-Path $root 'dist\release-notes.md'
$body = ($notes -join "`n").Trim() + "`n`nSHA-256 (``Pomona-Setup-$version.exe``):`n``$hash```n"
[IO.File]::WriteAllText($notesFile, $body, (New-Object Text.UTF8Encoding $false))

if ($DryRun) {
    "Deneme: $tag yayinlanmadi. Notlar: $notesFile"
    return
}

git push origin HEAD
if ($LASTEXITCODE -ne 0) { throw 'git push basarisiz.' }

gh release create $tag $setup --target (git rev-parse HEAD) --title "Pomona $version" --notes-file $notesFile
if ($LASTEXITCODE -ne 0) { throw 'Surum olusturulamadi.' }

# Builds everything a release contains into publish/: portable exe, installer, checksums and release notes.
# Usage: ./installer/build-release.ps1 [-Tag v1.2.3]     Needs the .NET 10 SDK and Inno Setup 6.6 or newer.
param([string] $Tag)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$publish = Join-Path $root 'publish'

dotnet publish (Join-Path $root 'src/HordeTray') -c Release -o $publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
$version = (Get-Item "$publish/HordeTray.exe").VersionInfo.ProductVersion -replace '\+.*$', ''
if ($Tag -and $Tag -ne "v$version") { throw "Tag $Tag does not match the exe version $version." }

$changelog = Get-Content (Join-Path $root 'CHANGELOG.md') -Raw
$pattern = '(?ms)^## ' + [regex]::Escape($version) + '\s*$(.*?)(?=^## |\z)'
$section = [regex]::Match($changelog, $pattern)
if (-not $section.Success) { throw "CHANGELOG.md has no section for $version." }

$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe'
& $iscc /Q "/DAppVersion=$version" (Join-Path $PSScriptRoot 'HordeTray.iss')
if ($LASTEXITCODE -ne 0) { throw 'The installer could not be built.' }

$sums = foreach ($file in 'HordeTray-Setup.exe', 'HordeTray.exe') {
    '{0}  {1}' -f (Get-FileHash "$publish/$file" -Algorithm SHA256).Hash.ToLowerInvariant(), $file
}
Set-Content "$publish/SHA256SUMS.txt" $sums -Encoding ascii
Set-Content "$publish/notes.md" $section.Groups[1].Value.Trim() -Encoding utf8
Write-Host "HordeTray $version is ready in $publish"

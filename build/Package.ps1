# Builds the release zip from a Release build of the solution.
# Usage: pwsh build/Package.ps1 [-Configuration Release] [-OutputDirectory dist]
param(
    [string] $Configuration = "Release",
    [string] $OutputDirectory = "dist"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
[xml] $props = Get-Content (Join-Path $root "Directory.Build.props")
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$name = "SN30Pro-Plus-6.02-Fix-v$version"
$staging = Join-Path $root "$OutputDirectory/$name"

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Force $staging | Out-Null

$patcher = Join-Path $root "src/SN30Patcher/bin/$Configuration/net48"
$profileManager = Join-Path $root "src/SN30ProfileManager/bin/$Configuration/net48"
$files = @(
    "$patcher/SN30Patcher.exe", "$patcher/SN30Patcher.exe.config", "$patcher/SN30Patcher.Core.dll", "$patcher/dnlib.dll",
    "$profileManager/SN30ProfileManager.exe", "$profileManager/SN30ProfileManager.exe.config", "$profileManager/SN30ProfileManager.Core.dll",
    "$profileManager/SN30-backup.bat", "$profileManager/SN30-verify.bat", "$profileManager/SN30-restore.bat",
    (Join-Path $root "README.md"), (Join-Path $root "LICENSE")
)
foreach ($file in $files) {
    if (-not (Test-Path $file)) { throw "missing from the build: $file" }
    Copy-Item $file $staging
}

$zip = Join-Path $root "$OutputDirectory/$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$staging/*" -DestinationPath $zip
Write-Output "version=$version"
Write-Output "zip=$zip"

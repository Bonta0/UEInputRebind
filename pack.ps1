#!/usr/bin/env pwsh
# Builds a self-contained, single-file win-x64 release into Out/release/:
# a standalone UEInputRebind.exe (no .NET install needed) zipped with the example
# config and docs. Run locally to produce a release build, or via the CI workflow.
param([string]$Version)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$releaseDir = 'Out/release'
$stageDir = "$releaseDir/UEInputRebind"
$zipPath = "$releaseDir/UEInputRebind-win-x64.zip"

if (Test-Path $releaseDir) { Remove-Item -Recurse -Force $releaseDir }

$publishArgs = @(
    'publish', 'UEInputRebind.csproj',
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-p:DebugType=none'
)
if ($Version) { $publishArgs += "-p:Version=$($Version.TrimStart('v'))" }
dotnet @publishArgs

$publishOut = 'bin/Release/net9.0-windows/win-x64/publish'
New-Item -ItemType Directory -Force $stageDir | Out-Null
Copy-Item "$publishOut/UEInputRebind.exe" $stageDir
Copy-Item 'config.example.json' $stageDir
Copy-Item 'README.md' $stageDir
Copy-Item 'LICENSE' $stageDir

Compress-Archive -Path "$stageDir/*" -DestinationPath $zipPath
Write-Host "Packed $zipPath ($([math]::Round((Get-Item $zipPath).Length / 1MB, 1)) MB)"

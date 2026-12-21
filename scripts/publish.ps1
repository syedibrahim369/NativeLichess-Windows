# Builds a release of NativeLichess and zips it for a GitHub release:
#   artifacts/NativeLichess-<version>-<runtime>.zip
# The app is self-contained (no .NET or Windows App SDK install needed): unzip and run NativeLichess.exe.
#
#   ./scripts/publish.ps1                    # win-x64, runs the tests first
#   ./scripts/publish.ps1 -Runtime win-arm64
#   ./scripts/publish.ps1 -SkipTests
#
# Stockfish is bundled when engine/stockfish.exe exists (get it with scripts/get-stockfish.ps1). That
# build is x64; on Windows on Arm it runs under emulation.
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\NativeLichess.App\NativeLichess.App.csproj'
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $project" }

$artifacts = Join-Path $root 'artifacts'
$out = Join-Path $artifacts "publish\$Runtime"
$zip = Join-Path $artifacts "NativeLichess-$version-$Runtime.zip"

if (-not $SkipTests) {
    Write-Host 'Running tests...'
    dotnet test (Join-Path $root 'tests\NativeLichess.Chess.Tests') -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed; nothing was published.' }
}

if (-not (Test-Path (Join-Path $root 'engine\stockfish.exe'))) {
    Write-Warning 'engine\stockfish.exe is missing: this build will have no Game Review or offline play. Run scripts\get-stockfish.ps1 first to include it.'
}

Write-Host "Publishing $version for $Runtime..."
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish $project -c Release -r $Runtime --self-contained -o $out --nologo -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

if (-not (Test-Path (Join-Path $out 'NativeLichess.exe'))) { throw "NativeLichess.exe isn't in $out" }
# Without its .pri the app can't load its windows and closes at startup.
if (-not (Test-Path (Join-Path $out 'NativeLichess.pri'))) { throw "NativeLichess.pri isn't in ${out}: the app wouldn't start." }

Write-Host "Zipping to $zip..."
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal

$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host ''
Write-Host "Done: $zip ($size MB)"
Write-Host "SHA-256: $hash"
Write-Host "To release it: create a GitHub release tagged v$version and attach the zip. The app's update check looks for that tag."

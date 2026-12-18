# Downloads the official Stockfish 19 build for Windows x64 into engine/stockfish.exe.
# The checksum is GitHub's SHA-256 digest for the release asset.
$ErrorActionPreference = 'Stop'

$url = 'https://github.com/official-stockfish/Stockfish/releases/download/sf_19/stockfish-windows-x86-64-universal.zip'
$sha256 = '3c8bf1f9ea66a09350a40df4f632288285ac206d99f33ab5842c408fc30b48a7'

$root = Split-Path $PSScriptRoot -Parent
$engine = Join-Path $root 'engine'
$temp = Join-Path ([IO.Path]::GetTempPath()) "stockfish-$([guid]::NewGuid())"
New-Item -ItemType Directory -Force $temp | Out-Null
try {
    $zip = Join-Path $temp 'stockfish.zip'
    Write-Host "Downloading $url"
    Invoke-WebRequest $url -OutFile $zip -UseBasicParsing
    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $sha256) { throw "Checksum mismatch: expected $sha256, got $hash" }

    Expand-Archive $zip (Join-Path $temp 'x')
    $dir = Join-Path $temp 'x\stockfish'
    New-Item -ItemType Directory -Force $engine | Out-Null
    Copy-Item (Join-Path $dir 'stockfish-windows-x86-64-universal.exe') (Join-Path $engine 'stockfish.exe') -Force
    Copy-Item (Join-Path $dir 'AUTHORS') (Join-Path $engine 'AUTHORS.txt') -Force
    Copy-Item (Join-Path $dir 'Copying.txt') (Join-Path $engine 'Copying.txt') -Force
    Write-Host "Stockfish is in $engine"
}
finally {
    Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
}

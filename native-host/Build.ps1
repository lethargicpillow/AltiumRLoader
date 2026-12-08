param([string]$AltiumSystem = 'C:\Program Files\Altium\AD24\System')
$ErrorActionPreference = 'Stop'
$AltiumSystem = (Resolve-Path -LiteralPath $AltiumSystem).Path
$repo = Split-Path $PSScriptRoot -Parent
$out = Join-Path $PSScriptRoot 'build'
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
$workers = Join-Path $out 'AltiumRLoader.Workers'
New-Item -ItemType Directory -Path $workers -Force | Out-Null
Push-Location $repo
try {
    & cargo test --workspace
    if ($LASTEXITCODE -ne 0) { throw 'Rust tests failed.' }
    & cargo build --release --workspace
    if ($LASTEXITCODE -ne 0) { throw 'Rust build failed.' }
    Copy-Item -LiteralPath (Join-Path $repo 'target\release\altiumrloader-core.exe') -Destination $workers
    & dotnet publish (Join-Path $repo 'browser-probe\BrowserProbe.csproj') -c Release -r win-x64 --self-contained false -o (Join-Path $workers 'browser') --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Browser publish failed.' }
    & dotnet build (Join-Path $PSScriptRoot 'src\AltiumRLoader.Native.csproj') -c Release -o (Join-Path $out 'host') "-p:AltiumSystem=$AltiumSystem" --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Host build failed.' }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AltiumRLoader.ins') -Destination $out
    foreach ($file in @('host\AltiumRLoader.Native.dll','AltiumRLoader.ins','AltiumRLoader.Workers\altiumrloader-core.exe','AltiumRLoader.Workers\browser\BrowserProbe.exe')) {
        if (!(Test-Path -LiteralPath (Join-Path $out $file) -PathType Leaf)) { throw "Missing $file" }
    }
    Write-Host "Build ready: $out. Not installed or runtime-tested."
} finally { Pop-Location }

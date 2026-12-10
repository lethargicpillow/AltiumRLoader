param([string]$AltiumSystem = 'C:\Program Files\Altium\AD24\System')
$ErrorActionPreference = 'Stop'
$AltiumSystem = (Resolve-Path -LiteralPath $AltiumSystem).Path
$repo = Split-Path $PSScriptRoot -Parent
$revision = (& git -C $repo rev-parse HEAD)
if ($LASTEXITCODE -ne 0 -or $revision -notmatch '^[0-9a-f]{40}$') {
    throw 'Cannot identify source revision.'
}
$revision = $revision.Trim()
Write-Host "Building source: $revision"

# Parse all deployment scripts before starting compilation.
foreach ($script in @('Build.ps1','Deploy.ps1','Update.ps1','Verify.ps1','..\release\Install.ps1','..\release\Package.ps1','tests\Deploy.Tests.ps1')) {
    $tokens = $null
    $errors = $null
    $null = [System.Management.Automation.Language.Parser]::ParseFile(
        (Join-Path $PSScriptRoot $script), [ref]$tokens, [ref]$errors)
    if ($errors.Count -gt 0) {
        throw ("PowerShell syntax error in " + $script + ": " + (($errors | ForEach-Object { $_.Message }) -join '; '))
    }
}
$out = Join-Path $PSScriptRoot 'build'
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
$workers = Join-Path $out 'AltiumRLoader.Workers'
New-Item -ItemType Directory -Path $workers -Force | Out-Null
Push-Location $repo
try {
    & dotnet run --project (Join-Path $PSScriptRoot 'tests\SymbolIdentity.Tests\SymbolIdentity.Tests.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw 'SamacSys symbol identity tests failed.' }
    & cargo test --workspace
    if ($LASTEXITCODE -ne 0) { throw 'Rust tests failed.' }
    & cargo build --release --workspace
    if ($LASTEXITCODE -ne 0) { throw 'Rust build failed.' }
    Copy-Item -LiteralPath (Join-Path $repo 'target\release\altiumrloader-core.exe') -Destination $workers
    & dotnet publish (Join-Path $repo 'browser-probe\BrowserProbe.csproj') -c Release -r win-x64 --self-contained true -o (Join-Path $workers 'browser') --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Browser publish failed.' }
    & dotnet build (Join-Path $PSScriptRoot 'src\AltiumRLoader.Native.csproj') -c Release -o (Join-Path $out 'host') "-p:AltiumSystem=$AltiumSystem" "-p:Version=1.0.0" "-p:InformationalVersion=1.0.0+$revision" "-p:IncludeSourceRevisionInInformationalVersion=false" --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Host build failed.' }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AltiumRLoader.ins') -Destination $out
    foreach ($file in @('host\AltiumRLoader.Native.dll','AltiumRLoader.ins','AltiumRLoader.Workers\altiumrloader-core.exe','AltiumRLoader.Workers\browser\BrowserProbe.exe','AltiumRLoader.Workers\browser\BrowserProbe.dll')) {
        if (!(Test-Path -LiteralPath (Join-Path $out $file) -PathType Leaf)) { throw "Missing $file" }
    }
    $dll = Join-Path $out 'host\AltiumRLoader.Native.dll'
    $hash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
    [IO.File]::WriteAllText((Join-Path $out 'build-identity.json'), (@{revision=$revision;sha256=$hash} | ConvertTo-Json))
    Write-Host "Build DLL SHA256: $hash"
    Write-Host "Build ready: $out. Not installed or runtime-tested."
} finally { Pop-Location }

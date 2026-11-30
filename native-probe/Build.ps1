param([string]$AltiumSystem = 'C:\Program Files\Altium\AD24\System')
$ErrorActionPreference = 'Stop'
$AltiumSystem = (Resolve-Path -LiteralPath $AltiumSystem).Path
foreach ($name in @('Altium.Dxp.Classes.dll','Altium.Dxp.Interfaces.dll')) {
    $path = Join-Path $AltiumSystem $name
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing SDK: $path" }
    $refs = [Reflection.Assembly]::ReflectionOnlyLoadFrom($path).GetReferencedAssemblies()
    $runtime = @($refs | Where-Object { $_.Name -eq 'System.Runtime' })
    Write-Host "$name runtime references: $($runtime | ForEach-Object { $_.FullName })"
    if ($name -eq 'Altium.Dxp.Classes.dll' -and ($runtime.Count -ne 1 -or $runtime[0].Version.Major -ne 8)) { throw "Unexpected runtime reference in $name; report the output before proceeding." }
}
$out = Join-Path $PSScriptRoot 'build'
$project = Join-Path $PSScriptRoot 'src\AltiumLL.NativeProbe.csproj'
& dotnet build $project -c Release -o $out "-p:AltiumSystem=$AltiumSystem" --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed; do not install.' }
$dll = Join-Path $out 'AltiumLL.NativeProbe.dll'
if (!(Test-Path -LiteralPath $dll -PathType Leaf)) { throw 'Build DLL missing' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AltiumLLNativeProbe.ins') -Destination $out -Force
Get-FileHash -LiteralPath $dll
Write-Host "Build complete: $out (not installed or runtime-tested)."

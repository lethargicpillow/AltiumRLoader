param([string]$AltiumSystem='C:\Program Files\Altium\AD24\System',[switch]$RequireMatch)
$ErrorActionPreference='Stop'
$AltiumSystem=(Resolve-Path -LiteralPath $AltiumSystem).Path
$repo=Split-Path $PSScriptRoot -Parent
$out=Join-Path $PSScriptRoot 'build'
$head=(& git -C $repo rev-parse HEAD)
if ($LASTEXITCODE -ne 0) { throw 'Cannot read git HEAD.' }
Write-Host "Source HEAD: $head"
$marker=Join-Path $out 'build-identity.json'
if (Test-Path -LiteralPath $marker) { Write-Host "Build identity: $(Get-Content -LiteralPath $marker -Raw)" }
$checks=@(
    @('host\AltiumRLoader.Native.dll','AltiumRLoader.Native.dll'),
    @('AltiumRLoader.ins','AltiumRLoader.ins'),
    @('AltiumRLoader.Workers\altiumrloader-core.exe','AltiumRLoader.Workers\altiumrloader-core.exe'),
    @('AltiumRLoader.Workers\browser\BrowserProbe.exe','AltiumRLoader.Workers\browser\BrowserProbe.exe'),
    @('AltiumRLoader.Workers\browser\BrowserProbe.dll','AltiumRLoader.Workers\browser\BrowserProbe.dll')
)
$ok=$true
foreach ($pair in $checks) {
    $source=Join-Path $out $pair[0]; $target=Join-Path $AltiumSystem $pair[1]
    $a=if(Test-Path -LiteralPath $source -PathType Leaf){(Get-FileHash -LiteralPath $source).Hash}else{'MISSING'}
    $b=if(Test-Path -LiteralPath $target -PathType Leaf){(Get-FileHash -LiteralPath $target).Hash}else{'MISSING'}
    $match=($a -ne 'MISSING' -and $a -eq $b)
    if(!$match){$ok=$false}
    Write-Host "$($pair[1]) : match=$match"
    Write-Host "  built:     $a"
    Write-Host "  installed: $b"
}
foreach($name in @('AltiumLL.NativeProbe.dll','AltiumLLNativeProbe.ins')){
    $exists=Test-Path -LiteralPath (Join-Path $AltiumSystem $name)
    Write-Host "Legacy Native Probe: $name present=$exists"
    if($exists){$ok=$false}
}
foreach($p in Get-Process X2 -ErrorAction SilentlyContinue){Write-Host "Running X2: PID=$($p.Id) path=$($p.Path)"}
$log=Join-Path $env:LOCALAPPDATA 'AltiumRLoader\host.log'
if(Test-Path -LiteralPath $log){
    Write-Host 'Recent runtime identity records:'
    Get-Content -LiteralPath $log -Tail 100 | Select-String 'factory entered|ALL-style panel constructed' | Select-Object -Last 6 | ForEach-Object { Write-Host $_.Line }
}
if($RequireMatch -and !$ok){throw 'Installed build verification failed.'}

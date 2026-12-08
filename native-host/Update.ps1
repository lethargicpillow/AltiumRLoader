param([string]$AltiumSystem='C:\Program Files\Altium\AD24\System')
$ErrorActionPreference='Stop'
if(Get-Process X2 -ErrorAction SilentlyContinue){throw 'Close all Altium instances.'}
if(Get-Process BrowserProbe -ErrorAction SilentlyContinue){throw 'Close the SnapMagic browser helper.'}
$p=New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if(!$p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Run elevated PowerShell.'}
$AltiumSystem=(Resolve-Path -LiteralPath $AltiumSystem).Path
if(!(Test-Path -LiteralPath (Join-Path $AltiumSystem 'Altium.Dxp.Classes.dll') -PathType Leaf) -or !(Test-Path -LiteralPath (Join-Path (Split-Path $AltiumSystem -Parent) 'X2.exe') -PathType Leaf)){throw 'Invalid Altium System path.'}
$repo=Split-Path $PSScriptRoot -Parent
$out=Join-Path $PSScriptRoot 'build'
$head=(& git -C $repo rev-parse HEAD)
if($LASTEXITCODE -ne 0){throw 'Cannot determine current revision.'}
$identity=Get-Content -LiteralPath (Join-Path $out 'build-identity.json') -Raw | ConvertFrom-Json
if($identity.revision -ne $head){throw 'Build revision differs from HEAD. Run Build.ps1 first.'}
foreach($file in @('host\AltiumRLoader.Native.dll','AltiumRLoader.ins','AltiumRLoader.Workers\altiumrloader-core.exe','AltiumRLoader.Workers\browser\BrowserProbe.exe','AltiumRLoader.Workers\browser\BrowserProbe.dll')){
    if(!(Test-Path -LiteralPath (Join-Path $out $file) -PathType Leaf)){throw "Build missing: $file"}
}
if((Get-FileHash -LiteralPath (Join-Path $out 'host\AltiumRLoader.Native.dll')).Hash -ne $identity.sha256){throw 'Build DLL hash mismatch.'}
# Native Probe was deliberately kept as a control until the host was confirmed.
# Use its original verified remover; do not delete arbitrary DLLs or user profiles.
if((Test-Path -LiteralPath (Join-Path $AltiumSystem 'AltiumLL.NativeProbe.dll')) -or (Test-Path -LiteralPath (Join-Path $AltiumSystem 'AltiumLLNativeProbe.ins'))){
    & (Join-Path $repo 'native-probe\Deploy.ps1') -Action Remove -AltiumSystem $AltiumSystem
    foreach($name in @('AltiumLL.NativeProbe.dll','AltiumLLNativeProbe.ins')){
        if(Test-Path -LiteralPath (Join-Path $AltiumSystem $name)){throw "Native Probe removal incomplete: $name"}
    }
}
$existing=@('AltiumRLoader.Native.dll','AltiumRLoader.ins','AltiumRLoader.Workers') | Where-Object {Test-Path -LiteralPath (Join-Path $AltiumSystem $_)}
if($existing){
    & (Join-Path $PSScriptRoot 'Deploy.ps1') -Action Remove -AltiumSystem $AltiumSystem
}
& (Join-Path $PSScriptRoot 'Deploy.ps1') -Action Install -AltiumSystem $AltiumSystem
& (Join-Path $PSScriptRoot 'Verify.ps1') -AltiumSystem $AltiumSystem -RequireMatch
Write-Host 'Update verified on disk. Start Altium; check Settings and the new runtime identity in host.log.'

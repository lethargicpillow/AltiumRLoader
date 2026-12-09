param(
    [ValidateSet('Install','Remove')][string]$Action='Install',
    [Parameter(Mandatory=$true)][string]$AltiumSystem
)
$ErrorActionPreference='Stop'
try {
    $principal=New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if(!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Run elevated PowerShell.'}
    if(Get-Process X2,BrowserProbe -ErrorAction SilentlyContinue){throw 'Close Altium and the browser helper.'}
    $AltiumSystem=(Resolve-Path -LiteralPath $AltiumSystem).Path
    $pf=[IO.Path]::GetFullPath($env:ProgramW6432).TrimEnd('\')+'\'
    if(!$AltiumSystem.StartsWith($pf,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path $AltiumSystem -Leaf) -ne 'System'){throw 'Choose the Altium System folder under 64-bit Program Files.'}
    foreach($name in @('Altium.Dxp.Classes.dll','Altium.Dxp.Interfaces.dll','Altium.SDK.dll','Altium.SDK.Interfaces.dll','..\X2.exe')){
        if(!(Test-Path -LiteralPath (Join-Path $AltiumSystem $name) -PathType Leaf)){throw "Altium SDK file missing: $name"}
    }
    function Assert-Safe([string]$Path) {
        $p=[IO.Path]::GetFullPath($Path)
        while($p){
            if(Test-Path -LiteralPath $p){
                if(((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Reparse point refused: $p"}
            }
            $next=Split-Path -Path $p -Parent
            if(!$next -or $next -eq $p){break};$p=$next
        }
    }
    Assert-Safe $AltiumSystem
    Assert-Safe $PSScriptRoot
    $deploy=Join-Path $PSScriptRoot 'Deploy.ps1'
    Assert-Safe $deploy
    if($Action -eq 'Install'){
        $version=(Get-Item -LiteralPath (Join-Path $AltiumSystem '..\X2.exe')).VersionInfo.FileVersion
        if($version -notmatch '^26\.4\.1\.12(?:\s|$)'){throw "Unsupported Altium version for this release: $version"}
        $marker=Join-Path $PSScriptRoot 'payload-manifest.json'
        Assert-Safe $marker
        $entries=Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
        if(!$entries -or $entries.Count -lt 5){throw 'Invalid payload manifest.'}
        $seen=@{}
        foreach($entry in $entries){
            if($entry.path -isnot [string] -or $entry.sha256 -isnot [string] -or $entry.sha256 -notmatch '^[A-Fa-f0-9]{64}$'){throw 'Invalid payload entry.'}
            $rel=$entry.path
            if($rel -notmatch '^(build\\|Deploy\.ps1$|Install\.ps1$|README\.md$|SECURITY\.md$|RELEASE\.md$|LICENSE$|LICENSE-NOTICE\.md$|SOURCE\.txt$|THIRD-PARTY\\)' -or $rel.Contains(':') -or $rel.Contains('/') -or ($rel -split '\\' | Where-Object {$_ -in @('','..','.') -or $_.EndsWith('.') -or $_.EndsWith(' ')})){throw 'Invalid payload path.'}
            $file=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot $rel))
            if(!$file.StartsWith($PSScriptRoot.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase) -or $seen.ContainsKey($file)){throw 'Invalid payload path.'}
            Assert-Safe $file
            if(!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-FileHash -LiteralPath $file).Hash -ne $entry.sha256){throw "Payload verification failed: $rel"}
            $seen[$file]=$true
        }
        foreach($name in @('Deploy.ps1','Install.ps1','build\host\AltiumRLoader.Native.dll','build\AltiumRLoader.ins','build\AltiumRLoader.Workers\altiumrloader-core.exe','build\AltiumRLoader.Workers\browser\BrowserProbe.exe')){
            if(!$seen.ContainsKey((Join-Path $PSScriptRoot $name))){throw "Missing payload entry: $name"}
        }
        foreach($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'build') -Recurse -File -Force){
            Assert-Safe $file.FullName
            if(!$seen.ContainsKey($file.FullName)){throw "Unexpected build file: $($file.Name)"}
        }
        $legacy=@('AltiumLL.NativeProbe.dll','AltiumLLNativeProbe.ins') | Where-Object {Test-Path -LiteralPath (Join-Path $AltiumSystem $_)}
        if($legacy){throw 'Remove the development Native Probe using its original verified remover first.'}
        $existing=@('AltiumRLoader.Native.dll','AltiumRLoader.ins','AltiumRLoader.Workers') | Where-Object {Test-Path -LiteralPath (Join-Path $AltiumSystem $_)}
        if($existing){ & $deploy -Action Remove -AltiumSystem $AltiumSystem }
        & $deploy -Action Install -AltiumSystem $AltiumSystem
    }else{
        & $deploy -Action Remove -AltiumSystem $AltiumSystem
    }
    Write-Host "$Action completed."
    exit 0
}catch{
    Write-Error -ErrorAction Continue $_.Exception.Message
    exit 1
}

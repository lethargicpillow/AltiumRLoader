param([ValidateSet('Install','Remove')][string]$Action='Install',[string]$AltiumSystem='C:\Program Files\Altium\AD24\System')
$ErrorActionPreference='Stop'
if (Get-Process X2 -ErrorAction SilentlyContinue) { throw 'Close all Altium instances.' }
if (Get-Process BrowserProbe -ErrorAction SilentlyContinue) { throw 'Close the SnapMagic browser helper.' }
$p = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run elevated PowerShell.' }
$AltiumSystem = (Resolve-Path -LiteralPath $AltiumSystem).Path
if (!(Test-Path -LiteralPath (Join-Path $AltiumSystem 'Altium.Dxp.Classes.dll') -PathType Leaf) -or !(Test-Path -LiteralPath (Join-Path (Split-Path $AltiumSystem -Parent) 'X2.exe') -PathType Leaf)) { throw 'Invalid Altium System path.' }
function Assert-NoReparse([string]$Path) {
    $p=[IO.Path]::GetFullPath($Path)
    while($p){
        if(Test-Path -LiteralPath $p){
            if(((Get-Item -LiteralPath $p -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Reparse point refused: $p"}
        }
        $next=Split-Path -Path $p -Parent
        if(!$next -or $next -eq $p){break}
        $p=$next
    }
}
function Get-SafeFiles([string]$Path) {
    Assert-NoReparse $Path
    foreach($item in Get-ChildItem -LiteralPath $Path -Force){
        if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Reparse point refused: $($item.FullName)"}
        if($item.PSIsContainer){Get-SafeFiles $item.FullName}else{$item}
    }
}
Assert-NoReparse $AltiumSystem
$out = Join-Path $PSScriptRoot 'build'
$workerDir = Join-Path $AltiumSystem 'AltiumRLoader.Workers'
$manifest = Join-Path $workerDir 'install-manifest.json'
$dll = Join-Path $AltiumSystem 'AltiumRLoader.Native.dll'
$ins = Join-Path $AltiumSystem 'AltiumRLoader.ins'
if ($Action -eq 'Install') {
    foreach ($t in @($dll,$ins,$workerDir)) { if (Test-Path -LiteralPath $t) { throw "Already exists; remove previous host first: $t" } }
    $sources = @{ 'AltiumRLoader.Native.dll' = (Join-Path $out 'host\AltiumRLoader.Native.dll'); 'AltiumRLoader.ins' = (Join-Path $out 'AltiumRLoader.ins') }
    $srcWorkers = Join-Path $out 'AltiumRLoader.Workers'
    foreach ($required in @((Join-Path $srcWorkers 'altiumrloader-core.exe'),(Join-Path $srcWorkers 'browser\BrowserProbe.exe'))) {
        if (!(Test-Path -LiteralPath $required -PathType Leaf)) { throw "Build missing: $required" }
    }
    foreach ($f in Get-SafeFiles $srcWorkers) {
        $rel = 'AltiumRLoader.Workers\' + $f.FullName.Substring($srcWorkers.Length+1)
        if ($rel -eq 'AltiumRLoader.Workers\install-manifest.json') { throw 'Reserved manifest name.' }
        $sources[$rel] = $f.FullName
    }
    $created = @()
    try {
        $entries = @()
        foreach ($rel in $sources.Keys) {
            $source = $sources[$rel]
            $target = Join-Path $AltiumSystem $rel
            $parentDir = Split-Path $target -Parent
            if (!(Test-Path -LiteralPath $parentDir)) { New-Item -ItemType Directory -Path $parentDir -Force | Out-Null }
            [IO.File]::Copy($source,$target,$false)
            $created += $target
            $hash = (Get-FileHash -LiteralPath $source).Hash
            if ((Get-FileHash -LiteralPath $target).Hash -ne $hash) { throw "Copy verification failed: $target" }
            $entries += @{path=$rel;sha256=$hash}
        }
        [IO.File]::WriteAllText($manifest,(ConvertTo-Json -InputObject $entries -Depth 3))
    } catch {
        foreach ($t in $created) { Remove-Item -LiteralPath $t -ErrorAction Continue }
        if (Test-Path -LiteralPath $workerDir) { Remove-Item -LiteralPath $workerDir -Recurse -Force }
        throw
    }
    Write-Host 'Installed. Open Altium > Panels > AltiumRLoader.'
} else {
    Assert-NoReparse $manifest
    if (!(Test-Path -LiteralPath $manifest -PathType Leaf)) { throw 'Installation manifest missing; refusing removal.' }
    # Windows PowerShell 5.1 emits a JSON array as a single pipeline object.
    # Do not wrap ConvertFrom-Json in @(...): that can create a nested array.
    $entries = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
    if ($null -eq $entries -or $entries.Count -eq 0) { throw 'Empty installation manifest.' }
    $known = @{}
    foreach ($e in $entries) {
        if ($null -eq $e -or $e.path -isnot [string] -or $e.sha256 -isnot [string] -or $e.sha256 -notmatch '^[0-9a-fA-F]{64}$') {
            throw 'Invalid installation manifest entry.'
        }
        $rel = $e.path
        if ($rel -notin @('AltiumRLoader.Native.dll','AltiumRLoader.ins') -and ($rel -notmatch '^AltiumRLoader\.Workers\\[^:]+$' -or ($rel -split '\\') -contains '..')) { throw 'Unexpected manifest path.' }
        if($rel.Contains('/') -or ($rel -split '\\' | Where-Object {$_ -eq '.' -or $_ -eq '' -or $_.EndsWith('.') -or $_.EndsWith(' ')})){throw 'Invalid manifest path segment.'}
        $target = [IO.Path]::GetFullPath((Join-Path $AltiumSystem $rel))
        Assert-NoReparse $target
        if(!$target.StartsWith($AltiumSystem.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Manifest path escapes Altium.'}
        if ($known.ContainsKey($target)) { throw 'Duplicate manifest path.' }
        if (!(Test-Path -LiteralPath $target -PathType Leaf) -or (Get-FileHash -LiteralPath $target).Hash -ne $e.sha256) { throw "Changed or missing file: $target" }
        $known[$target] = $true
    }
    if (!$known.ContainsKey($dll) -or !$known.ContainsKey($ins)) { throw 'Incomplete manifest.' }
    foreach ($f in Get-SafeFiles $workerDir) {
        if ($f.FullName -ne $manifest -and !$known.ContainsKey($f.FullName)) { throw "Unexpected worker file: $($f.FullName)" }
    }
    foreach ($t in $known.Keys) { Remove-Item -LiteralPath $t }
    Remove-Item -LiteralPath $workerDir -Recurse -Force
    Write-Host 'AltiumRLoader removed. Captures and the original probe are untouched.'
}

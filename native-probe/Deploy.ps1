param([ValidateSet('Install','Remove')][string]$Action = 'Install', [string]$AltiumSystem = 'C:\Program Files\Altium\AD24\System')
$ErrorActionPreference = 'Stop'
if (Get-Process X2 -ErrorAction SilentlyContinue) { throw 'Save your work and close all Altium instances first.' }
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this deployment script from an elevated PowerShell.' }
$AltiumSystem = (Resolve-Path -LiteralPath $AltiumSystem).Path
if (!(Test-Path -LiteralPath (Join-Path $AltiumSystem 'Altium.Dxp.Classes.dll') -PathType Leaf) -or !(Test-Path -LiteralPath (Join-Path (Split-Path $AltiumSystem -Parent) 'X2.exe') -PathType Leaf)) { throw 'Invalid Altium System directory.' }
$build = Join-Path $PSScriptRoot 'build'
$files = @('AltiumLL.NativeProbe.dll','AltiumLLNativeProbe.ins')
foreach ($name in $files) {
    $source = Join-Path $build $name
    $target = Join-Path $AltiumSystem $name
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "Build file missing: $source" }
    if (Test-Path -LiteralPath $target) {
        if ($Action -eq 'Install') { throw "File already exists; remove the prior probe before installing: $target" }
        if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $target).Hash) { throw "Refusing to remove a changed or unrelated file: $target" }
    }
}
if ($Action -eq 'Install') {
    $created = @()
    try {
        foreach ($name in $files) {
            $target = Join-Path $AltiumSystem $name
            [IO.File]::Copy((Join-Path $build $name), $target, $false)
            $created += $target
            if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath (Join-Path $build $name)).Hash) { throw "Copy verification failed: $target" }
        }
    } catch {
        foreach ($target in $created) { Remove-Item -LiteralPath $target -ErrorAction Continue }
        throw
    }
    Write-Host 'Installed. Start Altium and open Panels > AltiumLLNativeProbe.'
} else {
    foreach ($name in @('AltiumLLNativeProbe.ins','AltiumLL.NativeProbe.dll')) {
        $target = Join-Path $AltiumSystem $name
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target }
    }
    Write-Host 'Probe removed. Existing Altium configuration and other files were not edited.'
}

# Real Deploy.ps1 integration test on an isolated synthetic installation.
# Requires Windows PowerShell and administrator rights, like the installer.
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ('AltiumRLoader-deploy-test-' + [Guid]::NewGuid().ToString('N'))
$native = Join-Path $root 'native-host'
$sys = Join-Path $root 'AD\System'
$build = Join-Path $native 'build'
try {
    foreach ($dir in @($native,$sys,(Join-Path $build 'host'),(Join-Path $build 'AltiumRLoader.Workers\browser\runtimes\win-x64\native'))) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\Deploy.ps1') -Destination $native
    $deploy = Join-Path $native 'Deploy.ps1'
    [IO.File]::WriteAllText((Join-Path $sys 'Altium.Dxp.Classes.dll'),'unrelated SDK sentinel')
    [IO.File]::WriteAllText((Join-Path $sys '..\X2.exe'),'synthetic host sentinel')
    $files = @{
        'host\AltiumRLoader.Native.dll' = 'native-v1'
        'AltiumRLoader.ins' = 'ins-v1'
        'AltiumRLoader.Workers\altiumrloader-core.exe' = 'core-v1'
        'AltiumRLoader.Workers\browser\BrowserProbe.exe' = 'browser-exe-v1'
        'AltiumRLoader.Workers\browser\BrowserProbe.dll' = 'browser-dll-v1'
        'AltiumRLoader.Workers\browser\runtimes\win-x64\native\WebView2Loader.dll' = 'nested-v1'
    }
    foreach ($rel in $files.Keys) { [IO.File]::WriteAllText((Join-Path $build $rel),$files[$rel]) }
    & $deploy -Action Install -AltiumSystem $sys
    $manifest = Join-Path $sys 'AltiumRLoader.Workers\install-manifest.json'
    $entries = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
    if ($entries.Count -ne $files.Count) { throw 'Incorrect installed manifest count.' }
    # Recreate the legacy serialization form, exercising compatibility with
    # manifests already present on user machines, not just newly written ones.
    [IO.File]::WriteAllText($manifest,($entries | ConvertTo-Json -Depth 3))
    $target = Join-Path $sys 'AltiumRLoader.Native.dll'
    [IO.File]::WriteAllText($target,'tampered')
    $rejected = $false
    try { & $deploy -Action Remove -AltiumSystem $sys }
    catch {
        if ($_.Exception.Message -notlike 'Changed or missing file:*') { throw }
        $rejected = $true
    }
    if (!$rejected -or !(Test-Path -LiteralPath $manifest) -or !(Test-Path -LiteralPath (Join-Path $sys 'AltiumRLoader.ins'))) { throw 'Tamper barrier failed.' }
    [IO.File]::WriteAllText($target,'native-v1')
    $foreign = Join-Path $sys 'AltiumRLoader.Workers\foreign.txt'
    [IO.File]::WriteAllText($foreign,'foreign sentinel')
    $rejected = $false
    try { & $deploy -Action Remove -AltiumSystem $sys }
    catch {
        if ($_.Exception.Message -notlike 'Unexpected worker file:*') { throw }
        $rejected = $true
    }
    if (!$rejected -or !(Test-Path -LiteralPath $foreign) -or !(Test-Path -LiteralPath $target)) { throw 'Foreign file barrier failed.' }
    Remove-Item -LiteralPath $foreign
    & $deploy -Action Remove -AltiumSystem $sys
    foreach ($rel in @('AltiumRLoader.Native.dll','AltiumRLoader.ins','AltiumRLoader.Workers')) {
        if (Test-Path -LiteralPath (Join-Path $sys $rel)) { throw "Removal incomplete: $rel" }
    }
    [IO.File]::WriteAllText((Join-Path $build 'host\AltiumRLoader.Native.dll'),'native-v2')
    & $deploy -Action Install -AltiumSystem $sys
    if ([IO.File]::ReadAllText($target) -cne 'native-v2') { throw 'Upgrade did not replace DLL.' }
    & $deploy -Action Remove -AltiumSystem $sys
    if ([IO.File]::ReadAllText((Join-Path $sys 'Altium.Dxp.Classes.dll')) -cne 'unrelated SDK sentinel') { throw 'Unrelated SDK file modified.' }
    if ([IO.File]::ReadAllText((Join-Path $sys '..\X2.exe')) -cne 'synthetic host sentinel') { throw 'Unrelated host file modified.' }
    Write-Host 'PASS: legacy manifest, tamper barrier, foreign file barrier, remove, reinstall.'
} finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}

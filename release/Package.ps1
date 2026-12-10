param([string]$Iscc='', [string]$OutputRoot=(Join-Path $env:USERPROFILE 'Downloads'))
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$head=(& git -C $repo rev-parse HEAD)
if($LASTEXITCODE -ne 0 -or $head -notmatch '^[0-9a-f]{40}$'){throw 'Cannot determine HEAD.'}
$dirty=(& git -C $repo status --porcelain --untracked-files=no)
if($LASTEXITCODE -ne 0 -or $dirty){throw 'Tracked sources must be clean.'}
$build=Join-Path $repo 'native-host\build'
$identity=Get-Content -LiteralPath (Join-Path $build 'build-identity.json') -Raw | ConvertFrom-Json
if($identity.revision -ne $head -or (Get-FileHash -LiteralPath (Join-Path $build 'host\AltiumRLoader.Native.dll')).Hash -ne $identity.sha256){throw 'Build does not match HEAD.'}
if(!$Iscc){
    foreach($base in @(${env:ProgramFiles(x86)},$env:ProgramFiles,(Join-Path $env:LOCALAPPDATA 'Programs'))){
        if(!$base){continue}
        $candidate=Join-Path $base 'Inno Setup 6\ISCC.exe'
        if(Test-Path -LiteralPath $candidate -PathType Leaf){$Iscc=$candidate;break}
    }
}
if(!$Iscc -or !(Test-Path -LiteralPath $Iscc -PathType Leaf)){throw 'Inno Setup ISCC.exe not found. Specify -Iscc with its full path.'}
$root=Join-Path $OutputRoot ('AltiumRLoader-1.0.1-'+(Get-Date -Format yyyyMMdd-HHmmss)+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6))
$stage=Join-Path $root 'stage'
$payload=Join-Path $stage 'payload'
$dest=Join-Path $payload 'build'
New-Item -ItemType Directory -Path $dest -Force | Out-Null
foreach($name in @('Deploy.ps1')){Copy-Item -LiteralPath (Join-Path $repo "native-host\$name") -Destination $payload}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install.ps1'),(Join-Path $repo 'README.md'),(Join-Path $repo 'SECURITY.md'),(Join-Path $repo 'LICENSE'),(Join-Path $repo 'LICENSE-NOTICE.md'),(Join-Path $PSScriptRoot 'RELEASE.md') -Destination $payload
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Setup.iss') -Destination $stage
foreach($name in @('AltiumRLoader.ins','build-identity.json')){Copy-Item -LiteralPath (Join-Path $build $name) -Destination $dest}
New-Item -ItemType Directory -Path (Join-Path $dest 'host') | Out-Null
Copy-Item -LiteralPath (Join-Path $build 'host\AltiumRLoader.Native.dll') -Destination (Join-Path $dest 'host')
Copy-Item -LiteralPath (Join-Path $build 'AltiumRLoader.Workers') -Destination $dest -Recurse
# Only compiler output and explicit documentation. Reject unexpected
# provider/user artifacts and proprietary SDK binaries in compiler output.
foreach($file in Get-ChildItem -LiteralPath $dest -Recurse -File -Force){
    if(($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $file.Name -match '^(Altium\.|Cookies$|Login Data$|Preferences$|model\.|host\.log$|install-manifest\.json$)' -or $file.Extension -notin @('.dll','.exe','.json','.ins','.xml','.pdb','.txt','.dat','.pri')){
        throw "Unexpected binary payload file: $($file.FullName)"
    }
}
$licenses=Join-Path $payload 'THIRD-PARTY'
New-Item -ItemType Directory -Path $licenses | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'Cargo.lock') -Destination $licenses
$metadata=(& cargo metadata --manifest-path (Join-Path $repo 'Cargo.toml') --locked --format-version 1)
if($LASTEXITCODE -ne 0){throw 'Cannot resolve dependency metadata.'}
$packages=($metadata | ConvertFrom-Json).packages
$inventory=@()
foreach($p in $packages){
    if(!$p.source){continue}
    $inventory+=@{name=$p.name;version=$p.version;license=$p.license;repository=$p.repository}
    $folder=Join-Path $licenses ($p.name+'-'+$p.version)
    $source=Split-Path $p.manifest_path -Parent
    $notices=@(Get-ChildItem -LiteralPath $source -File -Force | Where-Object {$_.Name -match '^(LICEN[CS]E|COPYING|NOTICE|COPYRIGHT|UNLICENSE|AUTHORS)([._-]|$)'})
    if($p.license_file){$notices+=Get-Item -LiteralPath (Join-Path $source $p.license_file)}
    foreach($notice in $notices){New-Item -ItemType Directory -Path $folder -Force | Out-Null;Copy-Item -LiteralPath $notice.FullName -Destination $folder -Force}
}
[IO.File]::WriteAllText((Join-Path $licenses 'rust-dependencies.json'),(ConvertTo-Json -InputObject $inventory -Depth 4))
# Collect notices for the actual published dependencies. Self-contained
# runtime packs can appear in the published deps.json without being package
# libraries in project.assets.json (e.g. .NET 8.0.24).
$assets=Get-Content -LiteralPath (Join-Path $repo 'browser-probe\obj\project.assets.json') -Raw | ConvertFrom-Json
$published=Get-Content -LiteralPath (Join-Path $dest 'AltiumRLoader.Workers\browser\BrowserProbe.deps.json') -Raw | ConvertFrom-Json
$resolved=@{}
$runtimePacks=@{}
foreach($entry in $assets.libraries.PSObject.Properties){
    if($entry.Value.type -eq 'package'){$resolved[$entry.Name]=$entry.Value.path}
}
foreach($entry in $published.libraries.PSObject.Properties){
    if($entry.Name -match '^runtimepack\.(Microsoft\.(?:NETCore|WindowsDesktop)\.App\.Runtime\.win-x64)/([0-9]+\.[0-9]+\.[0-9]+(?:[-.][A-Za-z0-9.-]+)?)$'){
        $id=$Matches[1]+'/'+$Matches[2]
        $resolved[$id]=$id.ToLowerInvariant()
        $runtimePacks[$id]=$true
    }elseif($entry.Name -like 'runtimepack.*'){
        throw "Unexpected runtime pack: $($entry.Name)"
    }
}
foreach($framework in @('Microsoft.NETCore.App.Runtime.win-x64','Microsoft.WindowsDesktop.App.Runtime.win-x64')){
    $matchesForFramework=@($runtimePacks.Keys | Where-Object {$_ -like "$framework/*"})
    if($matchesForFramework.Count -ne 1){throw "Missing or ambiguous published runtime pack: $framework"}
    if($matchesForFramework[0] -ne "$framework/8.0.34"){throw "Unexpected browser runtime version: $($matchesForFramework[0]); expected 8.0.34"}
}
$nugetInventory=@()
foreach($id in ($resolved.Keys | Sort-Object)){
    $relativePackage=$resolved[$id]
    if($id -notmatch '^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$' -or $relativePackage -notmatch '^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$' -or ($relativePackage -split '/') -contains '..'){throw 'Invalid resolved NuGet package path.'}
    $source=$null
    foreach($folder in $assets.packageFolders.PSObject.Properties.Name){
        $candidate=Join-Path $folder $relativePackage
        if(Test-Path -LiteralPath $candidate -PathType Container){$source=$candidate;break}
    }
    # The SDK can also resolve a runtime pack from its installed packs dir.
    if(!$source -and $runtimePacks.ContainsKey($id)){
        $dotnet=(Get-Command dotnet.exe -ErrorAction Stop).Source
        $candidate=Join-Path (Join-Path (Split-Path $dotnet -Parent) 'packs') $id
        if(Test-Path -LiteralPath $candidate -PathType Container){$source=$candidate}
    }
    if(!$source){throw "Resolved dependency not found: $id"}
    $source=(Resolve-Path -LiteralPath $source).Path.TrimEnd('\')
    $target=Join-Path $licenses ('nuget-'+($id -replace '[^a-zA-Z0-9._-]','_'))
    $notices=@(Get-ChildItem -LiteralPath $source -Recurse -File | Where-Object {
        $_.Name -match '^(LICEN[CS]E|COPYING|NOTICE|THIRD.?PARTY.?NOTICES|COPYRIGHT)([._-]|$)' -or $_.Extension -eq '.nuspec'
    })
    if($runtimePacks.ContainsKey($id)){
        # Both runtime packs ship a license. Only NETCore ships a separate
        # THIRD-PARTY-NOTICES file; WindowsDesktop ships LICENSE and nuspec.
        # Preserve every supplied notice for both, without requiring an
        # invented file in the WindowsDesktop package.
        if(!($notices | Where-Object {$_.Name -match '^LICEN[CS]E([._-]|$)'})){
            throw "Required runtime license missing: $id"
        }
        if($id -like 'Microsoft.NETCore.App.Runtime.win-x64/*' -and
           !($notices | Where-Object {$_.Name -match '^THIRD.?PARTY.?NOTICES([._-]|$)'})){
            throw "Required .NET Core third-party notices missing: $id"
        }
    }
    foreach($notice in $notices){
        $relative=$notice.FullName.Substring($source.Length+1)
        $to=Join-Path $target $relative
        New-Item -ItemType Directory -Path (Split-Path $to -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $notice.FullName -Destination $to -Force
    }
    $nugetInventory+=$id
}
[IO.File]::WriteAllText((Join-Path $licenses 'nuget-dependencies.json'),(ConvertTo-Json -InputObject $nugetInventory))
# Windows .NET product distributions include files with additional
# Microsoft license terms; do not describe the entire runtime as MIT.
$runtimeInfo=@'
The browser helper contains Microsoft .NET runtime packs. Their original
LICENSE files, supplied third-party notices and available nuspec metadata
are preserved in the adjacent directories. WindowsDesktop does not
necessarily ship a separate third-party notice file.

Microsoft's licensing information for Windows product distributions:
https://github.com/dotnet/core/blob/main/license-information.md
https://github.com/dotnet/core/blob/main/license-information-windows.md
https://dotnet.microsoft.com/en-us/dotnet_library_license.htm
https://learn.microsoft.com/en-us/legal/windows-sdk/license

The links supplement, not replace, the upstream notices and applicable
redistribution terms. .NET 8 reached end of support on 2026-11-10.
The helper uses the final 8.0.34 servicing release for compatibility;
it is not a currently supported runtime.
'@
[IO.File]::WriteAllText((Join-Path $licenses 'DOTNET-LICENSING.txt'),$runtimeInfo)
# Record the exact corresponding source location for binary recipients.
$sourceText="Corresponding source (GPLv3 with additional permission):`r`nhttps://github.com/lethargicpillow/AltiumRLoader/tree/$head`r`nThe resolved Rust dependency lockfile is included in THIRD-PARTY\Cargo.lock.`r`nSee LICENSE and LICENSE-NOTICE.md for the project's license."
[IO.File]::WriteAllText((Join-Path $payload 'SOURCE.txt'),$sourceText)
$entries=@(Get-ChildItem -LiteralPath $payload -Recurse -File -Force | ForEach-Object {@{path=$_.FullName.Substring($payload.Length+1);sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}})
[IO.File]::WriteAllText((Join-Path $payload 'payload-manifest.json'),(ConvertTo-Json -InputObject $entries -Depth 3))
$bundle=Join-Path $root 'AltiumRLoader-1.0.1-bundle.zip'
# ZIP timestamps use the DOS date range (1980..2107). Some restored
# compiler/runtime files carry earlier dates. Write entries explicitly,
# using a fixed valid timestamp and including hidden files as well.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stream=[IO.File]::Open($bundle,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
try {
    $zip=New-Object System.IO.Compression.ZipArchive($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
    try {
        $stamp=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
        foreach($file in Get-ChildItem -LiteralPath $payload -Recurse -File -Force | Sort-Object FullName){
            if(($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0){throw "Reparse point refused: $($file.FullName)"}
            $name=$file.FullName.Substring($payload.Length+1).Replace('\','/')
            $entry=$zip.CreateEntry($name,[IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime=$stamp
            $inputStream=[IO.File]::OpenRead($file.FullName)
            try {
                $outputStream=$entry.Open()
                try {$inputStream.CopyTo($outputStream)} finally {$outputStream.Dispose()}
            } finally {$inputStream.Dispose()}
        }
    } finally {$zip.Dispose()}
} finally {$stream.Dispose()}
# Verify the actual archive entries, not only the staging files.
$check=[IO.Compression.ZipFile]::OpenRead($bundle)
try {
    $expected=@(Get-ChildItem -LiteralPath $payload -Recurse -File -Force)
    if($check.Entries.Count -ne $expected.Count){throw 'ZIP entry count mismatch.'}
    $sha=[Security.Cryptography.SHA256]::Create()
    try {
        foreach($file in $expected){
            $name=$file.FullName.Substring($payload.Length+1).Replace('\','/')
            $entry=$check.GetEntry($name)
            if($null -eq $entry -or $entry.Length -ne $file.Length){throw "ZIP entry missing or truncated: $name"}
            $inputStream=$entry.Open()
            try {$hash=[BitConverter]::ToString($sha.ComputeHash($inputStream)).Replace('-','')} finally {$inputStream.Dispose()}
            if($hash -ne (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash){throw "ZIP entry hash mismatch: $name"}
        }
    } finally {$sha.Dispose()}
} finally {$check.Dispose()}
# Bind the installer support directory to the exact payload manifest.
# Never overlay a different payload (including a rebuilt same version).
$payloadId=(Get-FileHash -LiteralPath (Join-Path $payload 'payload-manifest.json') -Algorithm SHA256).Hash.Substring(0,24).ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $stage 'PayloadId.iss'),('#define PayloadId "'+$payloadId+'"'+[Environment]::NewLine),[Text.Encoding]::ASCII)
& $Iscc ('/O'+$root) (Join-Path $stage 'Setup.iss')
if($LASTEXITCODE -ne 0){throw 'Inno Setup compilation failed.'}
$setup=Join-Path $root 'AltiumRLoader-1.0.1-Setup.exe'
if(!(Test-Path -LiteralPath $setup -PathType Leaf)){throw 'Setup.exe missing.'}
$lines=@($setup,$bundle)|ForEach-Object {((Get-FileHash -LiteralPath $_).Hash.ToLowerInvariant()+'  '+(Split-Path $_ -Leaf))}
[IO.File]::WriteAllLines((Join-Path $root 'SHA256SUMS.txt'),[string[]]$lines,[Text.Encoding]::ASCII)
Write-Host "Release candidate: $root"
Write-Host 'Not published. Review THIRD-PARTY and run installation acceptance first.'

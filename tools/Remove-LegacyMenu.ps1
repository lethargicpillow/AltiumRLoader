# Remove only the legacy AltiumLL registration inserted by AltiumLL_23.iss.
# Preview by default. Close Altium before applying. Libraries are untouched.
param([switch]$Apply, [string]$RcsPath)
$ErrorActionPreference = 'Stop'
if ($Apply -and (Get-Process X2 -ErrorAction SilentlyContinue)) {
    throw 'Close all Altium instances before applying.'
}
if ($RcsPath) {
    $paths = @((Resolve-Path -LiteralPath $RcsPath).Path)
} else {
    $paths = @(Get-ChildItem -LiteralPath (Join-Path $env:APPDATA 'Altium') -Directory -Filter 'Altium Designer *' |
        ForEach-Object { Join-Path $_.FullName 'DXP.RCS' } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
}
$insertion = "(?m)^[ \t]*Insertion[ \t]+[^\r\n]*\r?\n[ \t]*Link[ \t]+[^\r\n]*\bPLID='AltiumLL'[ \t]+End[ \t]*\r?\n[ \t]*End[ \t]*(?:\r?\n|$)"
$registration = "(?m)^[ \t]*PL[ \t]+AltiumLL[ \t]+(?=[^\r\n]*Command='ScriptingSystem:RunScript')(?=[^\r\n]*AltiumLL\.vbs>Prechecks)(?=[^\r\n]*Caption='Symbols \| Footprints \| 3D Models')[^\r\n]*[ \t]+End[ \t]*(?:\r?\n|$)"
foreach ($path in $paths) {
    if ([IO.Path]::GetFileName($path) -ine 'DXP.RCS') { throw 'Expected DXP.RCS.' }
    $bytes = [IO.File]::ReadAllBytes($path)
    $offset = 0
    # Lossless mapping for ANSI / UTF-8 without BOM; preserve original bytes.
    $enc = [Text.Encoding]::GetEncoding(28591)
    if ($bytes.Length -ge 2 -and $bytes[0] -eq 255 -and $bytes[1] -eq 254) {
        $enc = [Text.UnicodeEncoding]::new($false,$false,$true); $offset = 2
    } elseif ($bytes.Length -ge 2 -and $bytes[0] -eq 254 -and $bytes[1] -eq 255) {
        $enc = [Text.UnicodeEncoding]::new($true,$false,$true); $offset = 2
    } elseif ($bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191) {
        $offset = 3
    }
    $body = $enc.GetString($bytes,$offset,$bytes.Length-$offset)
    if ($body.Contains([char]0)) { Write-Warning "Unknown encoding: $path"; continue }
    $n = [regex]::Matches($body,$registration).Count
    $m = [regex]::Matches($body,$insertion).Count
    $next = [regex]::Replace([regex]::Replace($body,$insertion,''),$registration,'')
    if ($next -match "(?m)^\s*PL\s+AltiumLL\b|PLID\s*=\s*'AltiumLL'") {
        Write-Warning "Unrecognized remaining registration; untouched: $path"
        continue
    }
    Write-Host "$path : registrations=$n insertions=$m"
    if (!$Apply -or $next -ceq $body) { continue }
    if ($n -ne 1) { Write-Warning "Expected exactly one legacy registration; untouched: $path"; continue }
    $suffix = [Guid]::NewGuid().ToString('N')
    $temp = "$path.altiumll-$suffix.tmp"
    $backup = "$path.altiumll-$suffix.bak"
    try {
        $payload = $enc.GetBytes($next)
        $stream = [IO.File]::Open($temp,[IO.FileMode]::CreateNew)
        try {
            $stream.Write($bytes,0,$offset)
            $stream.Write($payload,0,$payload.Length)
        } finally { $stream.Dispose() }
        # Refuse to overwrite a file modified after reading.
        $now = [IO.File]::ReadAllBytes($path)
        if ([Convert]::ToBase64String($now) -cne [Convert]::ToBase64String($bytes)) {
            throw 'DXP.RCS changed during preview/apply.'
        }
        [IO.File]::Replace($temp,$path,$backup)
        Write-Host "Removed legacy menu. Backup: $backup"
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}
if (!$Apply) { Write-Host 'Preview only. Use -Apply -RcsPath <exact DXP.RCS> after checking the matching profile.' }

# AltiumRLoader 1.0

Native ECAD library loader for Altium Designer. Rust core and C# SDK host.

## Compatibility

Windows x64, Altium Designer 26.4.1.12 (the tested SDK/host version). Other Altium versions are not certified. The bundled SnapMagic browser helper is self-contained .NET 8; it requires Microsoft's WebView2 Runtime. Altium's own SDK assemblies are never redistributed.

## Installation

Download the binary Setup.exe and SHA256SUMS.txt from the release. Verify the SHA-256 before running. Close Altium and the browser helper. Run Setup and select the Altium installation folder under Program Files (not the System subfolder). The installer requires administrative permission only for installation/removal. Start Altium normally and open Panels > AltiumRLoader. The portable binary bundle includes Install.ps1 for manual installation/removal without Git, Cargo, .NET SDK or compilation. See RELEASE.md.

## Usage

- **Settings:** sign in to SamacSys, choose appearance, network routing and permanent archive folder. System proxy is the default; Direct bypasses application proxies; Manual accepts `http://host:port` or `socks5://host:port` without embedded credentials. Save applies to new requests and browser sessions. Test connection uses a public SamacSys preview without account credentials. Rust system mode supports static Windows/environment proxies; full PAC/WPAD and integrated proxy authentication are not guaranteed.
- **Components:** activate a saved SchDoc in a PCB project, search, select a component, inspect previews, click Add to design and place the symbol. Run ECO and verify pin mapping, PCB layers and STEP alignment before saving.
- **SamacSys:** primary provider. CB is interpreted by a typed Rust parser; the Altium SDK creates project-owned SchLib/PcbLib and embeds declared STEP. Source artifacts are retained by content hash.
- **SnapMagic:** reserve provider. Download Altium IntLib using the dedicated browser; then Add to design. Other download formats are not supported. Missing STEP and damaged supplier previews are not repaired.
- **EasyEDA/LCSC:** search only.
- **Help:** offline usage instructions, build identity and access to the log.

Offline catalog search, broader provider conversion, and support for other AD versions are not part of 1.0.

## Security and privacy

SamacSys credentials are kept in Windows Credential Manager, passed to the Rust worker via a private stdin pipe on login, never in arguments or settings files. The browser uses its own persistent WebView2 profile and password manager. Sign out or Forget sign-in removes the respective stored data. Uninstall preserves settings, credentials, browser profile, captures, archive and project libraries. See SECURITY.md for scope and residual risks.

## Developer build

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\native-host\Build.ps1
```

Requires Rust, .NET SDK and the actual installed Altium SDK. Historical probe directories are retained for development only; they are excluded from the release payload.

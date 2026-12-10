# AltiumRLoader

Native ECAD library loader for Altium Designer. Rust handles catalog access and CB parsing; a C# host uses Altium's native SDK to create and place components.

![AltiumRLoader interface](preview.png)

## Features

| Provider | Catalog search | Previews | Import |
| --- | --- | --- | --- |
| SamacSys / ComponentSearchEngine | Yes | Symbol, footprint, 3D when available | Native SchLib + PcbLib; embedded STEP when declared |
| SnapMagic | Yes | When supplied | Altium IntLib via the dedicated browser |
| EasyEDA / LCSC | Yes | Not supported | Not supported |

Source models downloaded from SamacSys are stored in a configurable, content-addressed archive. Generated libraries are attached to the active PCB project. Repeated acquisition of identical source data avoids duplicate archive entries. Offline catalog search is not implemented.

## Requirements

- Windows x64.
- Altium Designer **26.4.1.12**. The release installer enforces this version; other versions are not certified.
- Microsoft WebView2 Runtime for SnapMagic.
- A SamacSys account for its authenticated services.

The binary release includes the Rust worker, native host and self-contained .NET browser helper. Git, Cargo, a .NET SDK and compilation are not required to install it.

## Install

1. Download `AltiumRLoader-1.0.1-Setup.exe` and `SHA256SUMS.txt` from [Releases](https://github.com/lethargicpillow/AltiumRLoader/releases).
2. Compare the SHA-256 hash of Setup with the published checksum.
3. Close Altium and the SnapMagic browser helper. Run Setup and choose the Altium folder containing `X2.exe` (not its `System` subfolder).
4. Start Altium normally and open **Panels → AltiumRLoader**.

Alternatively, extract the binary bundle ZIP and run its `Install.ps1` from elevated Windows PowerShell, specifying the installed `System` directory:

```powershell
.\Install.ps1 -Action Install -AltiumSystem 'C:\Program Files\Altium\AD24\System'
```

The example installation path is not a requirement; choose the path of your installation. Remove a Setup installation through Windows Apps, or a manual installation using the same script with `-Action Remove`. Do not mix the two removal methods. The installer is unsigned.

## Use

**SamacSys:** Sign in through Settings. Activate a saved SchDoc in a PCB project, search for a part, select a result and click **Add to design**. Place the symbol, run ECO and inspect the resulting footprint and STEP alignment before saving.

**SnapMagic:** Select a result, click **Download**, and select Altium IntLib in the dedicated browser. Once capture completes, click **Add to design**. Other download formats are not imported. Missing STEP files and damaged provider previews are not repaired.

**EasyEDA / LCSC:** Search only.

Click any available preview to enlarge it. Help contains usage instructions, build identity and access to the diagnostic log.

## Settings

| Setting | Purpose |
| --- | --- |
| Appearance | Dark, Light or System |
| SamacSys account | Sign in and remember, sign out, or check authentication against SamacSys |
| Network: System | Default. Static Windows/environment proxy discovery in Rust; normal Windows proxy handling in WebView2 |
| Network: Direct | Bypass application proxies |
| Network: Manual | `http://host:port` or `socks5://host:port`; no credentials in the proxy URL |
| Test connection | Check a public SamacSys resource without account credentials |
| SamacSys archive | Choose or open the source archive |

Save network changes before using them. They apply to new requests and browser sessions. Full PAC/WPAD and integrated proxy authentication are not guaranteed in Rust. System VPN/TUN routing is independent of these settings.

Local application state is kept in `%LOCALAPPDATA%\AltiumRLoader`. The default archive is its `Archive` subfolder; generated libraries are under `Libraries\AltiumRLoader` in the project directory. SamacSys credentials are in Windows Credential Manager; SnapMagic uses a dedicated WebView2 profile. Uninstall preserves this user data and project libraries. See [SECURITY.md](SECURITY.md).

## Build from source

Requires Windows, Rust with the MSVC toolchain, .NET SDK and the actual Altium SDK assemblies installed with the supported version.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\native-host\Build.ps1
```

Use `-AltiumSystem` if Altium is installed elsewhere. The build runs Rust tests and compiles the browser and host. For packaging, install Inno Setup 6.4 or newer and follow the release guide (`release/RELEASE.md` in source; `RELEASE.md` in the binary bundle).

Source layout:

- `core/` — Rust providers, parser, credential vault, network routing and tests.
- `native-host/` — Altium SDK adapter, panel, build and deployment scripts.
- `browser-probe/` — production SnapMagic browser helper (historical directory/executable name).
- `release/` — binary packaging, installer and release procedure.

Binaries, caches, downloaded models, SDK assemblies and user data do not belong in the source repository.

## License

AltiumRLoader's original source code is licensed under the [GNU GPL v3](LICENSE) (GPL-3.0-only), with an [additional linking permission](LICENSE-NOTICE.md) for Altium Designer, its SDK and the required Microsoft runtime components. Personal and commercial use, modification, and redistribution are permitted under these terms. Distributed covered modifications must remain available under GPLv3. Third-party dependencies and supplier content retain their own licenses.

The project was informed by the earlier [Altium Library Loader](https://github.com/lethargicpillow/Altium-Library-Loader). AltiumRLoader is a separate native implementation.

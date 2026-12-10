# Build and release

Windows x64; Altium Designer 26.4.1.12. Run from the repository root with Altium closed.

## Build and package

```powershell
git pull origin main
powershell -NoProfile -ExecutionPolicy Bypass -File .\native-host\Build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\release\Package.ps1
```

Rust/MSVC, .NET SDK and the installed Altium SDK are development prerequisites. Inno Setup 6.4+ is required for packaging; specify `-Iscc <full path>` if not detected. No automatic installer download is performed. `Build.ps1 -AltiumSystem <path>` selects another installed SDK location.

The packager requires a clean tracked tree and matching build revision. It stages only compiled components, installation scripts, documentation, dependency lock/metadata and notices. It checks the ZIP entries against the staged files, builds Setup and writes SHA-256 sums in a new Downloads folder. No proprietary Altium DLL is distributed.

## Acceptance

- Run the production SamacSys symbol identity regression suite (included in Build.ps1), Rust tests and build against the installed SDK. On a suitable elevated Windows test machine run `native-host/tests/Deploy.Tests.ps1`.
- Check the exact release files, manifest, embedded build identity and dependency notices, including self-contained .NET runtime packs. Confirm no user data or Altium SDK binaries are included.
- Install/upgrade with Setup, check Help/build revision, then verify clean uninstall and reinstall. Ensure unrelated Altium files, per-user account, archive and projects remain unchanged.
- Upgrade from 1.0.0 with an older runtime DLL still in the legacy support build directory. The new installer must run from its own manifest-keyed payload directory, not the legacy build. Reinstall the same package and verify the removal script uses the same payload. For a negative control, an extra file in the active payload build must still cause a refusal before deployment; verify the exact PowerShell error appears in the Setup log.
- Setup and Control Panel uninstall logging are enabled. Setup uses a separate support directory for each payload manifest; previous support files are retained for Inno Setup's uninstall bookkeeping, not copied into the Altium installation. Do not delete unknown legacy files automatically.
- Verify account sign-in, online Check, sign-out and persistence; no secrets in argv, settings or logs.
- Test System, Direct and Manual HTTP/SOCKS5 including failed proxy; verify actual browser routing and retention of login. The connection test checks public SamacSys access, not all providers.
- Verify sequential SamacSys imports including TPS92692PWPR, MCP4728-E/UN and LM3429MH/NOPB, and reject mismatched symbol identities.
- Import SamacSys SMD/THT, missing/declared STEP, layer/coordinate correctness and cold PCB-server initialization; place and run ECO. Test SnapMagic IntLib, unavailable providers, cancellation and repeated archive acquisition.

The native host runs inside Altium. Tests and build alone are not runtime acceptance. A failed upgrade after removal may require reinstalling a previously trusted bundle; there is no transactional rollback.

## Binary bundle

Extract to a trusted directory and run from elevated Windows PowerShell:

```powershell
.\Install.ps1 -Action Install -AltiumSystem 'C:\Program Files\Altium\AD24\System'
.\Install.ps1 -Action Remove -AltiumSystem 'C:\Program Files\Altium\AD24\System'
```

Use Windows Apps to uninstall a Setup installation instead. Removal refuses changed or foreign installation files. User data is preserved.

## Historical development installations

The experimental Native Probe and old AltiumLL menu cleanup utility are no longer maintained in this tree. If needed, use their original scripts from [745d6c4](https://github.com/lethargicpillow/AltiumRLoader/tree/745d6c4ab50aa74c655c5a90988b39a1e7105dc8) and the original matching probe build. The current installer does not silently remove them or change DXP.RCS.

## Publish

After acceptance, create the release tag at the exact embedded build revision. Attach Setup.exe, bundle.zip and SHA256SUMS.txt. Ensure the exact corresponding source revision is available to binary recipients under GPLv3; keep the tag's source accessible and point to it from the release notes. The binary bundle includes LICENSE, LICENSE-NOTICE.md, SOURCE.txt and the resolved Cargo.lock. Do not upload the staging directory, credentials, profiles, logs, project files or SDK assemblies. The installer is unsigned unless separately Authenticode-signed. Do not publish a release as binary-ready before its binary assets are present.

The browser helper is pinned to .NET 8.0.34. Packaging requires the exact published runtime packs and their respective notices; the WindowsDesktop pack does not require a separate THIRD-PARTY-NOTICES file. .NET 8 is out of support; review this limitation and the applicable Microsoft redistribution terms before publication.

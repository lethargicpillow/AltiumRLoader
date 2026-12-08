# Release build (Windows x64)

Version 1.0.0. Run the developer build as your normal user, with Altium closed:

    git pull origin main
    powershell -NoProfile -ExecutionPolicy Bypass -File .\native-host\Build.ps1

Install Inno Setup 6.4+ separately from its official source if not already installed. No automatic download is performed. Then:

    powershell -NoProfile -ExecutionPolicy Bypass -File .\release\Package.ps1

Package.ps1 requires a matching build identity and clean tracked source tree. It produces a new directory under Downloads containing Setup.exe, a binary bundle ZIP, and SHA256SUMS.txt. The bundle requires no compilation. The bundled browser helper is self-contained; Microsoft WebView2 Runtime is an external prerequisite. No Altium SDK DLL is redistributed.

## Installation test

Verify checksums against the release. Close Altium and BrowserProbe. Run Setup on a test installation of AD 26.4.1.12. Confirm upgrade from the previous dev installation, launch Altium normally, check Help build identity, account settings, full SamacSys import and SnapMagic. Uninstall through Windows Apps and verify project files, credential vault, archive and profile remain unchanged. Reinstall and check again.

Manual binary bundle: extract to a trusted directory, then run in elevated Windows PowerShell:

    .\Install.ps1 -Action Install -AltiumSystem 'C:\Program Files\Altium\AD24\System'
    .\Install.ps1 -Action Remove -AltiumSystem 'C:\Program Files\Altium\AD24\System'

The manual installer refuses modified/foreign files rather than deleting them. A failed upgrade after removal may require reinstalling a previously trusted bundle; there is no transactional rollback in 1.0.

## Publication

Only create tag v1.0.0 and publish the release after successful local build, dependency-license review and install/uninstall acceptance. Upload Setup.exe, bundle ZIP and SHA256SUMS.txt. Do not upload user profiles, logs, project files or SDK assemblies. The release installer is unsigned unless separately signed; do not describe it as signed.

### Network acceptance

Verify Settings / Network in System, Direct and Manual modes. Test connection checks a public SamacSys preview, not account validity or SnapMagic browser routing. Verify real proxy traffic, failure without direct fallback in Manual, and browser login retention. PAC/WPAD and integrated proxy authentication are not guaranteed by the Rust client.

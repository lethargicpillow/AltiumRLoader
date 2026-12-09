# Security and privacy

## Credential boundary

- SamacSys: Windows-native keyring backend, no disk/mock fallback. Credential target AltiumRLoader/SamacSys/account; sign-out deletes only that entry. Login uses bounded stdin JSON, not argv, environment or a temporary file. The Rust credential password and raw JSON are zeroizing containers. C# managed strings and OS/process memory cannot be guaranteed to be erased immediately; this is not protection against malware running as the same Windows user.
- SnapMagic: dedicated per-user WebView2 profile; native browser password prompt, no password/cookie extraction and no host objects. Forget sign-in clears the profile; downloads are preserved. Browser subresources are handled by WebView2 and are not restricted to the top-level navigation allowlist.
- Provider HTTP: HTTPS only, default certificate verification and no automatic redirects for Rust clients. SamacSys Basic credentials are sent only to the fixed HTTPS API origin. Images use a separate unauthenticated client and provider-domain allowlist. System mode uses Windows static/environment proxy discovery in Rust and normal WebView2 system routing. PAC/WPAD and integrated proxy authentication are not guaranteed in Rust. Direct explicitly disables proxy discovery; Manual uses a validated HTTP or SOCKS5 endpoint without embedded credentials or direct fallback (SOCKS5 DNS is remote). Network configuration is per user, non-secret and never modifies global proxy settings. The selected proxy is an additional trust boundary; system trusted CA certificates remain authoritative. WebView2 inherited runtime/profile/debug argument overrides are removed from its process; administrator registry policies may still apply. Third-party sites are external trust boundaries.
- No raw response/stderr in UI diagnostics. Logs may contain component IDs, names, error messages and local paths. Never publish user logs, HARs, captures, profiles or archives.
- Downloaded CB is interpreted, not executed. Bounds, explicit commands and mapping/geometry checks are enforced. Native SDK parses imported CAD data; this is not a sandbox against malicious CAD files.

## Installation

- Only elevated installation/removal; application runs as normal user. Release installs only into a selected Altium System directory under Program Files, refuses reparse points, validates package hashes and existing installed manifest before removal. Does not touch licensing, SDK DLLs, DXP.RCS or unrelated plugin files.
- No credentials, profiles, captured components or project data in binary/source packages. No signing key is supplied: installer is unsigned unless separately Authenticode-signed. SHA-256 detects corruption against a trusted checksum; it is not publisher authentication.
- WebView2 Runtime must be installed; it is not silently downloaded or installed by Setup.
- User archives and project libraries remain on uninstall. Explicit account/profile removal is a separate user action.
- Supply chain: include the resolved Cargo.lock, dependency metadata and notices for Rust crates, WebView2 and both self-contained .NET runtime packs. Review redistribution terms before publishing. No proprietary Altium SDK binaries in the release. The package builder requires the published 8.0.34 runtime packs, a license for each, and the .NET Core third-party notices. All available package notices are preserved, together with references to Microsoft's Windows distribution licensing terms. A separate WindowsDesktop third-party notices file is not required when the package does not supply one.

## Reporting and limitations

Use the repository's private reporting channel for suspected credential disclosure or unsafe import behavior. Include the version and a sanitized reproducer. Do not send passwords, raw authenticated traffic or private project data.

The installer and importer are not security sandboxes. Only install trusted builds and import models from sources you trust. See the release checklist for required acceptance tests.

The self-contained browser helper uses .NET 8.0.34, the final servicing release of .NET 8. Microsoft support ended on 2026-11-10. This is a compatibility constraint, not a guarantee of security. Move the independently hosted browser helper to a supported .NET LTS in a subsequent tested update; Altium's embedded CLR is outside the plugin's control.

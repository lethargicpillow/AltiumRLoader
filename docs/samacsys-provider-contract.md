# SamacSys provider: compatibility and security contract

Status: design requirements, not implemented or live-tested. Legacy 2.3 was reported working by the user. Native probe was compiled and symbol placement tested in AD 26.4.1.12; PCB model resolution remains untested.

## Legacy source evidence

- [AltiumLL.vbs](https://github.com/lethargicpillow/Altium-Library-Loader/blob/main/userdocs/AltiumLL/AltiumLL.vbs), AppVersion 2.3: lines 76–119, 976–988, 1635–1653 write/read email and password as plain text in Documents/AltiumLL/AltiumLL.txt.
- [Login Security issue #3](https://github.com/lethargicpillow/Altium-Library-Loader/issues/3): user asks how extension login credentials are handled. No evidence of actual credential theft.
- Lines 1531–1590, 1659–1671, 1721–1733: HTTPS Basic authentication; login success body exactly OK; synchronous HTTP; CheckLogin before search and import.
- Lines 1284–1456, 2116–2148: model downloads, symbol variant, partner routing and search. Lines 2301–2490: JSON-derived fields PartCount, Parts, pid-prefixed part IDs, Manufacturer, PartNumber, Description, Symbol, Have3D, Image3D. Exact wire schema needs sanitized live fixtures.
- Lines 2630–2855, 2895–2931: separate public image downloads, including server-supplied 3D preview URL. Do not attach credentials to preview requests.
- Lines 1009–1197: CB command dispatch, PCB and schematic library creation, optional STEP and link/placement. Treat CB as untrusted data, not executable source.

## Initial wire compatibility

Initial authenticated origin fixed to https://ad.componentsearchengine.com (default search in 2.3). Other partner origins disabled until individually verified and explicitly allowed; do not derive an authenticated destination from an EPW file or API response.

- GET /ga/auth.txt? — Basic auth, expected OK.
- GET /ga/search.php?kws=<encoded>&v=1
- GET /ga/model.php?partID=<id>&st=4&lt=4&pi=2 — CB; optional ver=2 for Altium-style symbols.
- GET /ga/model.php?partID=<id>&pi=2&step=1&st=4&lt=4 — STEP.
- Public preview GET /symbol.php?partID=<id>, /footprint.php?partID=<id>. 3D preview origin must be checked independently; never forward credentials.
- Preserve four result categories and exact-match behavior. STEP absence must not prevent valid ECAD import.

These are observed legacy endpoints, not an official API specification. Verify authenticated compatibility with the user's legitimate account on their machine. Never request their password in chat.

## Mandatory credential and transport design

- Windows Credential Manager, per-user generic credential target scoped to AltiumRLoader/SamacSys. Remember password optional; session-only mode supported. Default do not persist until user opts in. No plaintext fallback if vault operations fail.
- Keep password input masked and clear it after use. Logout deletes saved credential and clears session-held credentials; do not prefill password from vault. No automatic legacy plaintext migration; inform user about legacy file and let them decide how to remove it.
- Keep credentials inside the provider boundary as far as practical; prefer Rust-owned vault and authenticated HTTP. If host must pass newly entered credentials to core, use in-process interface or private inherited stdin/pipe, never command-line arguments, environment variables, temp files or persistent JSON. Minimize copies and lifetime; zero mutable buffers where practical, without claiming guaranteed erasure of all managed/native memory.
- Build URLs from fixed origins and typed parameters. HTTPS only, validated certificates/hostname, no TLS bypass, no authenticated redirects initially. Separate authenticated and public-image clients; validate preview destinations and bound sizes/timeouts. No password sent to unrelated providers or telemetry.
- Basic header marked sensitive. No secrets, raw Authorization, proxy credentials, raw request/response dumps or secret-bearing URLs in logs, exceptions, settings, cache, support exports, tests or CI. Local account storage is not protection against malware running as the same Windows user or administrator; HTTP Basic requires usable credentials in memory during requests.
- Login explicitly checks auth endpoint. Reuse HTTP client/connections; subsequent search/download handles auth failure without a separate preflight on every request. Distinguish HTTP 401, 403, network, timeout, malformed body and provider error; don't silently delete credentials or retry indefinitely. Confirm live behavior before assuming all error semantics.
- Bounded async requests and cancellation; stale responses cannot overwrite selected item. HTTP status, content shape and size checked before cache or file generation. No raw server-supplied path names; safe filenames, typed CB parser and validated STEP.

## Release gates

Tests with synthetic credentials and mock server: unauthorized host, redirect, HTTPS downgrade, public preview auth isolation, log redaction, query encoding, malformed/oversize responses, auth failure and cancellation. Windows manual tests: vault save/restart/logout, session-only login, failed vault access with no plaintext fallback, review on-disk artifacts, live login/search/CB/STEP. Verify actual ECAD geometry and model link in AD separately. No real account credentials or proprietary downloaded models committed to Git.

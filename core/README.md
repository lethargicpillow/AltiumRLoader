# SamacSys provider probe 0.1.0

First implementation of the network boundary; not yet connected to Altium. Rust stable + Windows MSVC toolchain required. From repository root:

```powershell
cargo test --workspace
cargo run -p altiumrloader-core -- login --remember
cargo run -p altiumrloader-core -- search NE555DR
cargo run -p altiumrloader-core -- fetch PART_ID .\probe-output --step --altium-symbols
cargo run -p altiumrloader-core -- logout
```

Replace PART_ID with an actual numeric ID from search; choose a new directory and omit --step if there is no 3D model. Password is entered interactively, masked. Login without --remember validates without saving; search/fetch without a saved account prompts and validates, then uses credentials only for that invocation. --session ignores the saved account. Logout removes the saved credential. Never paste credentials, raw downloaded models or the old AltiumLL.txt into chat or Git.

Provider uses fixed HTTPS origin and exact observed 2.3 request parameters, disabled redirects, separate public preview client, bounded async requests, no proxy in this initial probe. Legacy User-Agent retained for compatibility. Public previews limited to symbol/footprint PNG signature validation; full image decoding and 3D preview later. No external telemetry.

Unit tests use synthetic responses only; schema, actual login, CB encoding, STEP and vault persistence still need live Windows validation. No automatic retries or repeated login preflight with a saved account. Download command saves raw diagnostic CB/STEP, not Altium libraries. Explicit --step requires successful STEP download; ECAD-only fetch works without it. No production parser, cache, partner domains, proxy support, UI or installer yet. Cargo.lock must be generated and committed after first dependency resolution.

## Multi-provider diagnostic search

```powershell
cargo run -p altiumrloader-core -- catalog-search easyeda NE555DR
cargo run -p altiumrloader-core -- catalog-search all NE555DR
cargo run -p altiumrloader-core -- easyeda-fetch C12345 .\easyeda-probe
```

Use an actual C-number from search. Source selection accepts samacsys, easyeda, comma-separated selections, or all. Results are grouped by source, with independent errors; no SamacSys login prompt during combined search (uses saved credential only). EasyEDA has no access to that credential. Unknown model availability remains null. EasyEDA first page only in combined search; raw JSON download is a probe, not conversion. Endpoints and fields independently implemented after examining [LibrarySearch ModelSearch.cs](https://github.com/a1659746547/LibrarySearch/blob/main/plugin/src/ModelSearch.cs) and [easyeda2altium api.rs](https://github.com/korbin/easyeda2altium/blob/main/src/easyeda/api.rs). These are unofficial APIs; live compatibility not established. Native panel checkboxes and actual ECAD conversion remain pending.

## SnapMagic experimental search

```powershell
cargo run -p altiumrloader-core -- catalog-search snapmagic NE555DR
cargo run -p altiumrloader-core -- catalog-search easyeda,snapmagic NE555DR
cargo run -p altiumrloader-core -- catalog-search all NE555DR
```

No SnapMagic account needed for this observed public search flow. It obtains an anonymous CSRF cookie from the login page and submits the search form to the same fixed HTTPS origin. No cookies persisted, no redirects, no CAPTCHA or access-control bypass. If denied or changed, the provider reports an independent error. Response schema is based on the public [datasheet-cli reference](https://github.com/akiselev/datasheet-cli/blob/master/apps/datasheet-cli/src/snapeda.rs) (inspected blob 75fa3c203a53f20e8330f1a84c59892357546cfe). Official partner API access is separately available by request at https://api.snapeda.com/get-api/. This is not a documented public API contract or a verified live response. Search flags are reported as unknown when absent, and the provider total is unknown. Maximum 100 displayed results; no automatic pagination.

Native Altium download probe:

```powershell
cargo run -p altiumrloader-core -- snapmagic-fetch 44432 .\snapmagic-probe
```

Prompts for a separate SnapMagic account, keeps password and session cookies only in memory, and accepts no redirects except a validated login response (not followed). No browser cookie extraction or persistence. Resolves model ID from unipart ID. Allows artifact download only from the exact observed HTTPS S3 bucket `snapeda.s3.amazonaws.com`; if the actual provider uses another host, report the generic error for further verification. Signed URL and cookies are never printed. Saves raw ZIP or CFB with fixed filename, capped at 64 MiB. No extraction, native library type detection, STEP verification, import, persistent login or server-side logout yet. Live compatibility is unverified. Do not forward SamacSys credentials to SnapMagic.

Download diagnostics now report only fixed classification labels and numeric IDs. The selected model ID is the search symbol ID from the exact unipart match, if available, otherwise the detail API model ID. This follows the resolution strategy observed in datasheet-cli, but is not yet verified for native Altium downloads. No automatic retry on rejection, no attempts to bypass restrictions. A fresh login and same-origin redirect do not alone prove access to a model. If the rejection is unclassified, compare with a manual browser download of the same part and format.

### Live SamacSys search schema diagnostic

After successful login, if catalog-search reports unexpected response format, run `altiumrloader-core samacsys-diagnose-search NE555DR` from the newly compiled worker. It uses the same fixed HTTPS endpoint and the existing credential vault, but reports only byte length, BOM, response kind, JSON parse position/category, known key types, numeric count, aggregate row shapes and parser status. It never writes raw response bodies, arbitrary remote keys, IDs, strings, credentials, or URLs. The parser remains unchanged until actual live evidence is collected. No deployment needed for this diagnostic: build/run the Rust executable from the repository.

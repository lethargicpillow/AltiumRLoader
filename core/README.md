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

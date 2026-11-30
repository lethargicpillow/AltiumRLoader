# Altium Library Loader — native host probe 0.1.0

Target: Altium Designer 26.4.1.12, .NET 8, Windows x64. Diagnostic source package; not a compiled release. No Rust, network access, credentials, or library generation in this stage.

## Build / test

1. Extract ZIP. In Windows PowerShell 5.1, cd to this directory and run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1`. The temporary process-only policy permits the local script; it does not change machine policy. Build references the installed Altium SDK DLLs, without copying them. If the runtime references differ or compilation fails, stop and return the output. SDK restore may use NuGet for .NET 8 targeting packs.
2. Save and close Altium. From administrator PowerShell in this directory run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Deploy.ps1 -Action Install`. It refuses to overwrite existing files. Keep this exact build directory for removal.
3. Start Altium. Open `Panels > AltiumLLNativeProbe`. On a saved disposable test schematic press `Read active document`; verify SCH and file name. If available, select an existing SchLib (with a known linked footprint, ideally already included in your test project or installed), enter exact symbol name and press `Place test symbol`; place manually on canvas and press Esc. Save/reopen and verify symbol and footprint link. No library is attached or modified by the probe. This manual selection is only a test fixture; not a requirement of final product. A toolbar shortcut is not implemented yet.
4. Report build output, panel/context result, actual placement result and log `%LOCALAPPDATA%\AltiumLLNativeProbe\probe.log` if present. The log includes local document paths; redact as necessary. Absence of log may indicate factory was never entered.
5. To remove, close Altium and run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Deploy.ps1 -Action Remove` elevated. Only the two installed files are removed, after verifying their hashes against the build. Log and any host-generated panel preferences are not removed.

## Reference / limitations

DXP integration signatures and .ins registration conventions verified against public LibrarySearch `plugin/src/Plugin.cs`, `plugin/LibrarySearch.ins.template`, `plugin/Build.Host.ps1`, `plugin/Install.ps1` (https://github.com/a1659746547/LibrarySearch). Probe is independently written using these interfaces. No third-party source or binaries bundled. Neither compilation against the proprietary local SDK nor execution in Altium could be tested in the authoring environment. A returned placement command is not proof of a placed component.

# Native panel integration gate

Separate from the previously validated AltiumLLNativeProbe. Windows x64, Altium 26 / .NET 8. Build in normal PowerShell, deploy in elevated PowerShell with Altium closed:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\native-host\Build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\native-host\Deploy.ps1 -Action Install
```

Open Panels > AltiumRLoader. Search for 444320402, select the Molex SnapMagic result, download in the real provider UI, close after capture. No credentials in arguments or panel. Workers run out of process. The browser uses a caller-generated capture ID and returns the original filename; the host checks the exact capture path, byte count and MPN filename, and hashes the result. This intentionally rejects otherwise valid models with differing filenames. Current provider source IDs reflect the existing Rust JSON protocol. Search errors remain separate per provider.

For an IntLib, activate a **test** SchDoc, verify the LibReference in the text field (initially MPN), and click Test placement. This tests the same command that worked for SchLib in the original host probe. IntLib command behavior and model linkage are NOT verified; no automatic installation or extraction, no claim of structural validation. Filename is not proof of component identity. The browser capture still requires user interaction. ZIP/LIA and individual library formats are retained but not placed. EasyEDA/SamacSys currently search only in this panel. Settings/Help are placeholders for the initial integration gate, not final UX. Persistent archive, exact symbol enumeration, PCB placement, full model validation, automatic placement after capture and account management remain pending.

To remove, close Altium and run Deploy.ps1 -Action Remove elevated. Install refuses existing files; removal verifies the installed manifest and does not touch the previous probe, captures, DXP.RCS or license.

SnapMagic uses a dedicated persistent WebView2 profile per Windows user. Sign in once, using the provider's Remember me option if available, then close and reopen the browser on another component to check session retention. Forget sign-in clears local browser data, not model captures. Password autosave stays disabled. Server expiry may still require a new login. For upgrades, build first, then Remove and Install with Altium closed; removal verifies the previous installed manifest, not the new build.

## IntLib project binding gate

The prior placement path passed an unregistered capture named model.intlib to Altium; symbol placement was reported successful, but ECO could not find the footprint. This change copies the original complete IntLib into Libraries/AltiumRLoader/SnapMagic/<unipart>/<SHA256>/<original filename> relative to the saved PCB project, checks for conflicts, attaches via DM_AddSourceDocument and verifies membership before placing. Uses the same DXP workspace/project access pattern as [LibrarySearch](https://github.com/a1659746547/LibrarySearch/blob/main/plugin/src/Plugin.cs); the IntLib-specific membership behavior still needs live AD26 verification. It does not repair previously placed components, alter footprint references or claim that a particular provider IntLib contains valid footprint data. Delete the old test instance, place a fresh one, save the project, run ECO and inspect the resulting footprint and 3D. If membership is not visible via DM_LogicalDocuments, the command stops before placement; inspect the project library list instead of treating command return as a success.

## UI revision 0.1.1

Dark default (Settings: Dark/Light/System), flexible search row and result grid, bottom navigation, three preview slots and enlarged image on click. SnapMagic static PNG pattern is observed in the two Molex HAR captures (444322001 and 444322402); other models may report unavailable. SamacSys symbol/footprint use existing public endpoints; SamacSys 3D and EasyEDA preview are not implemented. Preview requests cancel on selection changes. More information currently enabled for SnapMagic only. The existing project IntLib attachment and placement gate remain unchanged. The nested Capture type was renamed CapturedLibrary to avoid Control.Capture; WPF desktop framework is included with WinForms to resolve the WindowsBase reference conflict without suppression. Windows build and UI verification pending.

The persistent profile remains in its existing location. The Remember password checkbox is enabled by default in the dedicated browser; saving requires browser confirmation. No secrets read by the host. Clear with Forget sign-in, which also turns password autosave off. Server expiry may require submitting the prefilled login form again; no promise of automatic login.

## Upgrade and runtime identity

Build.ps1 stamps the Git HEAD into the native assembly's informational version and records the built DLL hash. After successful build, close Altium and BrowserProbe and run Update.ps1 in elevated PowerShell. It checks the completed build, removes the original Native Probe using its existing hash-verified removal procedure (requires the original matching probe build), removes the installed loader using its manifest, installs the new files, and checks hashes with Verify.ps1. An error stops the sequence; removal and installation are not an atomic rollback transaction. If the original probe build is missing or differs, stop and inspect the two files; do not rebuild merely to satisfy the old hash check. Verify.ps1 can also be run separately without admin to compare the main artifacts and see the actual last loaded assembly path, revision and MVID in host.log. Settings and the initial status display the revision. No Altium profile reset or login storage modifications. Windows/Altium runtime tests remain required.

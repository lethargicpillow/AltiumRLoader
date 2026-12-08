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

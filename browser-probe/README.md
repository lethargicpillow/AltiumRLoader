# SnapMagic browser compatibility probe

Separate Windows x64 process, deliberately not loaded into Altium until the WebView2 runtime and download flow are validated. Requires .NET 8 desktop runtime, SDK, and Microsoft Edge WebView2 Evergreen Runtime.

```powershell
dotnet build .\browser-probe\BrowserProbe.csproj -c Release
dotnet run --project .\browser-probe\BrowserProbe.csproj -c Release --no-build -- 'https://www.snapeda.com/parts/444320402/Molex/view-part/'
```

Sign in in the site's UI, return to the selected part using the button, select Altium, complete any normal challenge, and download. The probe captures one successful file to a unique directory under %LOCALAPPDATA%\AltiumRLoader\browser-probe\captures and prints a JSON record to the console. No script injection, token extraction, automated challenge handling, signed URL logging, arbitrary destination or archive extraction. Top-level navigation is restricted to snapeda.com/www.snapeda.com and the observed S3 host; third-party identity providers and new-window downloads may require a separately reviewed integration. The user-requested persistent browser profile is %LOCALAPPDATA%\\AltiumRLoader\\browser-probe\\profiles\\snapmagic (shared by subsequent downloads under the same Windows account). Password autosave is now opt-in at the browser's save-password prompt; the Remember password checkbox controls the browser manager (initially enabled), while general autofill remains disabled. No credentials extracted. WebView2 manages site cookies and storage; no credentials or cookie values are extracted or exported. Use the site’s Remember me option if offered. The provider may expire sessions or use session-only cookies, so persistence across process restarts must be tested. Forget sign-in clears local browser data and preferences, not downloaded models; it is not a server-side logout. Prior per-run InPrivate profile directories are untouched. ZIP/CFB/LIA signature checks are only preliminary, not safe library import validation. No Altium placement in this probe.

Use the previously verified Molex case as a control; repeat with NE555DR by Texas Instruments to evaluate the failing HTTP-only case. This is a compatibility gate, not the final UX. Do not copy the WebView2 dependencies into Altium's System directory. Next stage: connect browser helper to the native panel, validate package structure and import.

Forget sign-in also disables password autosave. Re-enable Remember password and accept the native save-password prompt to retain login fields if the provider expires its session. Profile location is unchanged across upgrades.

A successful capture now closes the helper automatically after flushing its JSON result. Failed downloads remain in the browser for retry; Reload reports navigation failure. The persistent profile and save-password setting are unchanged.

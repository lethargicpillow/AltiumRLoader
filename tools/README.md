# Legacy AltiumLL menu cleanup

The old Altium-Library-Loader installer AltiumLL_23.iss prepends a PL AltiumLL registration and single-link insertion blocks to %APPDATA%\Altium\Altium Designer {...}\DXP.RCS. The cleanup script recognizes only that structure and preserves the custom tree declaration, other commands, user libraries and original encoding. It does not uninstall the VBS loader.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Remove-LegacyMenu.ps1
```

Close Altium, choose the exact profile from the preview, then:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Remove-LegacyMenu.ps1 -Apply -RcsPath 'FULL PATH FROM PREVIEW'
```

A unique backup is created beside DXP.RCS via File.Replace. Restore that backup while Altium is closed if needed. Unknown registration layouts are not modified. The script has not been run on a live profile; preview first. No changes to license or Workspace settings.

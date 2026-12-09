#define AppVersion "1.0.0"
[Setup]
AppId=AltiumRLoader
AppName=AltiumRLoader
AppVersion={#AppVersion}
DefaultDirName={autopf}\AltiumRLoader
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputBaseFilename=AltiumRLoader-1.0.0-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=AltiumRLoader
CloseApplications=no
RestartApplications=no
[Files]
Source: "payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Code]
var
  TargetPage: TInputDirWizardPage;
  ExistingTarget: String;

// The support directory is fixed by DefaultDirName and checked again
// in PrepareToInstall. {app} is not initialized in InitializeWizard.
function TargetFile: String;
begin
  Result := ExpandConstant('{autopf}\AltiumRLoader\altium-target.txt');
end;

function ReadTarget(var Target: String): Boolean;
var
  Lines: TArrayOfString;
begin
  Result := False;
  Target := '';
  if not LoadStringsFromFile(TargetFile(), Lines) then Exit;
  if GetArrayLength(Lines) <> 1 then Exit;
  Target := Lines[0];
  Result := (Target <> '') and (Pos('"', Target) = 0);
end;

function WriteTarget(const Target: String): Boolean;
var
  Lines: TArrayOfString;
begin
  SetArrayLength(Lines, 1);
  Lines[0] := Target;
  Result := SaveStringsToUTF8File(TargetFile(), Lines, False);
end;

procedure InitializeWizard;
begin
  TargetPage := CreateInputDirPage(wpSelectDir, 'Altium Designer installation',
    'Choose the Altium Designer application folder',
    'Select the folder containing X2.exe. The System subfolder must contain the SDK.', False, '');
  TargetPage.Add('Altium Designer folder:');
  TargetPage.Values[0] := ExpandConstant('{autopf}\Altium\AD24');
  ExistingTarget := '';
  if FileExists(TargetFile()) then begin
    if not ReadTarget(ExistingTarget) then
      RaiseException('Existing Altium installation location is invalid.');
    TargetPage.Values[0] := ExistingTarget;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = TargetPage.ID then begin
    if not FileExists(AddBackslash(TargetPage.Values[0]) + 'X2.exe') then begin
      MsgBox('Select the Altium installation containing X2.exe.', mbError, MB_OK);
      Result := False;
    end else if (ExistingTarget <> '') and (CompareText(ExistingTarget, TargetPage.Values[0]) <> 0) then begin
      MsgBox('Uninstall the existing AltiumRLoader before selecting another Altium installation.', mbError, MB_OK);
      Result := False;
    end;
  end;
end;

function RunDeploy(const Action, Target: String): Boolean;
var
  Code: Integer;
  Params: String;
begin
  Params := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{app}\Install.ps1') + '" -Action ' + Action +
    ' -AltiumSystem "' + AddBackslash(Target) + 'System"';
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    Params, ExpandConstant('{app}'), SW_SHOW, ewWaitUntilTerminated, Code);
  if Result then Result := Code = 0;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    if not RunDeploy('Install', TargetPage.Values[0]) then
      RaiseException('AltiumRLoader installation failed. Check the PowerShell error and close Altium before retrying.');
    if not WriteTarget(TargetPage.Values[0]) then
      RaiseException('Could not save Altium installation location.');
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if CompareText(WizardDirValue, ExpandConstant('{autopf}\AltiumRLoader')) <> 0 then
    Result := 'The installer support directory must be under Program Files.';
  if Pos('"', TargetPage.Values[0]) <> 0 then Result := 'Invalid Altium path.';
  if (ExistingTarget <> '') and (CompareText(ExistingTarget, TargetPage.Values[0]) <> 0) then
    Result := 'Uninstall the previous installation first.';
end;

function InitializeUninstall: Boolean;
var
  Target: String;
begin
  Result := False;
  if not ReadTarget(Target) then begin
    MsgBox('Altium installation location is missing. No files removed.', mbError, MB_OK);
    Exit;
  end;
  if (Pos('"',Target) <> 0) or (not RunDeploy('Remove',Target)) then begin
    MsgBox('Removal refused. Close Altium and check the installation manifest. User data is unchanged.', mbError, MB_OK);
    Exit;
  end;
  DeleteFile(TargetFile());
  Result := True;
end;

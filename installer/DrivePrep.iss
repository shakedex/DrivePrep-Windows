; The installer. Made by scripts/build-installer.ps1, which gives it Version, Files and Out.
; For the whole PC, in Program Files: only there can nobody without permission swap the helper that erases drives.

#define Id "{7B6E1C1D-6C2B-4B7E-9A35-0D1D3B0F6A52}"

[Setup]
AppId={{#Id}
AppName=DrivePrep
AppVersion={#Version}
AppVerName=DrivePrep {#Version}
AppPublisher=shakedex
AppPublisherURL=https://github.com/shakedex/DrivePrep-Windows
AppSupportURL=https://github.com/shakedex/DrivePrep-Windows/issues
VersionInfoVersion={#Version}
DefaultDirName={autopf}\DrivePrep
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
CloseApplications=no
RestartApplications=no
WizardStyle=modern dynamic
SetupIconFile=..\src\DrivePrep\Assets\DrivePrep.ico
UninstallDisplayIcon={app}\DrivePrep.exe
UninstallDisplayName=DrivePrep
Compression=lzma2/max
SolidCompression=yes
OutputDir={#Out}
OutputBaseFilename=DrivePrep-{#Version}

[InstallDelete]
; Files of the version before, so that none is left mixed in with the new ones. The folder is always this one.
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.json"
Type: files; Name: "{app}\*.pri"
Type: files; Name: "{app}\*.winmd"
Type: files; Name: "{app}\DrivePrep*"

[Files]
Source: "{#Files}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
; The same ID as the app's own, or Windows shows none of its notifications.
Name: "{autoprograms}\DrivePrep"; Filename: "{app}\DrivePrep.exe"; AppUserModelID: "shakedex.DrivePrep"

[Run]
Filename: "{app}\DrivePrep.exe"; Description: "Open DrivePrep"; Flags: postinstall nowait skipifsilent runasoriginaluser
; After an update it opens again. Never with the installer's own rights.
Filename: "{app}\DrivePrep.exe"; Flags: nowait runasoriginaluser; Check: IsUpdate

[Messages]
SetupAppRunningError=DrivePrep is open. Quit it, then try again.
UninstallAppRunningError=DrivePrep is open. Quit it, then try again.

[Code]
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:update|0}') = '1';
end;

{ A drive may be in the middle of being erased. The files are never replaced under it. }
function IsClosed(Seconds: Integer; Words: String): Boolean;
var
  Waited: Integer;
begin
  Waited := 0;
  Result := True;
  while CheckForMutexes('Global\DrivePrep.InUse') do begin
    if Waited < Seconds * 1000 then begin
      Sleep(250);
      Waited := Waited + 250;
    end else if SuppressibleMsgBox(Words, mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then begin
      Result := False;
      Exit;
    end;
  end;
end;

function InitializeSetup: Boolean;
var
  Installed: String;
  There, Here: Int64;
begin
  Result := False;
  { The folder is cleared before installing, so it is never one that somebody else chose. }
  if ExpandConstant('{param:dir|}') <> '' then begin
    SuppressibleMsgBox('DrivePrep can only be installed in Program Files.', mbError, MB_OK, IDOK);
    Exit;
  end;
  if RegQueryStringValue(HKLM64, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Id}_is1', 'DisplayVersion', Installed)
    and StrToVersion(Installed, There) and StrToVersion('{#Version}', Here) and (ComparePackedVersion(There, Here) > 0) then begin
    SuppressibleMsgBox('DrivePrep ' + Installed + ' is installed, which is newer than {#Version}.', mbError, MB_OK, IDOK);
    Exit;
  end;
  if IsUpdate then
    Result := IsClosed(20, SetupMessage(msgSetupAppRunningError))   { it is just quitting }
  else
    Result := IsClosed(0, SetupMessage(msgSetupAppRunningError));
end;

function InitializeUninstall: Boolean;
begin
  Result := IsClosed(0, SetupMessage(msgUninstallAppRunningError));
end;

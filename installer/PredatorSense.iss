; Inno Setup script for PredatorSense Fan Control.
; Build with:  powershell -ExecutionPolicy Bypass -File build-installer.ps1
; (it publishes the app to artifacts\publish first and passes AppVersion).

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "PredatorSense Fan Control"
#define AppExe "PredatorSenseFanControl.exe"
#define PublishDir "..\artifacts\publish"

[Setup]
AppId={{7C1E2B54-6E0A-4F7D-9C3B-2A9E5D4F8B61}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
DefaultDirName={autopf}\PredatorSense
DefaultGroupName=PredatorSense
DisableProgramGroupPage=yes
PrivilegesRequired=admin
UsedUserAreasWarning=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\artifacts
OutputBaseFilename=PredatorSense-Setup-{#AppVersion}
SetupIconFile=..\src\PredatorSense.App\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; We stop the app ourselves (gracefully, so fans return to Auto) before files are replaced.
CloseApplications=no
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Start with Windows (in the tray, no UAC prompt)"; GroupDescription: "Startup:"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{group}\PredatorSense"; Filename: "{app}\{#AppExe}"
Name: "{group}\Uninstall PredatorSense"; Filename: "{uninstallexe}"
Name: "{autodesktop}\PredatorSense"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Parameters: "--register-startup"; Tasks: startup; Flags: runhidden waituntilterminated; StatusMsg: "Registering startup task..."
Filename: "{app}\{#AppExe}"; Parameters: "--unregister-startup"; Tasks: not startup; Flags: runhidden waituntilterminated
Filename: "{app}\{#AppExe}"; Description: "Launch PredatorSense now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\{#AppExe}"; Parameters: "--exit"; Flags: runhidden waituntilterminated; RunOnceId: "StopApp"
Filename: "{app}\{#AppExe}"; Parameters: "--unregister-startup"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveStartupTask"

[Code]
function IsAcerGamingWmiPresent(): Boolean;
var
  Locator, Service, Items: Variant;
begin
  Result := False;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Service := Locator.ConnectServer('.', 'root\WMI');
    Items := Service.ExecQuery('SELECT * FROM meta_class WHERE __CLASS = ''AcerGamingFunction''');
    Result := Items.Count > 0;
  except
    Result := False;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if not IsAcerGamingWmiPresent() then
    Result := MsgBox('This PC does not expose the Acer gaming WMI interface (AcerGamingFunction).' + #13#10 +
      'PredatorSense Fan Control is built for the Acer Predator Helios 300 (PH317-53) and will not work here.' + #13#10#13#10 +
      'Install anyway?', mbConfirmation, MB_YESNO) = IDYES;
end;

{ Ask an already-installed copy to exit gracefully (fans back to Auto) before upgrading. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExePath: String;
  ResultCode: Integer;
begin
  Result := '';
  ExePath := ExpandConstant('{app}\{#AppExe}');
  if FileExists(ExePath) then
    Exec(ExePath, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

{ Turbo (56 W) needs NBFC's ec-probe; it is not bundled. }
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and not WizardSilent() and
     not FileExists(ExpandConstant('{commonpf32}\NoteBook FanControl\ec-probe.exe')) and
     not FileExists(ExpandConstant('{commonpf64}\NoteBook FanControl\ec-probe.exe')) then
    MsgBox('Optional: the 56 W CPU Turbo mode uses NoteBook FanControl''s ec-probe, which is not installed.' + #13#10#13#10 +
           'To enable Turbo, install it with:' + #13#10 + '    winget install Hirschmann.NotebookFanControl' + #13#10 +
           'then disable its background service (NbfcService). Fan curves and profiles work without it.',
           mbInformation, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{userappdata}\PredatorSense');
    if DirExists(DataDir) and not UninstallSilent() then
      if MsgBox('Also delete your fan curves and game profiles?' + #13#10 + DataDir,
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;

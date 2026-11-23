; Inno Setup script for TS Dispatch. Build with build-installer.ps1 (needs Inno Setup 6).
; Installs for the current user only (no administrator rights).
#define AppName "TS Dispatch"
#ifndef AppVer
#define AppVer "1.0.0"
#endif

[Setup]
AppId={{7B2E5A94-3D1C-4E86-9F0A-C5D8B1A64E27}
AppName={#AppName}
AppVersion={#AppVer}
AppPublisher=kajotech
DefaultDirName={localappdata}\Programs\TS Dispatch
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
UninstallDisplayIcon={app}\TSDispatch.exe
OutputDir=Output
OutputBaseFilename=TSDispatchSetup-{#AppVer}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\Dispatch\Assets\TSDispatch.ico
WizardSmallImageFile=wizard-small-55.bmp,wizard-small-110.bmp
WizardImageFile=wizard-large-164.bmp,wizard-large-328.bmp
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
CloseApplicationsFilter=TSDispatch.exe
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\TS Dispatch"; Filename: "{app}\TSDispatch.exe"; Comment: "TS Dispatch"
Name: "{autodesktop}\TS Dispatch"; Filename: "{app}\TSDispatch.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\TSDispatch.exe"; Description: "Start TS Dispatch now"; Flags: nowait postinstall skipifsilent

[Code]
// Settings, the radio log and the downloaded speech model live in %APPDATA%\TS-Dispatch. Uninstalling keeps them.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
    MsgBox('Your settings, radio log and speech model were kept in' + #13#10 + ExpandConstant('{userappdata}\TS-Dispatch') + #13#10 + 'Delete that folder if you want them gone.', mbInformation, MB_OK);
end;

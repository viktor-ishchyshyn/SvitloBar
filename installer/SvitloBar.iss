#ifndef AppVersion
  #define AppVersion "1.0.1"
#endif
#ifndef PublishDir
  #define PublishDir "..\SvitloBar\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\release"
#endif
#ifndef OutputBaseName
  #define OutputBaseName "SvitloBar-Setup-v" + AppVersion
#endif

[Setup]
; Stable GUID for in-place upgrades over previous SvitloBar installations.
AppId={{7B6C3E18-9F42-4D5A-B3E1-8C4A2F9D10E7}
AppName=SvitloBar
AppVersion={#AppVersion}
AppVerName=SvitloBar {#AppVersion}
AppPublisher=SvitloBar
DefaultDirName={localappdata}\Programs\SvitloBar
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
SetupIconFile=..\SvitloBar\Resources\Icons\SvitloBar.ico
UninstallDisplayIcon={app}\SvitloBar.exe
UninstallDisplayName=SvitloBar
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=auto
; Match SingleInstanceMutexName in SvitloBar/App.xaml.cs so upgrades/uninstalls detect and close running instances.
AppMutex=Local\SvitloBar_SingleInstance_Mutex
CloseApplications=yes
CloseApplicationsFilter=SvitloBar.exe
RestartApplications=no

[Languages]
Name: "ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
ukrainian.RemoveUserDataPrompt=Видалити також локальні налаштування та кеш графіків у %LocalAppData%\SvitloBar?
english.RemoveUserDataPrompt=Also remove local settings and cached schedules in %LocalAppData%\SvitloBar?

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\SvitloBar.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\SvitloBar"; Filename: "{app}\SvitloBar.exe"; AppUserModelID: "SvitloBar.App"
Name: "{autodesktop}\SvitloBar"; Filename: "{app}\SvitloBar.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\SvitloBar.exe"; Flags: nowait skipifnotsilent; Check: IsAppUpdate
Filename: "{app}\SvitloBar.exe"; Description: "{cm:LaunchProgram,SvitloBar}"; Flags: nowait postinstall skipifsilent

[Code]
function IsAppUpdate: Boolean;
begin
  Result := ExpandConstant('{param:SVITLOBARUPDATE|0}') = '1';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  UserDataDir: string;
begin
  if CurUninstallStep = usUninstall then
  begin
    // Remove HKCU autostart entry created by AutostartService and HKCU Toast AUMID metadata.
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'SvitloBar');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\AppUserModelId\SvitloBar.App');
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    UserDataDir := ExpandConstant('{localappdata}\SvitloBar');
    if (not UninstallSilent) and DirExists(UserDataDir) then
    begin
      if MsgBox(ExpandConstant('{cm:RemoveUserDataPrompt}'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(UserDataDir, True, True, True);
      end;
    end;
  end;
end;

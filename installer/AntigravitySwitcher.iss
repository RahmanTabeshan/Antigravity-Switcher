#ifndef MyAppVersion
  #define MyAppVersion "1.22.1"
#endif

#define MyAppName "Antigravity Switcher"
#define MyAppPublisher "Rahman Tabeshan"
#define MyAppURL "https://github.com/RahmanTabeshan/Antigravity-Switcher"
#define MyAppExeName "Antigravity Switcher.exe"

[Setup]
AppId={{8D6E4A21-3E77-4A43-B45F-2F1E8B93D104}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
VersionInfoVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup
MinVersion=10.0
AppMutex=Local\AntigravitySwitcher.SingleInstance
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\release
OutputBaseFilename=Antigravity-Switcher-Setup-{#MyAppVersion}
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter={#MyAppExeName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Additional shortcuts:"
Name: "installplugin"; Description: "Add optional shortcut plugin inside &Antigravity"; GroupDescription: "Antigravity integration:"; Flags: unchecked

[Files]
Source: "..\Antigravity Switcher.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.en.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--install-plugin"; Flags: runhidden waituntilterminated; Tasks: installplugin
Filename: "{app}\{#MyAppExeName}"; Parameters: "--install-plugin"; Flags: runhidden waituntilterminated; Check: ShouldAutoUpdatePlugin
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Flags: nowait skipifnotsilent; Check: ShouldRelaunchSilent

[UninstallRun]
; Note: Inno Setup executes [UninstallRun] only during full uninstall, not during in-place upgrades.
Filename: "{app}\{#MyAppExeName}"; Parameters: "--uninstall-plugin"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "RemoveAgyPlugin"

[Code]
// Strictly per-user install (PrivilegesRequired=lowest), so USERPROFILE always matches the installing user.
function InitializeSetup(): Boolean;
var
  AdminUninstallKey: String;
begin
  Result := True;
  AdminUninstallKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8D6E4A21-3E77-4A43-B45F-2F1E8B93D104}_is1';
  if (not WizardSilent) and RegKeyExists(HKLM, AdminUninstallKey) then
  begin
    MsgBox(
      'An older per-machine (administrator) installation of Antigravity Switcher was detected.'#13#10 +
      'This version installs per-user under your profile without requiring admin privileges.'#13#10#13#10 +
      'After installation completes, you can remove the older copy from Windows Apps & Features if needed.',
      mbInformation, MB_OK
    );
  end;
end;

function ShouldAutoUpdatePlugin(): Boolean;
var
  UserProf: String;
  ManifestPath: String;
begin
  Result := False;
  if WizardIsTaskSelected('installplugin') then
    Exit;
  UserProf := GetEnv('USERPROFILE');
  if UserProf = '' then
    Exit;
  ManifestPath := UserProf + '\.gemini\config\plugins\account-switcher\plugin.json';
  Result := FileExists(ManifestPath);
end;

function ShouldRelaunchSilent(): Boolean;
begin
  Result := (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;

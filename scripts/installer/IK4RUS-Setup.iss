; IK4RUS Desktop V1.0 — Windows x64 Setup Installer Script (Inno Setup 6)
; Prepared in Phase 16-20 packaging prep. Compile only after Phases 18-19 verification passes.
;
; Implements V1_OWNER_SPEC.md Section 22:
;   - IK4RUS visual identity & clean wizard UI (Turkish & English)
;   - Per-user install by default (zero mandatory Admin elevation; user can choose install path)
;   - Optional Desktop shortcut (unchecked or user choice)
;   - Optional Autostart on Windows sign-in (HKCU Run, strictly opt-in)
;   - Seamless upgrade preserving existing user settings in %LocalAppData%\IK4RUS\Desktop
;   - Clean uninstall with explicit prompt to keep or delete user settings/data
;   - Honest unsigned binary notice (no attempt to spoof signing or hide Windows SmartScreen)

#ifndef SourceDistDir
  #define SourceDistDir "..\..\dist\IK4RUS-Desktop-V1.0-win-x64"
#endif
#ifndef OutputVersionTag
  #define OutputVersionTag "V1.0"
#endif

#define MyAppName "IK4RUS Desktop"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "IK4RUS"
#define MyAppExeName "IK4RUS.Desktop.exe"

[Setup]
AppId={{7E6B1E60-4B1C-4E12-B6E9-2B9E94F9A100}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#OutputVersionTag}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\IK4RUS Desktop
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\..
OutputBaseFilename=IK4RUS-Desktop-{#OutputVersionTag}-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
DisableWelcomePage=no
DirExistsWarning=no
CloseApplications=yes
RestartApplications=no
UninstallDisplayIcon={app}\{#MyAppExeName}
VersionInfoVersion=1.0.0.0
VersionInfoProductName=IK4RUS Desktop
VersionInfoDescription=IK4RUS Desktop V1.0 Personal Desktop Environment (Unsigned Local Build)

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
turkish.UnsignedNotice=Bilgilendirme: Bu kurulum paketi yerel olarak derlenmiş, kod imzalama sertifikası içermeyen bir sürümdür. Windows SmartScreen güvenlik uyarısı gösterebilir.
english.UnsignedNotice=Notice: This installer is a locally built unsigned package without a commercial code-signing certificate. Windows SmartScreen may display a standard warning.
turkish.TaskDesktopIcon=Masaüstü kısayolu oluştur
english.TaskDesktopIcon=Create a desktop shortcut
turkish.TaskAutostart=Windows açılışında otomatik başlat (isteğe bağlı, HKCU)
english.TaskAutostart=Start automatically when Windows starts (optional, HKCU)
turkish.KeepDataQuestion=IK4RUS Desktop kullanıcı ayarlarınızı, temalarınızı ve yerel verilerinizi (%LocalAppData%\IK4RUS\Desktop) silmek istiyor musunuz?%n%n• 'Hayır' seçerseniz ayarlarınız korunur (önerilen).%n• 'Evet' seçerseniz tüm yerel kullanıcı verileri kalıcı olarak silinir.
english.KeepDataQuestion=Do you want to delete your IK4RUS Desktop settings, themes, and local data (%LocalAppData%\IK4RUS\Desktop)?%n%n• Choose 'No' to keep your settings (recommended).%n• Choose 'Yes' to permanently remove all local user data.

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "{cm:TaskAutostart}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDistDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "data\*,*.tmp,settings.json,*.dpapi"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\IK4RUS Verify"; Filename: "{app}\IK4RUS-Verify.exe"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Opt-in per-user autostart only (never HKLM, cleanly removed on uninstall)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "IK4RUS.Desktop"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent unchecked

[UninstallDelete]
; Clean up optional Explorer context menu HKCU verbs if user enabled them inside Settings
Type: filesandordirs; Name: "{app}\logs"

[Code]
procedure InitializeWizard;
begin
  WizardForm.WelcomeLabel2.Caption := WizardForm.WelcomeLabel2.Caption + #13#10#13#10 + CustomMessage('UnsignedNotice');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: string;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { Remove any optional HKCU Explorer context menus created by IK4RUS Desktop }
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\IK4RUS.AddToShelf');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shell\IK4RUS.AddToShelf');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\IK4RUS.QuickPreview');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\SystemFileAssociations\image\shell\IK4RUS.SetWallpaper');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\SystemFileAssociations\.iktheme\shell\IK4RUS.OpenTheme');
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'IK4RUS.Desktop');

    { Explicit keep vs delete choice for user settings and local data }
    DataDir := ExpandConstant('{localappdata}\IK4RUS\Desktop');
    if DirExists(DataDir) then
    begin
      if MsgBox(CustomMessage('KeepDataQuestion'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
      end;
    end;
  end;
end;

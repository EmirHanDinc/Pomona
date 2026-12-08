; VM Manager kurulum dosyası. Derlemek için: installer\build.ps1
; Kullanıcıya özel kurar (yönetici izni istemez). Kaldırma; ayarlara, günlüklere,
; indirilen bileşenlere ve sanal makinelere dokunmaz.

#ifndef AppVersion
  #define AppVersion "0.1.2"
#endif

[Setup]
AppId={{7C1F4E0B-5B1E-4C53-9E5E-1D2B8A6F3C41}
AppName=VM Manager
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\VMManager
DefaultGroupName=VM Manager
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=VMManager-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\VMManager.exe

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\dist\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\VM Manager"; Filename: "{app}\VMManager.exe"
Name: "{userdesktop}\VM Manager"; Filename: "{app}\VMManager.exe"; Tasks: desktopicon

[Registry]
; Programın Ayarlar ekranından eklenebilen "Windows açılışında başlat" kaydı kaldırılırken silinir.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "VMManager"; ValueType: none; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\VMManager.exe"; Description: "{cm:LaunchProgram,VM Manager}"; Flags: nowait postinstall skipifsilent

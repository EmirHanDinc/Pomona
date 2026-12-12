; Pomona kurulum dosyası. Derlemek için: installer\build.ps1
; Kullanıcıya özel kurar (yönetici izni istemez). Kaldırma; ayarlara, günlüklere,
; indirilen bileşenlere ve sanal makinelere dokunmaz.

#ifndef AppVersion
  #define AppVersion "0.11.1"
#endif

[Setup]
AppId={{7C1F4E0B-5B1E-4C53-9E5E-1D2B8A6F3C41}
AppName=Pomona
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\Pomona
DefaultGroupName=Pomona
; Eski addaki Başlat menüsü klasörü yeniden kullanılmaz.
UsePreviousGroup=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=Pomona-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\Pomona.exe
SetupIconFile=..\Pomona\pomona.ico

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; Eski adla (VM Manager) kurulmuş sürümün program dosyaları ve kısayolları.
Type: files; Name: "{app}\VMManager.exe"
Type: files; Name: "{app}\VMManager.dll"
Type: files; Name: "{app}\VMManager.deps.json"
Type: files; Name: "{app}\VMManager.runtimeconfig.json"
Type: files; Name: "{userdesktop}\VM Manager.lnk"
Type: files; Name: "{userprograms}\VM Manager\VM Manager.lnk"
Type: dirifempty; Name: "{userprograms}\VM Manager"

[Files]
Source: "..\dist\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; AppUserModelID: makine penceresi görev çubuğunda Pomona ile aynı simgede toplanır.
Name: "{group}\Pomona"; Filename: "{app}\Pomona.exe"; AppUserModelID: "Pomona.App"
Name: "{userdesktop}\Pomona"; Filename: "{app}\Pomona.exe"; AppUserModelID: "Pomona.App"; Tasks: desktopicon

[Registry]
; Programın Ayarlar ekranından eklenebilen "Windows açılışında başlat" kaydı kaldırılırken silinir.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Pomona"; ValueType: none; Flags: dontcreatekey uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "VMManager"; ValueType: none; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\Pomona.exe"; Description: "{cm:LaunchProgram,Pomona}"; Flags: nowait postinstall skipifsilent

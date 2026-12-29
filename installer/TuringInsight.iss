#ifndef ReleaseVersion
  #error ReleaseVersion must be provided by scripts/build-installer.ps1
#endif
#ifndef Revision
  #error Revision must be provided by scripts/build-installer.ps1
#endif
#ifndef FileVersion
  #error FileVersion must be provided by scripts/build-installer.ps1
#endif
#ifndef PayloadDir
  #error PayloadDir must be provided by scripts/build-installer.ps1
#endif
#ifndef OutputDir
  #error OutputDir must be provided by scripts/build-installer.ps1
#endif
#ifndef SetupBaseName
  #error SetupBaseName must be provided by scripts/build-installer.ps1
#endif
#ifndef IconFile
  #error IconFile must be provided by scripts/build-installer.ps1
#endif

[Setup]
AppId={{8DEDCE55-66AA-44AB-A7C2-05C2E0AAB98C}
AppName=图灵洞见 / TuringInsight
AppVersion={#ReleaseVersion}
AppVerName=图灵洞见 / TuringInsight {#ReleaseVersion} ({#Revision})
AppPublisher=TuringInsight contributors
VersionInfoVersion={#FileVersion}
VersionInfoProductTextVersion={#ReleaseVersion}+{#Revision}
DefaultDirName={localappdata}\Programs\TuringInsight
DefaultGroupName=图灵洞见 TuringInsight
UninstallDisplayIcon={app}\TuringInsight.exe
UninstallDisplayName=图灵洞见 / TuringInsight
OutputDir={#OutputDir}
OutputBaseFilename={#SetupBaseName}
SetupIconFile={#IconFile}
LicenseFile={#PayloadDir}\LICENSE
WizardStyle=modern
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=no
DisableReadyPage=no
AllowNoIcons=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.17763
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
CloseApplicationsFilter=TuringInsight.exe,TuringInsight.Agent.exe,turing_daemon.exe,turing_hud.exe
RestartApplications=no
AppMutex=Local\TuringInsight.UI.v1,Local\TuringInsight.Daemon.v1

[Languages]
Name: "chinesesimplified"; MessagesFile: "Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "Languages\LICENSE"; DestDir: "{app}\LICENSES"; DestName: "Inno-Setup-Chinese-Translation-MIT.txt"; Flags: ignoreversion

[Icons]
Name: "{group}\图灵洞见 TuringInsight"; Filename: "{app}\TuringInsight.exe"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,图灵洞见 TuringInsight}"; Filename: "{uninstallexe}"; IconFilename: "{app}\TuringInsight.exe"
Name: "{autodesktop}\图灵洞见 TuringInsight"; Filename: "{app}\TuringInsight.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\TuringInsight.exe"; Description: "{cm:LaunchProgram,图灵洞见 TuringInsight}"; Flags: postinstall nowait skipifsilent unchecked

[UninstallDelete]
Type: filesandordirs; Name: "{app}\Tools"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "TuringInsight"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "TuringInsightDaemon"; Flags: uninsdeletevalue dontcreatekey

; Instalador do Turbo (Inno Setup 6). Gerado por tools\release.ps1, que passa a versao em /DAppVersion.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{6F2C1E84-3B7A-4D55-9C0E-7A41D2B8E913}
AppName=Turbo
AppVersion={#AppVersion}
AppPublisher=Projeto de estudo
DefaultDirName={autopf}\Turbo
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\Turbo.exe
UninstallDisplayName=Turbo
OutputDir=..\dist
OutputBaseFilename=Turbo-Setup-{#AppVersion}
SetupIconFile=..\src\Turbo.App\Assets\turbo.ico
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Turbo"; Filename: "{app}\Turbo.exe"
Name: "{autodesktop}\Turbo"; Filename: "{app}\Turbo.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Turbo.exe"; Description: "{cm:LaunchProgram,Turbo}"; Flags: nowait postinstall skipifsilent shellexec

[UninstallRun]
; A limpeza agendada aponta para o executavel instalado: sai junto com o app.
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Turbo\Limpeza"" /F"; Flags: runhidden; RunOnceId: "RemoverLimpezaAgendada"

#ifndef AppVersion
  #define AppVersion "2.0.0"
#endif

[Setup]
AppId={{B7E1B0C4-3C0B-4F52-9A58-6A3B2D5C7E11}
AppName=Power Meter
AppVersion={#AppVersion}
AppPublisher=Mostafa Okhrais
AppPublisherURL=https://github.com/MostafaOkhrais/PowerMeter
DefaultDirName={autopf}\PowerMeter
DefaultGroupName=Power Meter
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=PowerMeter-Setup
SetupIconFile=..\src\PowerMeter.App\app.ico
UninstallDisplayIcon={app}\PowerMeter.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
AppMutex=Local\PowerMeter.App

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "..\publish\PowerMeter.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Power Meter"; Filename: "{app}\PowerMeter.exe"
Name: "{autodesktop}\Power Meter"; Filename: "{app}\PowerMeter.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PowerMeter.exe"; Description: "Start Power Meter"; Flags: nowait postinstall skipifsilent shellexec

[UninstallRun]
Filename: "schtasks.exe"; Parameters: "/Delete /TN PowerMeter /F"; Flags: runhidden; RunOnceId: "RemoveAutostart"

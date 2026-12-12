#ifndef AppVersion
  #define AppVersion "1.2.0"
#endif

[Setup]
AppId={{7E2A4C1B-9D3F-4B6A-A1C5-3F8E2D9B6C47}
AppName=Power Meter
AppVersion={#AppVersion}
AppPublisher=Mostafa
AppPublisherURL=https://github.com/MostafaOkhrais/PowerMeter
DefaultDirName={localappdata}\Programs\PowerMeter
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
OutputDir=..\dist
OutputBaseFilename=PowerMeter-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
LicenseFile=..\LICENSE

[Languages]
#if FileExists(CompilerPath + "Languages\Arabic.isl")
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"
#endif
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"
Name: "startup"; Description: "تشغيل العداد مع ويندوز"

[Files]
Source: "..\dist\PowerMeter\*"; DestDir: "{app}"; Excludes: "INSTALL.bat,START-HERE.html"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Power Meter"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\run-hidden.vbs"""; WorkingDir: "{app}"
Name: "{userdesktop}\Power Meter"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\run-hidden.vbs"""; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{userstartup}\Power Meter"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\run-hidden.vbs"""; WorkingDir: "{app}"; Tasks: startup

[Run]
Filename: "{sys}\wscript.exe"; Parameters: """{app}\run-hidden.vbs"""; WorkingDir: "{app}"; Flags: nowait postinstall; Description: "تشغيل Power Meter"
Filename: "http://127.0.0.1:8765"; Flags: shellexec nowait postinstall; Description: "فتح اللوحة"

[UninstallRun]
Filename: "{cmd}"; Parameters: "/c ""{app}\STOP.bat"""; Flags: runhidden; RunOnceId: "StopMeter"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  if FileExists(ExpandConstant('{app}\STOP.bat')) then
  begin
    Exec(ExpandConstant('{cmd}'), '/c ""' + ExpandConstant('{app}\STOP.bat') + '""', '', SW_HIDE, ewWaitUntilTerminated, Code);
    Sleep(4000);
  end;
  Result := '';
end;

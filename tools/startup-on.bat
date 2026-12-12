@echo off
chcp 65001 >nul
set "TARGET=%~dp0..\run-hidden.vbs"
powershell -NoProfile -Command "$t=(Resolve-Path $env:TARGET).Path; $lnk=Join-Path ([Environment]::GetFolderPath('Startup')) 'PowerMeter.lnk'; $s=(New-Object -ComObject WScript.Shell).CreateShortcut($lnk); $s.TargetPath=$t; $s.WorkingDirectory=Split-Path $t; $s.Save(); Write-Host ' [OK] Will start with Windows.'"
if not "%1"=="/silent" pause

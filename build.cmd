@echo off
rem Builds dist\RdpWhitelist.exe and dist\RdpWhitelist-Setup.exe. Use "build.cmd noinstaller" to skip the installer.
setlocal
cd /d "%~dp0"
if not exist dist mkdir dist
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /warnaserror+ /target:winexe /platform:x64 /optimize+ ^
  /win32manifest:app.manifest /win32icon:assets\app.ico /out:dist\RdpWhitelist.exe ^
  /r:System.ServiceProcess.dll /r:Microsoft.CSharp.dll src\*.cs || exit /b 1
if "%~1"=="noinstaller" exit /b 0
for %%V in (7 6) do for %%D in ("%LOCALAPPDATA%\Programs" "%ProgramFiles%" "%ProgramFiles(x86)%") do (
  if not defined ISCC if exist "%%~D\Inno Setup %%V\ISCC.exe" set "ISCC=%%~D\Inno Setup %%V\ISCC.exe"
)
if not defined ISCC (
  echo Inno Setup 6.3 or later was not found: https://jrsoftware.org/isinfo.php
  exit /b 1
)
"%ISCC%" /Q installer.iss

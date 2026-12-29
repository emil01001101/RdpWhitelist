@echo off
rem test.cmd        unit tests; needs internet access, changes nothing on the system
rem test.cmd live   real blocking on a temporary port; needs an elevated prompt, never touches the RDP port
setlocal
cd /d "%~dp0"
if not exist dist mkdir dist
set "NAME=UnitTests"
if "%~1"=="live" set "NAME=LiveTests"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /main:%NAME% /out:dist\%NAME%.exe ^
  /r:System.ServiceProcess.dll /r:Microsoft.CSharp.dll src\*.cs tests\%NAME%.cs || exit /b 1
dist\%NAME%.exe %2

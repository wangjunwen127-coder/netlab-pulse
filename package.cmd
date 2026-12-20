@echo off
setlocal
cd /d "%~dp0"
set "compiler=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not exist "%compiler%" set "compiler=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist "%compiler%" (
  echo Inno Setup 6 is required.
  exit /b 1
)
set "scanner=%ProgramFiles%\Windows Defender\MpCmdRun.exe"
if not exist "%scanner%" (
  echo Microsoft Defender command line utility is required for local release checks.
  exit /b 1
)
call build.cmd stage
if errorlevel 1 exit /b 1
"%scanner%" -Scan -ScanType 3 -File "%CD%\RobloxAccelerator.next.exe"
if errorlevel 1 exit /b 1
"%compiler%" /DSourceExe=RobloxAccelerator.next.exe "installer\NetLab.iss"
if errorlevel 1 exit /b 1
"%scanner%" -Scan -ScanType 3 -File "%CD%\dist"
if errorlevel 1 exit /b 1
echo Package built. Verify installation and run a post-launch scan before distribution.
exit /b 0

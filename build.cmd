@echo off
setlocal
cd /d "%~dp0"
set "target=RobloxAccelerator.exe"
if /i "%~1"=="stage" set "target=RobloxAccelerator.next.exe"
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /win32icon:icon-ok.ico /win32manifest:NetLab.manifest /out:%target% /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.ServiceProcess.dll /r:Microsoft.Web.WebView2.Core.dll /r:Microsoft.Web.WebView2.WinForms.dll /resource:index.html,index.html /resource:Aurora.png,Aurora.png /r:System.Security.dll NetLab.cs Engine.cs Standalone.cs
exit /b %errorlevel%


#define Title "NetLab · Roblox 加速器"
#ifndef SourceExe
  #define SourceExe "RobloxAccelerator.exe"
#endif
[Setup]
AppId={{DB39E435-4244-4A20-8833-9018F8D4285A}
AppName={#Title}
AppVersion=0.2.1-preview
AppVerName={#Title} 预览版 v0.2.1
AppPublisher=NetLab
VersionInfoVersion=0.2.1.0
VersionInfoProductVersion=0.2.1.0
VersionInfoDescription=NetLab · Roblox 加速器 预览版 v0.2.1
VersionInfoProductName=NetLab Roblox Accelerator
VersionInfoTextVersion=0.2.1-preview
DefaultDirName={localappdata}\Programs\NetLab Roblox Accelerator
DefaultGroupName=NetLab
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableDirPage=no
AllowNoIcons=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
OutputDir=..\dist
OutputBaseFilename=NetLab-Roblox-Accelerator-v0.2.1-Preview-Full-x64-Setup
SetupIconFile=..\icon-ok.ico
UninstallDisplayIcon={app}\RobloxAccelerator.exe
WizardStyle=modern
Compression=lzma2/normal
SolidCompression=yes
CloseApplications=no
RestartApplications=no
SetupLogging=yes
AppMutex=Local\NetLab.Roblox.Installed.01

[Languages]
Name: "zhcn"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Messages]
zhcn.WelcomeLabel1=安装 NetLab Roblox 加速器%n预览版 v0.2.1
zhcn.WelcomeLabel2=独立完整版包含 Mihomo、Wintun 和 WebView2 离线安装程序。支持 Liquid Glass 导航和实时 Signal Trace。%n%n安装后，导入你自己的节点或 HTTPS 订阅，选择加速模式。安装不会自动启用系统代理。
en.WelcomeLabel1=NetLab Roblox Accelerator%nPreview v0.2.1
en.WelcomeLabel2=Includes Mihomo, Wintun and the WebView2 offline installer.%n%nImport your own nodes or an HTTPS subscription after setup, then choose an acceleration mode. Setup does not change your system proxy.
zhcn.SetupAppRunningError=请先从系统托盘退出已安装的 NetLab，再继续安装。
zhcn.UninstallAppRunningError=请从系统托盘退出已安装的 NetLab，再继续卸载。

[CustomMessages]
zhcn.Launch=启动 NetLab · Roblox 加速器
en.Launch=Open NetLab Roblox Accelerator
zhcn.Dedicated=请选择独立的程序目录。请勿覆盖已有内核目录或便携版。
en.Dedicated=Choose a separate app directory. Do not overwrite your core folder or portable copy.

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\vendor\WebView2-x64.exe"; Flags: dontcopy nocompression
Source: "..\vendor\mihomo.exe"; DestDir: "{app}\core"; Flags: ignoreversion
Source: "..\wintun.dll"; DestDir: "{app}\core"; Flags: ignoreversion
Source: "..\wintun_x\wintun\LICENSE.txt"; DestDir: "{app}\licenses"; DestName: "Wintun-LICENSE.txt"; Flags: ignoreversion
Source: "..\vendor\Mihomo-LICENSE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\vendor\mihomo-source-v1.19.34.zip"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\{#SourceExe}"; DestDir: "{app}"; DestName: "RobloxAccelerator.exe"; Flags: ignoreversion
Source: "..\Microsoft.Web.WebView2.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\Microsoft.Web.WebView2.WinForms.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\WebView2Loader.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\icon-ok.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\icon-wait.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\icon-bad.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\WebView2-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\Tailwind-LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "NetLab-Preview.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\NetLab Roblox 加速器"; Filename: "{app}\RobloxAccelerator.exe"; WorkingDir: "{app}"
Name: "{group}\NetLab 使用说明"; Filename: "{app}\NetLab-Preview.txt"
Name: "{autodesktop}\NetLab Roblox 加速器"; Filename: "{app}\RobloxAccelerator.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\RobloxAccelerator.exe"; Description: "{cm:Launch}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

[Code]
function HasWebView: Boolean;
var V: String;
begin
  Result := (RegQueryStringValue(HKLM32,'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}','pv',V) and (V <> '') and (V <> '0.0.0.0')) or
    (RegQueryStringValue(HKCU,'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}','pv',V) and (V <> '') and (V <> '0.0.0.0'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Dir: String; Code: Integer;
begin
  Dir := AddBackslash(ExpandConstant('{app}'));
  Result := '';
  if FileExists(Dir + 'mihomo.exe') or FileExists(Dir + 'config-tun2.yaml') or
    (FileExists(Dir + 'RobloxAccelerator.exe') and not FileExists(Dir + 'NetLab-Preview.txt')) then
  begin
    Result := CustomMessage('Dedicated');
    exit;
  end;
  if not HasWebView then
  begin
    ExtractTemporaryFile('WebView2-x64.exe');
    if not Exec(ExpandConstant('{tmp}\WebView2-x64.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, Code) or not HasWebView then
    begin
      if ActiveLanguage = 'zhcn' then Result := 'WebView2 离线安装未完成，请检查 Windows 安装权限后重试。'
      else Result := 'Offline WebView2 setup failed. Check Windows installation permissions and retry.';
    end;
  end;
end;


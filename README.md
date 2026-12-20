# NetLab Pulse

**预览版 v0.2.1　·　Windows x64　·　独立完整版**

[下载安装包（301.9 MiB）](https://github.com/wangjunwen127-coder/netlab-pulse/releases/download/v0.2.1/NetLab-Roblox-Accelerator-v0.2.1-Preview-Full-x64-Setup.exe)　·　[发布说明与 SHA-256](https://github.com/wangjunwen127-coder/netlab-pulse/releases/tag/v0.2.1)　·　[使用说明](installer/NetLab-Preview.txt)

NetLab Pulse 是独立开发的第三方 Windows 网络工具，与 Roblox Corporation 无隶属、合作或授权关系。已发布的 v0.2 系列安装包和界面仍使用原名称「NetLab · Roblox 加速器」。

NetLab Pulse 使用 C#、WinForms 和 WebView2 管理本机 Mihomo 内核、托盘和节点来源。单文件 HTML 界面提供 Liquid Glass 动态导航，并用 Canvas 绘制 Signal Trace 上下行实时流量。

![首次运行的 NetLab 主页](previews/v0.2/home.png)

## 反馈与建议

打开「设置 → 网络与托盘 → GitHub Issues」，或者使用下面的链接。


[报告故障](https://github.com/wangjunwen127-coder/netlab-feedback/issues/new?template=bug.md) · [功能建议](https://github.com/wangjunwen127-coder/netlab-feedback/issues/new?template=feature.md) · [查看处理进度](https://github.com/wangjunwen127-coder/netlab-feedback/issues)

登录 GitHub 即可在公开反馈仓库提交问题和建议。**反馈公开可见**，请勿附上订阅链接、节点、密码、原始日志、个人信息或漏洞细节。截图请先打码。

## 快速开始

1. 在 Windows 10 22H2 或 Windows 11 x64 上运行安装包。内含 Mihomo v1.19.34、Wintun 和 WebView2 离线安装程序，使用系统内置的 .NET Framework 4.8 或更高版本，无需 PowerShell。当前预览版安装包尚未签名。
2. 打开「导入节点」，输入可信的 HTTPS 订阅链接，或导入分享链接、Base64 内容和 YAML 节点列表。安装包不提供节点。可在「管理来源」手动更新订阅或移除来源。
3. 在「节点」选择自动选点或固定节点，回到主页点击「开启加速」。系统代理适用于遵循 Windows 代理设置的程序。游戏 UDP 需要支持 UDP 的节点和 TUN，切换前请先停用其他 TUN，从托盘退出后以管理员身份重新启动。
4. 点击流量图右上角放大图标，可切换 15、30 或 60 秒窗口。青色为下载，紫色为上传。数字每秒更新，曲线采用约 1.25 秒的绘图缓冲，悬停时保持滚动。

<details>
<summary>查看节点与订阅面板</summary>

![导入节点与管理订阅](previews/v0.2/import.png)

</details>

## 数据与退出

关闭窗口会保留托盘程序。点击「停止加速」恢复之前的代理设置，右键退出托盘会关闭应用启动的内核。配置和缓存保存在 `%LOCALAPPDATA%\NetLab\Personal`，卸载后仍保留。订阅地址使用 Windows DPAPI 保护，内核读取的节点文件可能包含明文凭据，请勿分享个人数据目录。

## 从源码构建

在 Windows x64 的命令提示符中执行以下命令。需要 Python 3.11 或更高版本、系统自带的 curl.exe 和 .NET Framework 编译器、Inno Setup 6（含简体中文语言文件）以及 Microsoft Defender。

```bat
py -3.12 restore.py
package.cmd
```

`restore.py` 从上游下载固定版本的 Mihomo 和 WebView2 离线安装程序，并比对 SHA-256。也可先将匹配的文件放在 `vendor\mihomo.exe` 和 `vendor\WebView2-x64.exe`，脚本会校验现有文件。打包脚本调用 `build.cmd stage`，扫描程序和发行目录，最终安装包位于 `dist`。请通过安装包运行独立版，直接在源码目录启动会进入旧版兼容模式。

### 回归测试

需要本机安装 Edge。以下测试使用模拟数据检查界面和波形，内核测试使用临时目录及本机测试节点。

```bat
py -3.12 -m pip install playwright
py -3.12 -X utf8 tests\test_ui.py
py -3.12 -X utf8 tests\test_trace.py
%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /target:exe /platform:x64 /out:tests\StandaloneTest.exe /r:System.Web.Extensions.dll /r:System.ServiceProcess.dll /r:System.Security.dll Engine.cs Standalone.cs tests\StandaloneTest.cs
tests\StandaloneTest.exe
```

## 第三方组件

- [Mihomo v1.19.34](https://github.com/MetaCubeX/mihomo/releases/tag/v1.19.34) · [GPLv3 许可](vendor/Mihomo-LICENSE.txt) · [对应上游源码](vendor/mihomo-source-v1.19.34.zip)
- [Wintun](https://www.wintun.net/) · [许可](wintun_x/wintun/LICENSE.txt)
- [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) · [SDK 许可](WebView2-LICENSE.txt)
- [Tailwind CSS 许可](Tailwind-LICENSE.txt)


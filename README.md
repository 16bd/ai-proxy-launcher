# AI 代理启动器

**免开 TUN，免开系统代理。** 配好节点后，平时只需启动 VPN 软件，再从这里打开 Antigravity、ChatGPT 或 Claude 桌面版。

**[下载 Windows 版](https://github.com/16bd/ai-proxy-launcher/releases/latest/download/AIProxyLauncher-Desktop.exe)**　·　[查看更新记录](https://github.com/16bd/ai-proxy-launcher/releases)　·　Windows 10 / 11，单文件免安装

![启动器界面示例，可为 Antigravity、ChatGPT 和 Claude 设置共享代理并启动桌面版](launcher.png)

## 快速启动

1. **启动 VPN 软件。** 使用已配置好节点的 v2rayN、Clash 等客户端，保持本地 HTTP 或混合端口可用。TUN 和 Windows 系统代理都可以关着。
2. **双击启动器。**「共享代理」留空即可自动识别。若目标应用已打开，请先从托盘彻底退出。
3. **点击应用右侧的「启动桌面版」。** 启动器会使用共享代理打开该应用。

如需切换 Antigravity 的界面语言，请在应用内选择。

## 代理与启动常见问题

**为什么不需要开系统代理？**

启动器把代理地址传给从这里打开的桌面应用，不修改 Windows 系统代理设置。若登录时跳转到默认浏览器，浏览器也需要能访问登录页面。

**ChatGPT 测试连通能代表 Skydive 吗？**

不能。商店版通过 Windows 激活，ChatGPT 的浏览器代理参数只覆盖支持它的网络组件。Skydive 由 Windows 单独启动，不能依靠启动器的环境变量转发。

**没有识别到代理怎么办？**

启动器会检测 Windows 曾使用的本地代理地址，以及 `10808`、`7890`、`7897`、`10809` 等常见端口。也可以在「共享代理」中填写 VPN 软件显示的 HTTP 或混合端口，例如 `127.0.0.1:7890`，再点「测试连接」。仅提供 VPN 隧道、没有本地代理端口的软件无法直接使用。

**切换代理后，已打开的应用怎么生效？**

从托盘彻底退出对应应用，再从启动器打开。刚安装的桌面应用可以点击「测试连接」刷新识别结果。

**关闭窗口后，在哪里找到启动器？**

关闭或最小化窗口会让启动器驻留在任务栏通知区域。双击托盘图标恢复窗口，右键选择「退出」结束进程。

## 从源码构建

在源码目录中运行以下 PowerShell 命令。使用 Windows 自带的 .NET Framework 编译器，默认生成 `AIProxyLauncher.exe`。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

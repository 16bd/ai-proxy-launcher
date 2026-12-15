# AI 代理启动器 · 一键汉化 Antigravity

**免开 TUN，免开系统代理。** 配好节点后，平时只需启动 VPN 软件，再从这里打开 Antigravity、ChatGPT 或 Claude 桌面版。

**[下载 Windows 版](https://github.com/16bd/ai-proxy-launcher/releases/latest/download/AIProxyLauncher-Desktop.exe)**　·　[查看更新记录](https://github.com/16bd/ai-proxy-launcher/releases)　·　Windows 10 / 11，单文件免安装

![启动器界面示例，Antigravity 一行提供一键汉化、恢复英文和启动桌面版](launcher.png)

## 三步用上中文界面

1. **启动 VPN 软件。** 使用已配置好节点的 v2rayN、Clash 等客户端，保持本地 HTTP 或混合端口可用。TUN 和 Windows 系统代理都可以关着。
2. **双击启动器。**「共享代理」留空即可自动识别。若 Antigravity 已经打开，请先从托盘彻底退出。
3. **点击「一键汉化」。** 启动器会自动匹配汉化包、校验文件、备份原版并安装，然后通过代理打开 Antigravity。

日常使用直接点「启动桌面版」即可。想切回英文，先退出 Antigravity，再点「恢复英文」。

## 汉化会改变客户端版本吗？

**不会。** 启动器优先选择与当前客户端匹配的社区正式包。没有对应版本时，只提取最新可校验正式包里的界面翻译脚本，合并到本机原版资源中。

例如，客户端是 `2.40.1`，最新汉化包是 `v2.40.0`，汉化后客户端仍为 `2.40.1`。部分原生菜单或新增文案可能保留英文。等匹配的汉化包发布后，再点一次「一键汉化」即可。

- 安装前检查文件大小、SHA-256 和包内版本。无法安全提取翻译或版本不一致时会停止安装。
- GitHub 接口返回 403 或 429 时，启动器会自动改查社区发布页，并核对发布说明和附件的 SHA-256。
- 社区汉化可通过本机备份离线恢复。曾安装过其他版本整包的用户，可用原版备份重新汉化。启动器也保留了旧版汉化的恢复功能。

## 代理与启动常见问题

**为什么不需要开系统代理？**

启动器把代理地址传给从这里打开的桌面应用，不修改 Windows 系统代理设置。若登录时跳转到默认浏览器，浏览器也需要能访问登录页面。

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

## 汉化来源

感谢 [Antigravity Chinese Localization](https://github.com/antigravity-cn-community/Antigravity-Chinese-Localization) 提供社区汉化包，以及 [Antigravity Desktop ZHCN](https://github.com/Ace2025001/antigravity-desktop-zhcn) 提供旧版汉化方案。两个项目均采用 MIT 许可。

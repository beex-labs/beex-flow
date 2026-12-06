<p align="center">
  <img src="Assets/beexflow_logo.png" alt="BeeX Flow Logo" width="128" height="128" />
</p>

<h1 align="center">BeeX Flow</h1>

<p align="center">
  <a href="README.md">English</a> | <b>简体中文</b>
</p>

<p align="center">
  基于 <code>sing-box</code> 与 <code>Wintun</code> 的 Windows 原生 WPF <b>多场景并发进程分流客户端</b><br/>
  由 <a href="https://github.com/beex-labs"><b>BeeX Labs</b></a> 出品 · 基于 <b>GNU GPL v3.0</b> 开源
</p>

---

## 软件简介

**BeeX Flow** 是一款专注 **多场景并发进程分流** 的 Windows 轻量级原生桌面客户端。  
不同于只能单节点单模式运行的传统工具，BeeX Flow 底层通过单一 `sing-box` TUN 虚拟网卡统一接管，并为每个场景在内核中分配独立的 `selector` 出口组：

- 不同的桌面软件、游戏或后台服务可以 **同时各自走不同的代理节点**；
- 未命中任何场景的其他软件 **默认全部直连**，零额外损耗；
- 单个场景支持 **独立热开关**，启停某个场景或切换节点时仅刷新该场景自身连接，**不重启内核、不中断其他运行中的场景**。

## 核心功能

- **多场景并发 & 零中断独立热开关**：支持按进程名、整目录路径、附加域名、IP/CIDR 创建任意多个场景，单独开关或切换节点不中断其他在线会话。
- **现代无边框 WPF 界面 & 护眼双主题**：采用 `WindowChrome` 自定义标题栏、低眩光护眼浅色/深色实时热切换，全控件自定义样式与虚拟化下拉框/列表，大节点量同样流畅。
- **全自绘现代 WPF 托盘右键菜单**：支持将常用场景「固定到托盘菜单」，在托盘直接一键独立启停场景，随浅色/深色主题自适应。
- **全协议节点与智能订阅**：支持 Shadowsocks（含 SS-2022）、VLESS（Reality / Vision / TLS / WS / gRPC / HTTPUpgrade）、VMess、Trojan、SOCKS5、Hysteria2；支持剪贴板批量导入（URI / Base64 / Clash YAML）、订阅管理、启动与每日早 7:00 自动更新（直连失败自动回退 `127.0.0.1:10808`）、全选批量删除与 TCP 延迟测速。
- **官方内核一键安装与更新**：内置一键按钮，可自动从 `SagerNet/sing-box` 与 `wintun.net` 官方拉取并更新纯净原版内核。
- **一键导出 / 免解压拖入 `.zip` 配置备份**：一键打包导出全部节点、场景、订阅与系统设置；直接将 `.zip` 拖入窗口免解压一键合并（同名覆盖并保留场景绑定，异名增量添加）。
- **开机静默自启**：通过 Windows 任务计划最高权限注册，免 UAC 弹窗静默启动、最小化到托盘并自动启动所有已启用场景。
- **中文格式化日志**：自动清除终端 ANSI 乱码并将内部节点 ID 翻译为真实节点名称，支持按分类和关键字快速筛选。

## 快速上手

1. 前往 [Releases](https://github.com/beex-labs/beex-flow/releases) 下载最新便携压缩包（如 `BeeXFlow-v0.1.0-win-x64.zip`）。
2. 解压后直接双击 `BeeXFlow.exe` 即可运行（需 [.NET 10 Windows Desktop Runtime](https://dotnet.microsoft.com/)）。
3. 所有配置文件保存在同目录 `data/` 下，纯绿色便携。

## 从源码构建

1. 安装 [.NET 10 SDK](https://dotnet.microsoft.com/)。
2. 在项目根目录 `CoreBin/` 放入官方原版核心：
   - `CoreBin/sing-box.exe`（来自 [SagerNet/sing-box](https://github.com/SagerNet/sing-box/releases)）
   - `CoreBin/wintun.dll`（`bin/amd64/wintun.dll`，来自 [wintun.net](https://www.wintun.net/)）
3. 编译发布绿色便携单文件版：
   ```powershell
   dotnet publish BeeXFlow.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish\BeeXFlow-win-x64
   ```

## 关于组织与协作者

- **官方组织**：[BeeX Labs](https://github.com/beex-labs)
- **协作者**：[windzxy (Coffee)](https://github.com/windzxy) · [anyiba (Anyi)](https://github.com/anyiba/)

## 开源协议与免责声明

- **开源协议**：本项目源代码采用 **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** 协议开源。
- **第三方开源声明**：`sing-box`、`Wintun` 与 `.NET / WPF` 的版权及许可详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。BeeX Flow 为独立开源项目，与 SagerNet 及 WireGuard LLC 无隶属或背书关系。
- **合规声明**：本软件仅用于合法的网络开发调试、多线路分流测试与远程办公加速等合规场景，请严格遵守您所在国家及地区的法律法规。

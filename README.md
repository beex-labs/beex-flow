<p align="center">
  <img src="Assets/beexflow_logo.png" alt="BeeX Flow Logo" width="128" height="128" />
</p>

<h1 align="center">BeeX Flow</h1>

<p align="center">
  <b>English</b> | <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  A native Windows WPF client for <b>multi-scenario concurrent process routing</b>, powered by <code>sing-box</code> and <code>Wintun</code>.<br/>
  Built by <a href="https://github.com/beex-labs"><b>BeeX Labs</b></a> · Open-sourced under <b>GNU GPL v3.0</b>
</p>

---

## Overview

**BeeX Flow** is a lightweight, native Windows desktop routing client designed for **multi-scenario concurrent process splitting**.  
Instead of restricting you to a single active profile at a time, BeeX Flow manages a single unified `sing-box` TUN interface and creates an independent `selector` outbound per scenario:

- Route different desktop apps, games, or background services through **different proxy nodes simultaneously**;
- All unmatched applications automatically stay on **Direct** connections with zero overhead;
- Toggle any individual scenario ON or OFF **live without restarting the core or interrupting other running scenarios**.

## Key Features

- **Multi-Scenario Concurrent Routing & Zero-Restart Hot Toggle**: Define unlimited scenarios by process name, folder path, domain suffix, or IP/CIDR. Toggle individual scenarios or switch bound nodes independently via the local Clash API without disrupting other active sessions.
- **Modern Frameless WPF UI & Soft Light/Dark Themes**: Native `WindowChrome` borderless design, eye-friendly Light & Dark themes with instant switching, virtualized `ComboBox` & `DataGrid` for smooth performance even with large node lists.
- **Custom WPF System Tray Menu**: Modern rounded WPF tray popup with Light/Dark theme support; pin frequently used scenarios directly to the tray menu for one-click independent toggling.
- **Multi-Protocol & Subscription Support**: Supports Shadowsocks (including SS-2022), VLESS (Reality / Vision / TLS / WS / gRPC / HTTPUpgrade), VMess, Trojan, SOCKS5, and Hysteria2. Supports batch clipboard import (URI / Base64 / Clash YAML), subscription management, scheduled daily 07:00 AM + startup auto-updates (with automatic fallback to `127.0.0.1:10808`), select-all batch deletion, and TCP latency testing.
- **One-Click Official Core Installer & Updater**: Built-in button to install or update official unmodified `sing-box.exe` (from `SagerNet/sing-box`) and `wintun.dll` (from `wintun.net`).
- **One-Click ZIP Backup & Drag-and-Drop Import**: Export all nodes, scenarios, subscriptions, and settings into a single `.zip` archive. Drag and drop the `.zip` directly onto the window (no extraction needed) to merge configurations (overwriting duplicates by name, adding new items incrementally).
- **Silent Boot Autostart**: Registers via Windows Task Scheduler (`HighestAvailable`) to launch silently without UAC prompts, minimize to tray, and auto-start enabled scenarios.
- **Formatted Live Logs**: Strips ANSI escape codes, resolves internal node tags to human-readable node names, and provides instant category & keyword filtering.

## Quick Start

1. Download the latest portable archive (e.g., `BeeXFlow-v0.1.0-win-x64.zip`) from [Releases](https://github.com/beex-labs/beex-flow/releases).
2. Extract and run `BeeXFlow.exe` (requires [.NET 10 Windows Desktop Runtime](https://dotnet.microsoft.com/)).
3. All configuration and runtime files are stored portably in the local `data/` directory next to the executable.

## Building from Source

1. Install [.NET 10 SDK](https://dotnet.microsoft.com/).
2. Place official unmodified core binaries into `CoreBin/`:
   - `CoreBin/sing-box.exe` from [SagerNet/sing-box](https://github.com/SagerNet/sing-box/releases)
   - `CoreBin/wintun.dll` (`bin/amd64/wintun.dll`) from [wintun.net](https://www.wintun.net/)
3. Build and publish a portable single-file executable:
   ```powershell
   dotnet publish BeeXFlow.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish\BeeXFlow-win-x64
   ```

## Organization & Collaborators

- **Organization**: [BeeX Labs](https://github.com/beex-labs)
- **Collaborators**: [windzxy (Coffee)](https://github.com/windzxy) · [anyiba (Anyi)](https://github.com/anyiba/)

## License & Disclaimer

- **License**: Licensed under the **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)**.
- **Third-Party Notices**: See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for license terms and attribution for `sing-box`, `Wintun`, and `.NET / WPF`. BeeX Flow is an independent project and is not affiliated with or endorsed by SagerNet or WireGuard LLC.
- **Disclaimer**: This software is intended strictly for legitimate network development, multi-route testing, and remote workspace acceleration. Users must comply with all applicable local laws and regulations.

# Third-Party Open Source Notices

**BeeX Flow** is an independent open-source project by **BeeX Labs** released under the **GNU General Public License v3.0 (GPL-3.0)**.

When distributed in portable binary form, BeeX Flow invokes or bundles the following official unmodified third-party components. All rights, trademarks, and copyrights belong to their respective authors.

---

## 1. sing-box
- **Project**: https://github.com/SagerNet/sing-box
- **License**: GNU General Public License v3.0 (GPL-3.0) with SagerNet additional naming/association clause
- **Usage**: Invoked as an external standalone core process (`bin/sing-box.exe`) for TUN routing, DNS handling, and multi-protocol outbound transport. BeeX Flow does not modify `sing-box` source code, and BeeX Flow is an independent project not affiliated with or endorsed by SagerNet. Corresponding source code is available at the official repository above.

## 2. Wintun (`wintun.dll`)
- **Project**: https://www.wintun.net/ (WireGuard LLC / Jason A. Donenfeld)
- **Source License**: GNU General Public License v2.0 (GPL-2.0) — https://git.zx2c4.com/wintun
- **Prebuilt Binary License**: Wintun Prebuilt Binaries License (distributed unmodified from official `wintun.net` builds)
- **Usage**: Official signed prebuilt Windows Layer 3 TUN driver library (`bin/wintun.dll`), distributed completely unmodified and accessed solely through the documented Wintun API via `sing-box`. WireGuard LLC, WireGuard, and Wintun do not endorse this product.

## 3. .NET / Windows Presentation Foundation (WPF)
- **Project**: https://github.com/dotnet/wpf
- **License**: MIT License
- **Usage**: Microsoft .NET 10 Windows Desktop Runtime and standard class libraries.

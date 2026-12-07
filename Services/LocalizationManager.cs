namespace BeeXFlow.Services;

public static class LocalizationManager
{
    public static string CurrentLanguage { get; private set; } = "en";
    public static event Action? LanguageChanged;

    private static readonly Dictionary<string, (string En, string ZhCn, string ZhTw)> Strings = new()
    {
        // Sidebar & Brand
        ["AppSubtitle"] = ("Multi-Scenario Routing · sing-box", "多场景并发分流 · sing-box", "多場景並發分流 · sing-box"),
        ["NavScenarios"] = ("  Scenarios", "  多场景并发", "  多場景並發"),
        ["NavNodes"] = ("  Nodes", "  节点管理", "  節點管理"),
        ["NavLogs"] = ("  Logs", "  运行日志", "  執行日誌"),
        ["NavSettings"] = ("  Settings", "  系统设置", "  系統設定"),
        ["NavAbout"] = ("  About", "  关于 BeeX Flow", "  關於 BeeX Flow"),

        // Status & Controls
        ["StatusStopped"] = ("Stopped", "已停止", "已停止"),
        ["StatusRunning"] = ("Running", "运行中", "執行中"),
        ["StatusReady"] = ("Ready · Multiple scenarios supported", "就绪 · 可同时启用多个场景", "就緒 · 可同時啟用多個場景"),
        ["StatusStandby"] = ("Standby", "待机", "待機"),
        ["BtnStartAll"] = ("Start Enabled Scenarios", "启动全部已启用场景", "啟動全部已啟用場景"),
        ["BtnStopCore"] = ("Stop Proxy Service", "停止代理服务", "停止代理服務"),

        // Window Caption Tooltips & Theme Modes
        ["TipMinimize"] = ("Minimize", "最小化", "最小化"),
        ["TipMaximize"] = ("Maximize / Restore", "最大化 / 还原", "最大化 / 還原"),
        ["TipClose"] = ("Close", "关闭", "關閉"),
        ["ThemeSystem"] = ("Follow System (Taiji)", "跟随系统（太极）", "跟隨系統（太極）"),
        ["ThemeLight"] = ("Light Theme", "浅色主题", "淺色主題"),
        ["ThemeDark"] = ("Dark Theme", "深色主题", "深色主題"),
        ["TipThemeSwitch"] = ("Theme: {0} (Click to cycle)", "主题：{0}（点击切换）", "主題：{0}（點擊切換）"),

        // Scenarios Page
        ["ScenariosTitle"] = ("Multi-Scenario Concurrent Routing", "多场景并发分流", "多場景並發分流"),
        ["ScenariosDesc"] = ("Enable multiple scenarios simultaneously: route each app to its own proxy node while unmatched traffic stays direct.",
                             "勾选多个场景即可同时生效：不同软件走不同代理节点，未命中的软件默认全部直连。",
                             "勾選多個場景即可同時生效：不同軟體走不同代理節點，未命中的軟體預設全部直連。"),
        ["BtnNewScenario"] = ("+ New Scenario", "+ 新建场景", "+ 新增場景"),
        ["BtnEnableAll"] = ("Enable All", "全部启用", "全部啟用"),
        ["BtnDisableAll"] = ("Disable All", "全部停用", "全部停用"),
        ["BtnReload"] = ("Reload", "重载生效", "重載生效"),
        ["BtnReloadNow"] = ("Reload Now", "立即重载", "立即重載"),
        ["DirtyBannerText"] = ("Scenario rules or nodes changed. Click 'Reload Now' to apply new rules.",
                               "场景或节点配置已变更，点击右侧「立即重载」使新规则生效。",
                               "場景或節點設定已變更，點擊右側「立即重載」使新規則生效。"),
        ["BadgeTrayPin"] = ("Tray Quick", "托盘快捷", "托盤快捷"),
        ["BadgeAutoFailover"] = ("Auto Failover", "同地区自切", "同地區自切"),
        ["BadgeAutoFastest"] = ("Fastest in Region", "同地区最快", "同地區最快"),
        ["BtnEdit"] = ("Edit", "编辑", "編輯"),
        ["BtnDelete"] = ("Delete", "删除", "刪除"),

        ["BtnBrowse"] = ("Browse...", "浏览...", "瀏覽..."),

        // Nodes Page
        ["NodesTitle"] = ("Nodes", "节点管理", "節點管理"),
        ["NodesDesc"] = ("Supports Shadowsocks (incl. SS-2022) / VLESS+Reality / VMess / Trojan / SOCKS5 / Hysteria2",
                         "支持 Shadowsocks(含SS-2022) / VLESS+Reality / VMess / Trojan / SOCKS5 / Hysteria2",
                         "支援 Shadowsocks(含SS-2022) / VLESS+Reality / VMess / Trojan / SOCKS5 / Hysteria2"),
        ["BtnImportClip"] = ("Clipboard Import", "剪贴板导入", "剪貼簿匯入"),
        ["BtnSubscriptions"] = ("Subscriptions", "订阅管理", "訂閱管理"),
        ["BtnAddNode"] = ("+ Add Node", "+ 手动添加", "+ 手動新增"),
        ["BtnTestAll"] = ("Test All", "全部测速", "全部測速"),
        ["BtnTesting"] = ("Testing...", "测速中...", "測速中..."),
        ["BtnCheckCerts"] = ("Check Certs", "检测证书", "檢測憑證"),
        ["BtnCheckingCerts"] = ("Checking...", "检测中...", "檢測中..."),
        ["BtnDeleteSelected"] = ("Delete Selected", "删除选中", "刪除選取"),
        ["CheckSelectAll"] = ("Select All", "全选", "全選"),
        ["ColSelect"] = ("Sel", "选", "選"),
        ["ColProtocol"] = ("Protocol", "协议", "協定"),
        ["ColNodeName"] = ("Name", "节点名称", "節點名稱"),
        ["ColEndpoint"] = ("Server", "服务器地址", "伺服器位址"),
        ["ColGroup"] = ("Group", "分组", "分組"),
        ["ColLatency"] = ("Latency", "延迟", "延遲"),
        ["ColCert"] = ("Cert / 509", "证书状态", "憑證狀態"),
        ["MenuEditNode"] = ("Edit Node", "编辑节点", "編輯節點"),
        ["MenuTestNode"] = ("Test TCP Latency", "测试 TCP 延迟", "測試 TCP 延遲"),
        ["MenuCheckCert"] = ("Check TLS Cert (509)", "检测 TLS 证书 (509)", "檢測 TLS 憑證 (509)"),
        ["MenuSelectAll"] = ("Select All Visible", "全选当前列表", "全選目前清單"),
        ["MenuDeselectAll"] = ("Deselect All", "取消全选", "取消全選"),
        ["MenuDeleteChecked"] = ("Delete Selected / Checked", "删除选中 / 勾选节点", "刪除選取 / 勾選節點"),

        // Logs Page
        ["LogsTitle"] = ("Runtime Logs", "运行日志", "執行日誌"),
        ["LogsDesc"] = ("Displays latest 500 entries while persisting full logs to disk (data/logs). Filter by category, process, or folder.",
                        "界面实时展示最近 500 条日志，完整日志自动落盘至 data/logs；支持按类别、进程或目录快速筛选。",
                        "介面即時顯示最近 500 筆日誌，完整日誌自動寫入 data/logs；支援依類別、進程或目錄快速篩選。"),
        ["BtnViewConfig"] = ("View sing-box Config", "查看 sing-box 配置", "檢視 sing-box 設定"),
        ["BtnCopyLogs"] = ("Copy Logs", "复制日志", "複製日誌"),
        ["BtnClearLogs"] = ("Clear All Logs", "一键清理日志", "一鍵清理日誌"),
        ["BtnLogPickProc"] = ("Pick Process", "选进程筛选", "選進程篩選"),
        ["BtnLogScanFolder"] = ("Scan Folder", "扫目录筛选", "掃目錄篩選"),
        ["BtnLogClearProc"] = ("Clear Filter", "清除筛选", "清除篩選"),
        ["CheckAutoScroll"] = ("Auto-scroll", "自动滚动到底部", "自動捲動至底部"),
        ["ColTime"] = ("Time", "时间", "時間"),
        ["ColCategory"] = ("Type", "类别", "類別"),
        ["ColLogProcess"] = ("Process", "进程", "進程"),
        ["ColDetail"] = ("Event / Connection Details", "事件 / 连接详情", "事件 / 連線詳情"),

        // Settings Page
        ["SettingsTitle"] = ("Settings", "系统设置", "系統設定"),
        ["BackupHeader"] = ("One-Click Backup & Drag-and-Drop Import (.zip)", "配置一键导出与免解压导入 (.zip)", "設定一鍵匯出與免解壓匯入 (.zip)"),
        ["BackupDesc"] = ("Export all nodes, scenarios, subscriptions, and settings into one .zip file. Drag & drop the .zip onto the window to merge without extracting (overwrite duplicates by name, add new incrementally).",
                          "一键打包导出全部节点、场景、订阅与系统设置；将 .zip 压缩包直接拖入本软件任意位置即可一键导入（同名覆盖，不同名增量添加，无需解压）。",
                          "一鍵打包匯出全部節點、場景、訂閱與系統設定；將 .zip 壓縮檔直接拖入本軟體任意位置即可一鍵匯入（同名覆蓋，不同名增量新增，無需解壓）。"),
        ["BackupDropTitle"] = ("Drop a backup .zip anywhere onto this window", "直接拖入配置压缩包 (.zip) 到窗口任意位置", "直接拖入設定壓縮檔 (.zip) 至視窗任意位置"),
        ["BackupDropSub"] = ("Or use the buttons on the right to export / import", "或点击右侧按钮手动导出 / 选择压缩包导入", "或點擊右側按鈕手動匯出 / 選擇壓縮檔匯入"),
        ["BtnExportZip"] = ("Export All (.zip)", "一键导出全部配置 (.zip)", "一鍵匯出全部設定 (.zip)"),
        ["BtnImportZip"] = ("Import .zip", "选择 .zip 导入", "選擇 .zip 匯入"),

        ["AppearanceHeader"] = ("Appearance & Language", "界面外观与语言", "介面外觀與語言"),
        ["ThemeLabel"] = ("Theme Mode (Follow System / Light / Dark)", "主题模式（跟随系统太极 / 浅色 / 深色）", "主題模式（跟隨系統太極 / 淺色 / 深色）"),
        ["LangLabel"] = ("Display Language", "界面语言", "介面語言"),

        ["CoreHeader"] = ("Official Core (SagerNet/sing-box + Wintun)", "官方内核管理（SagerNet/sing-box + Wintun）", "官方核心管理（SagerNet/sing-box + Wintun）"),
        ["BtnUpdateCore"] = ("Update Official Core", "更新官方内核", "更新官方核心"),
        ["BtnCoreInstall"] = ("Install Official Core", "一键安装官方内核", "一鍵安裝官方核心"),
        ["BtnCoreUpToDate"] = ("Up to Date", "无需更新", "無需更新"),
        ["BtnCoreReplace"] = ("Replace Official Core", "一键替换官方内核", "一鍵替換官方核心"),
        ["BtnCoreChecking"] = ("Checking...", "检测版本中...", "檢測版本中..."),
        ["BtnUpdatingCore"] = ("Downloading...", "下载替换中...", "下載替換中..."),

        ["StartupHeader"] = ("Startup, Tray & Subscription Automation", "开机自启、托盘与订阅自动更新", "開機自啟、托盤與訂閱自動更新"),
        ["CheckBoot"] = ("Launch BeeX Flow on Windows logon (Task Scheduler elevated, no UAC prompt)",
                         "开机自动启动 BeeX Flow（任务计划最高权限，静默免 UAC 弹窗）",
                         "開機自動啟動 BeeX Flow（工作排程器最高權限，靜默免 UAC 視窗）"),
        ["CheckAutoStart"] = ("Automatically start all enabled scenarios when app launches",
                              "打开软件时，自动启动所有已开启的场景（含手动打开与开机自启）",
                              "開啟軟體時，自動啟動所有已啟用的場景（含手動開啟與開機自啟）"),
        ["CheckStartMin"] = ("Start minimized to system tray on boot",
                             "开机自启时最小化到系统托盘",
                             "開機自啟時最小化至系統托盤"),
        ["CheckCloseMin"] = ("Minimize to system tray when clicking Close",
                             "点击窗口关闭按钮时最小化到系统托盘（不退出）",
                             "點擊視窗關閉按鈕時最小化至系統托盤（不結束程式）"),
        ["CheckSubStartup"] = ("Auto-update subscriptions on startup (falls back to 127.0.0.1:10808 if direct fails)",
                               "每次启动软件时自动拉取更新订阅（直连失败自动走 127.0.0.1:10808）",
                               "每次啟動軟體時自動拉取更新訂閱（直連失敗自動走 127.0.0.1:10808）"),
        ["CheckSubDaily"] = ("Auto-update subscriptions daily at 07:00 AM while running (10808 fallback)",
                             "软件持续在线时，每天早上 7:00 自动拉取更新订阅（直连失败自动走 10808）",
                             "軟體持續在線時，每天早上 7:00 自動拉取更新訂閱（直連失敗自動走 10808）"),
        ["CheckClearLogsOnExit"] = ("Automatically delete local log files on exit (enabled by default)",
                                    "关闭软件时自动清理本地日志文件（默认开启，运行中日志仍自动落盘）",
                                    "關閉軟體時自動清理本機日誌檔（預設開啟，執行中日誌仍自動寫入磁碟）"),

        ["NetworkHeader"] = ("TUN Network & DNS", "TUN 网络与 DNS 设置", "TUN 網路與 DNS 設定"),
        ["CheckBypassPrivate"] = ("Bypass LAN & private IP addresses (prevents local proxy loops)",
                                  "绕过局域网及私有 IP 地址（推荐开启，防本地代理回环）",
                                  "繞過區域網路及私有 IP 位址（建議開啟，防本地代理迴圈）"),
        ["CheckAllowInsecureTls"] = ("Skip TLS certificate verification for proxy nodes (recommended for self-signed / relay nodes)",
                                     "跳过代理节点 TLS 证书验证（兼容自签证书 / 机场中转节点，避免 x509 未知证书错误）",
                                     "跳過代理節點 TLS 憑證驗證（相容自簽憑證 / 機場中轉節點，避免 x509 未知憑證錯誤）"),
        ["DirectDnsLabel"] = ("Direct DNS", "直连 DNS（国内默认）", "直連 DNS（預設）"),
        ["RemoteDnsLabel"] = ("Remote Anti-Pollution DoH DNS", "远程防污染 DoH DNS（海外场景用）", "遠端防污染 DoH DNS（海外場景用）"),
        ["TunStackLabel"] = ("TUN Stack", "TUN 协议栈", "TUN 協定堆疊"),
        ["TunMtuLabel"] = ("TUN MTU", "TUN MTU", "TUN MTU"),
        ["SubProxyLabel"] = ("Preferred Subscription Proxy (blank = direct first, auto-fallback 127.0.0.1:10808)",
                             "拉取订阅时优先使用的代理（留空则先直连，失败自动回退 127.0.0.1:10808）",
                             "拉取訂閱時優先使用的代理（留空則先直連，失敗自動回退 127.0.0.1:10808）"),
        ["BtnOpenData"] = ("Open data Folder", "打开数据目录 (data)", "開啟資料目錄 (data)"),
        ["BtnSaveSettings"] = ("Save Settings", "保存全部设置", "儲存全部設定"),

        // About Page
        ["AboutTitle"] = ("About BeeX Flow", "关于 BeeX Flow", "關於 BeeX Flow"),
        ["AboutLicensePill"] = ("GPL-3.0 Open Source", "GPL-3.0 开源", "GPL-3.0 開源"),
        ["AboutSoftwareDesc"] = ("BeeX Flow is a native Windows WPF client for multi-scenario concurrent process routing powered by sing-box and Wintun. Route different apps, games, and services through independent proxy nodes simultaneously while unmatched traffic stays direct—featuring zero-restart live scenario hot-switching, modern WPF tray quick menu, multi-protocol subscriptions, one-click official core updates, and drag-and-drop ZIP backup/import.",
                                 "BeeX Flow 是一款基于 sing-box 与 Wintun 的 Windows 原生 WPF 多场景并发分流客户端。支持同时启用多个独立进程/目录分流场景，让不同桌面软件、远程办公服务与游戏各自走不同的代理节点，未命中流量默认直连；支持单场景零中断热开关、现代 WPF 托盘快捷菜单、全协议节点与定时订阅更新、官方内核一键更新以及一键 ZIP 全量配置备份导入。",
                                 "BeeX Flow 是一款基於 sing-box 與 Wintun 的 Windows 原生 WPF 多場景並發分流用戶端。支援同時啟用多個獨立進程/目錄分流場景，讓不同桌面軟體、遠端辦公服務與遊戲各自走不同的代理節點，未命中流量預設直連；支援單場景零中斷熱開關、現代 WPF 托盤快捷選單、全協定節點與定時訂閱更新、官方核心一鍵更新以及一鍵 ZIP 全量設定備份匯入。"),
        ["AboutOrgDesc"] = ("BeeX Labs is an independent engineering collective crafting practical desktop utilities, clean workflows, and open-source tools.",
                            "BeeX Labs 是一个专注实用桌面工具、高效工作流与开源工程实践的独立技术团队。",
                            "BeeX Labs 是一個專注實用桌面工具、高效工作流與開源工程實踐的獨立技術團隊。"),
        ["BtnVisitOrg"] = ("Official GitHub (beex-labs)", "访问官方 GitHub (beex-labs)", "造訪官方 GitHub (beex-labs)"),
        ["AboutCollabHeader"] = ("Collaborators", "协作者", "協作者"),
        ["AboutOssHeader"] = ("Open Source & Third-Party Notices", "开源软件与第三方组件声明", "開源軟體與第三方元件聲明"),
        ["AboutOssBody"] = ("• BeeX Flow source code is licensed under GNU General Public License v3.0 (GPL-3.0).\n• sing-box (SagerNet/sing-box): Invoked as an unmodified official standalone process, licensed under GPL-3.0.\n• Wintun (WireGuard LLC / Jason A. Donenfeld): Official prebuilt signed TUN library, source GPL-2.0, binary under Wintun Prebuilt Binaries License.\n\nDisclaimer: This software is intended solely for legitimate network development, multi-route testing, and remote workspace acceleration. Users must comply with applicable local laws.",
                            "• BeeX Flow 主程序源代码采用 GNU General Public License v3.0 (GPL-3.0) 协议开源。\n• sing-box（SagerNet/sing-box）：独立官方原版核心进程调用，遵循 GPL-3.0 开源协议。\n• Wintun（WireGuard LLC / Jason A. Donenfeld）：官方预编译签名驱动库，源码为 GPL-2.0，预编译版遵循 Wintun Prebuilt Binaries License。\n\n免责声明：本软件仅用于合法的网络开发调试、多线路分流与远程办公加速，请严格遵守当地法律法规。",
                            "• BeeX Flow 主程式原始碼採用 GNU General Public License v3.0 (GPL-3.0) 協議開源。\n• sing-box（SagerNet/sing-box）：獨立官方原版核心進程呼叫，遵循 GPL-3.0 開源協議。\n• Wintun（WireGuard LLC / Jason A. Donenfeld）：官方預編譯簽章驅動程式庫，原始碼為 GPL-2.0，預編譯版遵循 Wintun Prebuilt Binaries License。\n\n免責聲明：本軟體僅用於合法的網路開發除錯、多線路分流與遠端辦公加速，請嚴格遵守當地法律法規。"),
        ["BtnViewLicense"] = ("View LICENSE (GPL-3.0)", "查看 LICENSE (GPL-3.0)", "檢視 LICENSE (GPL-3.0)"),
        ["BtnViewThirdParty"] = ("Third-Party Notices", "查看第三方开源声明", "檢視第三方開源聲明"),
        ["BtnVisitSingBox"] = ("Visit sing-box", "访问 sing-box 项目", "造訪 sing-box 專案"),

        // Tray Menu
        ["TrayQuickScenarios"] = ("Quick Scenarios (Hover to Switch Node)", "快捷场景（悬停切换节点 · 独立热开关）", "快捷場景（懸停切換節點 · 獨立熱開關）"),
        ["TraySwitchNodeTitle"] = ("Switch Node", "切换节点", "切換節點"),
        ["TrayProbingHint"] = ("Probing latency & TLS cert (509)...", "正在自动测速与检测 509 证书...", "正在自動測速與檢測 509 憑證..."),
        ["TraySwitchReadyHint"] = ("Click a node for zero-reload live switch", "点击节点一键热切换（无需重载，0中断）", "點擊節點一鍵熱切換（無需重載，0中斷）"),
        ["TrayNoPinned"] = ("Enable 'Pin to Tray Menu' when editing a scenario", "可在「编辑场景」中勾选「固定到托盘菜单」", "可在「編輯場景」中勾選「固定至托盤選單」"),
        ["TrayOpenMain"] = ("Open BeeX Flow", "打开主界面", "開啟主視窗"),
        ["TrayExit"] = ("Quit BeeX Flow", "彻底退出 BeeX Flow", "徹底結束 BeeX Flow"),

        // Dialogs
        ["DlgSave"] = ("Save", "保存", "儲存"),
        ["DlgCancel"] = ("Cancel", "取消", "取消"),
        ["DlgClose"] = ("Close", "完成关闭", "完成關閉"),
        ["DlgScenarioTitle"] = ("Edit Scenario", "编辑场景", "編輯場景"),
        ["DlgScenarioName"] = ("Scenario Name", "场景名称", "場景名稱"),
        ["DlgScenarioNode"] = ("Bound Proxy Node", "绑定代理节点", "綁定代理節點"),
        ["DlgScenarioRemoteDns"] = ("Enable Remote Anti-Pollution DNS (recommended for overseas nodes)",
                                    "为该场景启用远程 DNS 防污染（海外节点推荐开启，国内中转建议关闭）",
                                    "為此場景啟用遠端 DNS 防污染（海外節點建議開啟，國內中轉建議關閉）"),
        ["DlgScenarioPinTray"] = ("Pin to system tray menu (one-click independent live toggle)",
                                  "固定到右下角托盘右键菜单（可在托盘一键独立启停该场景）",
                                  "固定至右下角托盤右鍵選單（可在托盤一鍵獨立啟停此場景）"),
        ["DlgScenarioAutoFailover"] = ("Auto-switch within same region on failure (switch only if node is unreachable or 509 cert invalid)",
                                       "同地区节点故障自动切换（仅当当前节点连不上或 509 证书失效时，自动切至同地区可用节点）",
                                       "同地區節點故障自動切換（僅當目前節點無法連線或 509 憑證失效時，自動切至同地區可用節點）"),
        ["DlgScenarioAutoFastest"] = ("Auto-select fastest node in this region (always prefers fastest node with valid TLS cert)",
                                      "自动选择同地区最快节点（保证证书有效的前提下，持续择优该地区延迟最低节点）",
                                      "自動選擇同地區最快節點（保證憑證有效的前提下，持續擇優該地區延遲最低節點）"),
        ["DlgScenarioProcs"] = ("Process Names (one per line, e.g. app.exe)", "匹配进程名（每行一个，例如 app.exe）", "比對進程名稱（每行一個，例如 app.exe）"),
        ["DlgBtnPickRunning"] = ("Running Processes", "选择运行中进程", "選擇執行中進程"),
        ["DlgBtnBrowseExe"] = ("Pick .exe", "选 .exe", "選 .exe"),
        ["DlgBtnScanFolder"] = ("Scan Folder .exe", "扫文件夹 .exe", "掃描資料夾 .exe"),
        ["DlgScenarioFolders"] = ("Match Entire Folder (all programs & child processes inside)", "匹配整个目录（该目录下所有程序及子进程均自动走此节点）", "比對整個目錄（該目錄下所有程式與子進程均自動走此節點）"),
        ["DlgBtnAddFolder"] = ("+ Add Folder", "+ 添加目录", "+ 新增目錄"),
        ["DlgScenarioDomains"] = ("Extra Domain Suffixes (optional)", "附加域名后缀（可选，每行一个，如 google.com）", "附加網域後綴（選填，每行一個，如 google.com）"),
        ["DlgScenarioIps"] = ("Extra Target IPs / CIDRs (optional)", "附加目标 IP / CIDR（可选，每行一个）", "附加目標 IP / CIDR（選填，每行一個）"),

        ["DlgNodeTitle"] = ("Edit Node", "编辑节点", "編輯節點"),
        ["DlgSubTitle"] = ("Subscriptions", "订阅管理", "訂閱管理"),
        ["DlgProcTitle"] = ("Select Running Processes", "选择正在运行的进程", "選擇正在執行的進程"),
        ["DlgProcWindowOnly"] = ("Windowed apps only", "仅显示有窗口程序", "僅顯示視窗程式"),
        ["DlgProcRefresh"] = ("Refresh", "刷新", "重新整理"),
        ["DlgProcAddSelected"] = ("Add Selected", "添加选中进程", "新增選取進程")
    };

    public static string NormalizeLanguage(string? lang)
    {
        if (string.Equals(lang, "zh-CN", StringComparison.OrdinalIgnoreCase)) return "zh-CN";
        if (string.Equals(lang, "zh-TW", StringComparison.OrdinalIgnoreCase)) return "zh-TW";
        return "en";
    }

    public static string L(string key)
    {
        if (!Strings.TryGetValue(key, out var tuple)) return key;
        return CurrentLanguage switch
        {
            "zh-CN" => tuple.ZhCn,
            "zh-TW" => tuple.ZhTw,
            _ => tuple.En
        };
    }

    public static void ApplyLanguage(string? languageCode)
    {
        CurrentLanguage = NormalizeLanguage(languageCode);
        var res = System.Windows.Application.Current?.Resources;
        if (res != null)
        {
            foreach (var kv in Strings)
            {
                res[$"Str_{kv.Key}"] = L(kv.Key);
            }
        }
        LanguageChanged?.Invoke();
    }
}

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace BeeXFlow.Models;

public enum ProxyProtocol
{
    Shadowsocks,
    Vless,
    Vmess,
    Trojan,
    Socks5,
    Hysteria2
}

public enum NodeCertStatus
{
    Unknown,
    Testing,
    NotApplicable,
    Valid,
    X509Error,
    NameMismatch,
    NoCert,
    QuicUdp,
    Failed
}

public class ProxyNode : INotifyPropertyChanged
{
    private string _id = Guid.NewGuid().ToString("N")[..12];
    private string _name = "新节点";
    private ProxyProtocol _protocol = ProxyProtocol.Shadowsocks;
    private string _server = "";
    private int _port = 443;
    private string _group = "手动添加";
    private string? _subscriptionId;

    // Auth / Credentials
    private string _password = "";       // SS password, Trojan password, Socks5 password, Hy2 password
    private string _username = "";       // Socks5 username
    private string _uuid = "";           // VLESS / VMess UUID
    private string _method = "2022-blake3-aes-128-gcm"; // SS cipher or VMess security ("auto")
    private int _alterId = 0;            // VMess alterId
    private string _flow = "";           // VLESS flow (e.g. xtls-rprx-vision)

    // Transport
    private string _network = "tcp";     // tcp, ws, grpc, httpupgrade
    private string _path = "";           // ws / httpupgrade path
    private string _host = "";           // ws / httpupgrade Host header
    private string _serviceName = "";    // grpc serviceName

    // TLS / Reality
    private string _security = "none";   // none, tls, reality
    private string _sni = "";
    private string _fingerprint = "chrome";
    private string _alpn = "";
    private bool _insecure = false;
    private string _realityPublicKey = "";
    private string _realityShortId = "";

    // Hysteria2 obfs
    private string _obfs = "";
    private string _obfsPassword = "";

    // Runtime only (not saved)
    private int? _latencyMs;
    private bool _isTestingLatency;
    private bool _isSelected;
    private NodeCertStatus _certStatus = NodeCertStatus.Unknown;
    private string _certErrorDetail = "";

    public string Id { get => _id; set => SetField(ref _id, value); }
    public string Name { get => _name; set => SetField(ref _name, value); }
    public ProxyProtocol Protocol { get => _protocol; set { if (SetField(ref _protocol, value)) OnPropertyChanged(nameof(ProtocolLabel)); } }
    public string Server { get => _server; set { if (SetField(ref _server, value)) OnPropertyChanged(nameof(EndpointSummary)); } }
    public int Port { get => _port; set { if (SetField(ref _port, value)) OnPropertyChanged(nameof(EndpointSummary)); } }
    public string Group { get => _group; set => SetField(ref _group, value); }
    public string? SubscriptionId { get => _subscriptionId; set => SetField(ref _subscriptionId, value); }

    public string Password { get => _password; set => SetField(ref _password, value); }
    public string Username { get => _username; set => SetField(ref _username, value); }
    public string Uuid { get => _uuid; set => SetField(ref _uuid, value); }
    public string Method { get => _method; set => SetField(ref _method, value); }
    public int AlterId { get => _alterId; set => SetField(ref _alterId, value); }
    public string Flow { get => _flow; set => SetField(ref _flow, value); }

    public string Network { get => _network; set => SetField(ref _network, value); }
    public string Path { get => _path; set => SetField(ref _path, value); }
    public string Host { get => _host; set => SetField(ref _host, value); }
    public string ServiceName { get => _serviceName; set => SetField(ref _serviceName, value); }

    public string Security { get => _security; set { if (SetField(ref _security, value)) OnPropertyChanged(nameof(ProtocolLabel)); } }
    public string Sni { get => _sni; set => SetField(ref _sni, value); }
    public string Fingerprint { get => _fingerprint; set => SetField(ref _fingerprint, value); }
    public string Alpn { get => _alpn; set => SetField(ref _alpn, value); }
    public bool Insecure { get => _insecure; set => SetField(ref _insecure, value); }
    public string RealityPublicKey { get => _realityPublicKey; set => SetField(ref _realityPublicKey, value); }
    public string RealityShortId { get => _realityShortId; set => SetField(ref _realityShortId, value); }

    public string Obfs { get => _obfs; set => SetField(ref _obfs, value); }
    public string ObfsPassword { get => _obfsPassword; set => SetField(ref _obfsPassword, value); }

    [JsonIgnore]
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    [JsonIgnore]
    public int? LatencyMs
    {
        get => _latencyMs;
        set
        {
            if (SetField(ref _latencyMs, value))
                OnPropertyChanged(nameof(LatencyText));
        }
    }

    [JsonIgnore]
    public bool IsTestingLatency
    {
        get => _isTestingLatency;
        set
        {
            if (SetField(ref _isTestingLatency, value))
                OnPropertyChanged(nameof(LatencyText));
        }
    }

    [JsonIgnore]
    public NodeCertStatus CertStatus
    {
        get => _certStatus;
        set
        {
            if (SetField(ref _certStatus, value))
            {
                OnPropertyChanged(nameof(CertStatusText));
                OnPropertyChanged(nameof(CertStatusColor));
            }
        }
    }

    [JsonIgnore]
    public string CertErrorDetail
    {
        get => _certErrorDetail;
        set => SetField(ref _certErrorDetail, value);
    }

    [JsonIgnore]
    public string ProtocolLabel => Protocol switch
    {
        ProxyProtocol.Shadowsocks => Method.StartsWith("2022-", StringComparison.OrdinalIgnoreCase) ? "SS-2022" : "SS",
        ProxyProtocol.Vless => Security.Equals("reality", StringComparison.OrdinalIgnoreCase) ? "VLESS+Reality" : "VLESS",
        ProxyProtocol.Vmess => "VMess",
        ProxyProtocol.Trojan => "Trojan",
        ProxyProtocol.Socks5 => "SOCKS5",
        ProxyProtocol.Hysteria2 => "Hysteria2",
        _ => Protocol.ToString()
    };

    [JsonIgnore]
    public string EndpointSummary => $"{Server}:{Port}";

    [JsonIgnore]
    public string LatencyText => IsTestingLatency
        ? "测速中..."
        : LatencyMs switch
        {
            null => "--",
            < 0 => "超时",
            _ => $"{LatencyMs} ms"
        };

    [JsonIgnore]
    public string CertStatusText => CertStatus switch
    {
        NodeCertStatus.Testing => "检测中...",
        NodeCertStatus.NotApplicable => "无需证书",
        NodeCertStatus.Valid => "证书正常",
        NodeCertStatus.X509Error => "509异常",
        NodeCertStatus.NameMismatch => "509域名不符",
        NodeCertStatus.NoCert => "509无证书",
        NodeCertStatus.QuicUdp => "QUIC/UDP",
        NodeCertStatus.Failed => "检测失败",
        _ => "--"
    };

    [JsonIgnore]
    public string CertStatusColor => CertStatus switch
    {
        NodeCertStatus.Valid => "#16A34A",
        NodeCertStatus.X509Error or NodeCertStatus.NameMismatch or NodeCertStatus.NoCert => "#DC2626",
        NodeCertStatus.Failed => "#D97706",
        NodeCertStatus.Testing => "#2563EB",
        _ => "#64748B"
    };

    [JsonIgnore]
    public string DisplayTitle => $"[{ProtocolLabel}] {Name}";

    public ProxyNode Clone() => (ProxyNode)MemberwiseClone();

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public class SubscriptionItem : INotifyPropertyChanged
{
    private string _id = Guid.NewGuid().ToString("N")[..10];
    private string _name = "新订阅";
    private string _url = "";
    private bool _enabled = true;
    private string _lastUpdated = "尚未更新";
    private int _nodeCount;

    public string Id { get => _id; set => SetField(ref _id, value); }
    public string Name { get => _name; set => SetField(ref _name, value); }
    public string Url { get => _url; set => SetField(ref _url, value); }
    public bool Enabled { get => _enabled; set => SetField(ref _enabled, value); }
    public string LastUpdated { get => _lastUpdated; set => SetField(ref _lastUpdated, value); }
    public int NodeCount { get => _nodeCount; set => SetField(ref _nodeCount, value); }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public class ScenarioItem : INotifyPropertyChanged
{
    public const string DirectNodeId = "__DIRECT__";
    public const string BlockNodeId = "__BLOCK__";

    private string _id = Guid.NewGuid().ToString("N")[..10];
    private string _name = "新场景";
    private bool _enabled = true;
    private bool _pinToTray = false;
    private bool _autoFailoverSameRegion = false;
    private bool _autoSelectFastestInRegion = false;
    private string _nodeId = DirectNodeId;
    private bool _useRemoteDns = false;
    private List<string> _processNames = new();
    private List<string> _folderPaths = new();
    private List<string> _domains = new();
    private List<string> _ipCidrs = new();

    // Runtime display helper
    private string _nodeDisplayName = "直连 (DIRECT)";

    public string Id { get => _id; set => SetField(ref _id, value); }
    public string Name { get => _name; set => SetField(ref _name, value); }
    public bool Enabled { get => _enabled; set => SetField(ref _enabled, value); }
    public bool PinToTray { get => _pinToTray; set { if (SetField(ref _pinToTray, value)) OnPropertyChanged(nameof(PinToTrayVisibility)); } }
    public bool AutoFailoverSameRegion
    {
        get => _autoFailoverSameRegion;
        set
        {
            if (SetField(ref _autoFailoverSameRegion, value))
            {
                if (!value && _autoSelectFastestInRegion)
                {
                    _autoSelectFastestInRegion = false;
                    OnPropertyChanged(nameof(AutoSelectFastestInRegion));
                }
                OnPropertyChanged(nameof(AutoFailoverBadgeVisibility));
                OnPropertyChanged(nameof(AutoFailoverBadgeText));
            }
        }
    }
    public bool AutoSelectFastestInRegion
    {
        get => _autoSelectFastestInRegion;
        set
        {
            if (SetField(ref _autoSelectFastestInRegion, value))
                OnPropertyChanged(nameof(AutoFailoverBadgeText));
        }
    }
    public string NodeId { get => _nodeId; set => SetField(ref _nodeId, value); }
    public bool UseRemoteDns { get => _useRemoteDns; set { if (SetField(ref _useRemoteDns, value)) OnPropertyChanged(nameof(DnsBadgeText)); } }

    public List<string> ProcessNames { get => _processNames; set { _processNames = value ?? new(); NotifyRuleSummaries(); } }
    public List<string> FolderPaths { get => _folderPaths; set { _folderPaths = value ?? new(); NotifyRuleSummaries(); } }
    public List<string> Domains { get => _domains; set { _domains = value ?? new(); NotifyRuleSummaries(); } }
    public List<string> IpCidrs { get => _ipCidrs; set { _ipCidrs = value ?? new(); NotifyRuleSummaries(); } }

    [JsonIgnore]
    public string NodeDisplayName { get => _nodeDisplayName; set => SetField(ref _nodeDisplayName, value); }

    [JsonIgnore]
    public string DnsBadgeText => UseRemoteDns ? "远程DNS防污染" : "直连DNS";

    [JsonIgnore]
    public System.Windows.Visibility PinToTrayVisibility => PinToTray
        ? System.Windows.Visibility.Visible
        : System.Windows.Visibility.Collapsed;

    [JsonIgnore]
    public System.Windows.Visibility AutoFailoverBadgeVisibility => AutoFailoverSameRegion
        ? System.Windows.Visibility.Visible
        : System.Windows.Visibility.Collapsed;

    [JsonIgnore]
    public string AutoFailoverBadgeText => AutoFailoverSameRegion && AutoSelectFastestInRegion
        ? Services.LocalizationManager.L("BadgeAutoFastest")
        : Services.LocalizationManager.L("BadgeAutoFailover");

    [JsonIgnore]
    public string RulesSummary
    {
        get
        {
            var parts = new List<string>();
            if (ProcessNames.Count > 0)
            {
                var preview = string.Join(", ", ProcessNames.Take(4));
                if (ProcessNames.Count > 4) preview += $" 等{ProcessNames.Count}个";
                parts.Add($"进程: {preview}");
            }
            if (FolderPaths.Count > 0) parts.Add($"目录: {FolderPaths.Count}个");
            if (Domains.Count > 0) parts.Add($"域名: {Domains.Count}条");
            if (IpCidrs.Count > 0) parts.Add($"IP: {IpCidrs.Count}条");
            return parts.Count == 0 ? "未配置任何进程或规则" : string.Join("  |  ", parts);
        }
    }

    public void NotifyRuleSummaries()
    {
        OnPropertyChanged(nameof(ProcessNames));
        OnPropertyChanged(nameof(FolderPaths));
        OnPropertyChanged(nameof(Domains));
        OnPropertyChanged(nameof(IpCidrs));
        OnPropertyChanged(nameof(RulesSummary));
    }

    public ScenarioItem Clone() => new()
    {
        Id = Id,
        Name = Name,
        Enabled = Enabled,
        PinToTray = PinToTray,
        AutoFailoverSameRegion = AutoFailoverSameRegion,
        AutoSelectFastestInRegion = AutoSelectFastestInRegion,
        NodeId = NodeId,
        UseRemoteDns = UseRemoteDns,
        ProcessNames = new List<string>(ProcessNames),
        FolderPaths = new List<string>(FolderPaths),
        Domains = new List<string>(Domains),
        IpCidrs = new List<string>(IpCidrs),
        NodeDisplayName = NodeDisplayName
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public class AppSettings
{
    public string Theme { get; set; } = "System"; // "System", "Light", or "Dark"
    public string Language { get; set; } = "en";  // "en", "zh-CN", or "zh-TW"
    public bool LaunchOnBoot { get; set; } = false;
    public bool AutoStartScenariosOnBoot { get; set; } = true;
    public bool AutoStartScenariosOnLaunch { get; set; } = true;
    public bool AutoUpdateSubsDaily7Am { get; set; } = true;
    public bool AutoUpdateSubsOnStartup { get; set; } = true;
    public bool StartMinimizedToTray { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool BypassPrivateIp { get; set; } = true;
    public bool AllowInsecureTls { get; set; } = true;
    public bool ClearLogsOnExit { get; set; } = true;
    public string DirectDns { get; set; } = "223.5.5.5";
    public string RemoteDns { get; set; } = "1.1.1.1";
    public string TunStack { get; set; } = "system";
    public int TunMtu { get; set; } = 1400;
    public string LogLevel { get; set; } = "info";
    public string SubscriptionProxy { get; set; } = ""; // Optional e.g. http://127.0.0.1:10808
}

public class AppConfigData
{
    public List<ProxyNode> Nodes { get; set; } = new();
    public List<SubscriptionItem> Subscriptions { get; set; } = new();
    public List<ScenarioItem> Scenarios { get; set; } = new();
    public AppSettings Settings { get; set; } = new();
}

public class ScenarioNodeOption : INotifyPropertyChanged, IDisposable
{
    private bool _isCurrent;

    public string Id { get; }
    public string Name { get; }
    public ProxyNode? Node { get; }

    public bool IsCurrent
    {
        get => _isCurrent;
        set
        {
            if (_isCurrent == value) return;
            _isCurrent = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentIndicatorVisibility));
        }
    }

    public System.Windows.Visibility CurrentIndicatorVisibility =>
        IsCurrent ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    public string LatencyText => Node?.LatencyText ?? "";
    public string CertStatusText => Node?.CertStatusText ?? "";
    public string CertStatusColor => Node?.CertStatusColor ?? "#64748B";
    public string CertErrorDetail => Node?.CertErrorDetail ?? "";

    public ScenarioNodeOption(string id, string name, ProxyNode? node = null)
    {
        Id = id;
        Name = name;
        Node = node;
        if (Node != null)
            Node.PropertyChanged += OnNodePropertyChanged;
    }

    private void OnNodePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProxyNode.LatencyText) or nameof(ProxyNode.LatencyMs) or nameof(ProxyNode.IsTestingLatency))
            OnPropertyChanged(nameof(LatencyText));
        else if (e.PropertyName is nameof(ProxyNode.CertStatusText) or nameof(ProxyNode.CertStatus))
        {
            OnPropertyChanged(nameof(CertStatusText));
            OnPropertyChanged(nameof(CertStatusColor));
        }
        else if (e.PropertyName == nameof(ProxyNode.CertErrorDetail))
            OnPropertyChanged(nameof(CertErrorDetail));
    }

    public override string ToString() => Name;

    public void Dispose()
    {
        if (Node != null)
            Node.PropertyChanged -= OnNodePropertyChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

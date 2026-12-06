using System.Windows;
using BeeXFlow.Models;

namespace BeeXFlow.Views;

public partial class NodeEditorDialog : Window
{
    public ProxyNode ResultNode { get; private set; }

    public NodeEditorDialog(ProxyNode? node = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Services.ThemeManager.ApplyWindowTitleBar(this);
        ResultNode = node?.Clone() ?? new ProxyNode();

        ProtocolCombo.ItemsSource = Enum.GetValues<ProxyProtocol>();
        NetworkCombo.ItemsSource = new[] { "tcp", "ws", "grpc", "httpupgrade" };
        SecurityCombo.ItemsSource = new[] { "none", "tls", "reality" };
        MethodCombo.ItemsSource = new[]
        {
            "2022-blake3-aes-128-gcm",
            "2022-blake3-aes-256-gcm",
            "2022-blake3-chacha20-poly1305",
            "aes-256-gcm",
            "aes-128-gcm",
            "chacha20-ietf-poly1305",
            "auto"
        };

        NameBox.Text = ResultNode.Name;
        ProtocolCombo.SelectedItem = ResultNode.Protocol;
        ServerBox.Text = ResultNode.Server;
        PortBox.Text = ResultNode.Port.ToString();
        GroupBox.Text = ResultNode.Group;
        UuidBox.Text = ResultNode.Uuid;
        UsernameBox.Text = ResultNode.Username;
        PasswordBox.Text = ResultNode.Password;
        MethodCombo.Text = ResultNode.Method;
        FlowBox.Text = ResultNode.Flow;
        NetworkCombo.SelectedItem = string.IsNullOrWhiteSpace(ResultNode.Network) ? "tcp" : ResultNode.Network;
        HostBox.Text = ResultNode.Host;
        PathBox.Text = ResultNode.Path;
        ServiceNameBox.Text = ResultNode.ServiceName;
        SecurityCombo.SelectedItem = string.IsNullOrWhiteSpace(ResultNode.Security) ? "none" : ResultNode.Security;
        SniBox.Text = ResultNode.Sni;
        FpBox.Text = ResultNode.Fingerprint;
        PbkBox.Text = ResultNode.RealityPublicKey;
        SidBox.Text = ResultNode.RealityShortId;
        InsecureCheck.IsChecked = ResultNode.Insecure;

        UpdateFieldVisibility();
    }

    private void ProtocolCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => UpdateFieldVisibility();

    private void UpdateFieldVisibility()
    {
        if (ProtocolCombo.SelectedItem is not ProxyProtocol proto) return;

        UuidPanel.Visibility = proto is ProxyProtocol.Vless or ProxyProtocol.Vmess ? Visibility.Visible : Visibility.Collapsed;
        UsernamePanel.Visibility = proto == ProxyProtocol.Socks5 ? Visibility.Visible : Visibility.Collapsed;
        PasswordPanel.Visibility = proto is ProxyProtocol.Shadowsocks or ProxyProtocol.Trojan or ProxyProtocol.Socks5 or ProxyProtocol.Hysteria2
            ? Visibility.Visible : Visibility.Collapsed;
        MethodFlowPanel.Visibility = proto is ProxyProtocol.Shadowsocks or ProxyProtocol.Vless or ProxyProtocol.Vmess
            ? Visibility.Visible : Visibility.Collapsed;
        FlowSubPanel.Visibility = proto == ProxyProtocol.Vless ? Visibility.Visible : Visibility.Collapsed;
        TransportPanel.Visibility = proto is ProxyProtocol.Vless or ProxyProtocol.Vmess or ProxyProtocol.Trojan
            ? Visibility.Visible : Visibility.Collapsed;
        TlsPanel.Visibility = proto is ProxyProtocol.Vless or ProxyProtocol.Vmess or ProxyProtocol.Trojan or ProxyProtocol.Hysteria2
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ServerBox.Text) || !int.TryParse(PortBox.Text.Trim(), out int port) || port <= 0 || port > 65535)
        {
            System.Windows.MessageBox.Show("请填写有效的服务器地址和端口 (1-65535)。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ResultNode.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? $"{ServerBox.Text.Trim()}:{port}" : NameBox.Text.Trim();
        ResultNode.Protocol = (ProxyProtocol)ProtocolCombo.SelectedItem;
        ResultNode.Server = ServerBox.Text.Trim();
        ResultNode.Port = port;
        ResultNode.Group = string.IsNullOrWhiteSpace(GroupBox.Text) ? "手动添加" : GroupBox.Text.Trim();
        ResultNode.Uuid = UuidBox.Text.Trim();
        ResultNode.Username = UsernameBox.Text.Trim();
        ResultNode.Password = PasswordBox.Text;
        ResultNode.Method = MethodCombo.Text.Trim();
        ResultNode.Flow = FlowBox.Text.Trim();
        ResultNode.Network = (NetworkCombo.SelectedItem as string) ?? "tcp";
        ResultNode.Host = HostBox.Text.Trim();
        ResultNode.Path = PathBox.Text.Trim();
        ResultNode.ServiceName = ServiceNameBox.Text.Trim();
        ResultNode.Security = (SecurityCombo.SelectedItem as string) ?? "none";
        ResultNode.Sni = SniBox.Text.Trim();
        ResultNode.Fingerprint = FpBox.Text.Trim();
        ResultNode.RealityPublicKey = PbkBox.Text.Trim();
        ResultNode.RealityShortId = SidBox.Text.Trim();
        ResultNode.Insecure = InsecureCheck.IsChecked == true;

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

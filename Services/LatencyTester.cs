using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public static class LatencyTester
{
    public static bool RequiresTls(ProxyNode node)
    {
        if (node.Protocol is ProxyProtocol.Shadowsocks or ProxyProtocol.Socks5)
            return false;
        if (node.Protocol is ProxyProtocol.Trojan or ProxyProtocol.Hysteria2)
            return true;
        var sec = (node.Security ?? "none").Trim().ToLowerInvariant();
        return sec is "tls" or "reality" || !string.IsNullOrWhiteSpace(node.RealityPublicKey);
    }

    private static string EffectiveSni(ProxyNode node)
    {
        if (!string.IsNullOrWhiteSpace(node.Sni)) return node.Sni.Trim();
        if (!string.IsNullOrWhiteSpace(node.Host)) return node.Host.Trim();
        return (node.Server ?? "").Trim();
    }

    public static async Task<int> TestTcpAsync(ProxyNode node, int timeoutMs = 3000, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(node.Server) || node.Port <= 0)
        {
            node.IsTestingLatency = false;
            node.LatencyMs = -1;
            return -1;
        }

        node.IsTestingLatency = true;
        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            await client.ConnectAsync(node.Server.Trim(), node.Port, cts.Token);
            sw.Stop();
            var ms = (int)Math.Max(1, sw.ElapsedMilliseconds);
            node.LatencyMs = ms;
            return ms;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return node.LatencyMs ?? -1;
        }
        catch
        {
            node.LatencyMs = -1;
            return -1;
        }
        finally
        {
            node.IsTestingLatency = false;
        }
    }

    public static async Task<NodeCertStatus> TestCertAsync(ProxyNode node, int timeoutMs = 4500, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(node.Server) || node.Port <= 0)
        {
            node.CertErrorDetail = "服务器地址或端口无效";
            node.CertStatus = NodeCertStatus.Failed;
            return node.CertStatus;
        }

        if (!RequiresTls(node))
        {
            node.CertErrorDetail = "该节点未启用 TLS";
            node.CertStatus = NodeCertStatus.NotApplicable;
            return node.CertStatus;
        }

        if (node.Protocol == ProxyProtocol.Hysteria2)
        {
            node.CertErrorDetail = "Hysteria2 基于 QUIC/UDP 传输";
            node.CertStatus = NodeCertStatus.QuicUdp;
            return node.CertStatus;
        }

        node.CertStatus = NodeCertStatus.Testing;
        node.CertErrorDetail = "";

        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(node.Server.Trim(), node.Port, cts.Token);
            sw.Stop();
            node.LatencyMs = (int)Math.Max(1, sw.ElapsedMilliseconds);

            return await InspectTlsCertOnConnectedClientAsync(client, node, cts.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (node.CertStatus == NodeCertStatus.Testing)
                node.CertStatus = NodeCertStatus.Unknown;
            return node.CertStatus;
        }
        catch (Exception ex)
        {
            node.CertErrorDetail = ex.Message;
            node.CertStatus = NodeCertStatus.Failed;
            return node.CertStatus;
        }
    }

    /// <summary>
    /// Probes both TCP latency and TLS x509 certificate status in a single TCP connection.
    /// </summary>
    public static async Task TestLatencyAndCertAsync(ProxyNode node, int timeoutMs = 4500, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(node.Server) || node.Port <= 0)
        {
            node.IsTestingLatency = false;
            node.LatencyMs = -1;
            node.CertErrorDetail = "服务器地址或端口无效";
            node.CertStatus = NodeCertStatus.Failed;
            return;
        }

        node.IsTestingLatency = true;
        bool needTls = RequiresTls(node);
        node.CertErrorDetail = "";
        node.CertStatus = !needTls
            ? NodeCertStatus.NotApplicable
            : (node.Protocol == ProxyProtocol.Hysteria2 ? NodeCertStatus.QuicUdp : NodeCertStatus.Testing);

        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            await client.ConnectAsync(node.Server.Trim(), node.Port, cts.Token);
            sw.Stop();
            node.LatencyMs = (int)Math.Max(1, sw.ElapsedMilliseconds);
            node.IsTestingLatency = false;

            if (needTls && node.Protocol != ProxyProtocol.Hysteria2)
            {
                await InspectTlsCertOnConnectedClientAsync(client, node, cts.Token);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            node.IsTestingLatency = false;
            if (node.CertStatus == NodeCertStatus.Testing)
                node.CertStatus = NodeCertStatus.Unknown;
        }
        catch (Exception ex)
        {
            node.IsTestingLatency = false;
            if (node.LatencyMs is null || sw.IsRunning)
                node.LatencyMs = -1;
            if (node.CertStatus == NodeCertStatus.Testing)
            {
                node.CertErrorDetail = ex.Message;
                node.CertStatus = NodeCertStatus.Failed;
            }
        }
    }

    private static async Task<NodeCertStatus> InspectTlsCertOnConnectedClientAsync(TcpClient client, ProxyNode node, CancellationToken ct)
    {
        var sni = EffectiveSni(node);
        SslPolicyErrors capturedErrors = SslPolicyErrors.None;
        string chainDetail = "";
        bool callbackInvoked = false;

        using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (_, cert, chain, sslPolicyErrors) =>
        {
            callbackInvoked = true;
            capturedErrors = sslPolicyErrors;
            if (chain != null && chain.ChainStatus.Length > 0)
            {
                chainDetail = string.Join("; ", chain.ChainStatus
                    .Select(s => s.Status.ToString())
                    .Distinct());
            }
            if (cert != null && string.IsNullOrEmpty(chainDetail))
            {
                chainDetail = $"Subject: {cert.Subject}";
            }
            return true;
        });

        try
        {
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = sni,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (!callbackInvoked)
            {
                node.CertErrorDetail = ex.Message;
                node.CertStatus = NodeCertStatus.Failed;
                return node.CertStatus;
            }
        }

        if (!callbackInvoked || (capturedErrors & SslPolicyErrors.RemoteCertificateNotAvailable) != 0)
        {
            node.CertErrorDetail = "服务器未提供 TLS 证书";
            node.CertStatus = NodeCertStatus.NoCert;
        }
        else if ((capturedErrors & SslPolicyErrors.RemoteCertificateChainErrors) != 0)
        {
            node.CertErrorDetail = string.IsNullOrEmpty(chainDetail)
                ? "x509: 证书不受信任（自签或未知 CA）"
                : $"x509: {chainDetail}";
            node.CertStatus = NodeCertStatus.X509Error;
        }
        else if ((capturedErrors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0)
        {
            node.CertErrorDetail = $"x509: 证书域名与 SNI ({sni}) 不匹配";
            node.CertStatus = NodeCertStatus.NameMismatch;
        }
        else
        {
            node.CertErrorDetail = $"SNI: {sni}（证书链有效）";
            node.CertStatus = NodeCertStatus.Valid;
        }

        return node.CertStatus;
    }

    public static async Task TestAllAsync(IEnumerable<ProxyNode> nodes, int maxConcurrency = 12, CancellationToken ct = default)
    {
        var list = nodes.ToList();
        foreach (var n in list) n.IsTestingLatency = true;

        using var sem = new SemaphoreSlim(maxConcurrency);
        var tasks = list.Select(async n =>
        {
            try
            {
                await sem.WaitAsync(ct);
                try { await TestTcpAsync(n, 3000, ct); }
                finally { sem.Release(); }
            }
            catch (OperationCanceledException)
            {
                n.IsTestingLatency = false;
            }
        });
        await Task.WhenAll(tasks);
    }

    public static async Task TestAllCertsAsync(IEnumerable<ProxyNode> nodes, int maxConcurrency = 12, CancellationToken ct = default)
    {
        var list = nodes.ToList();
        foreach (var n in list)
        {
            if (RequiresTls(n) && n.Protocol != ProxyProtocol.Hysteria2)
                n.CertStatus = NodeCertStatus.Testing;
        }

        using var sem = new SemaphoreSlim(maxConcurrency);
        var tasks = list.Select(async n =>
        {
            try
            {
                await sem.WaitAsync(ct);
                try { await TestCertAsync(n, 4500, ct); }
                finally { sem.Release(); }
            }
            catch (OperationCanceledException)
            {
                if (n.CertStatus == NodeCertStatus.Testing)
                    n.CertStatus = NodeCertStatus.Unknown;
            }
        });
        await Task.WhenAll(tasks);
    }

    public static async Task TestAllLatencyAndCertAsync(IEnumerable<ProxyNode> nodes, int maxConcurrency = 16, CancellationToken ct = default)
    {
        var list = nodes.ToList();
        foreach (var n in list)
        {
            n.IsTestingLatency = true;
            n.CertStatus = !RequiresTls(n)
                ? NodeCertStatus.NotApplicable
                : (n.Protocol == ProxyProtocol.Hysteria2 ? NodeCertStatus.QuicUdp : NodeCertStatus.Testing);
        }

        using var sem = new SemaphoreSlim(maxConcurrency);
        var tasks = list.Select(async n =>
        {
            try
            {
                await sem.WaitAsync(ct);
                try { await TestLatencyAndCertAsync(n, 4500, ct); }
                finally { sem.Release(); }
            }
            catch (OperationCanceledException)
            {
                n.IsTestingLatency = false;
                if (n.CertStatus == NodeCertStatus.Testing)
                    n.CertStatus = NodeCertStatus.Unknown;
            }
        });
        await Task.WhenAll(tasks);
    }
}

using System.Net;
using System.Net.Http;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public static class SubscriptionService
{
    public const string DefaultFallbackHttpProxy = "http://127.0.0.1:10808";
    public const string DefaultFallbackSocksProxy = "socks5://127.0.0.1:10808";

    public static async Task<(List<ProxyNode> Nodes, string UsedRoute)> FetchSubscriptionAsync(
        SubscriptionItem sub,
        string? customProxy = null,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sub.Url))
            throw new ArgumentException("订阅地址不能为空");

        // Build ordered attempt list:
        // - If user explicitly configured a proxy: customProxy -> direct -> 10808(http) -> 10808(socks5)
        // - Otherwise: direct -> 10808(http) -> 10808(socks5)
        var attempts = new List<(string? Proxy, string Label)>();
        if (!string.IsNullOrWhiteSpace(customProxy))
            attempts.Add((customProxy.Trim(), $"自定义代理({customProxy.Trim()})"));

        attempts.Add((null, "直连"));

        if (!string.Equals(customProxy?.Trim(), DefaultFallbackHttpProxy, StringComparison.OrdinalIgnoreCase))
            attempts.Add((DefaultFallbackHttpProxy, "本地回退代理 127.0.0.1:10808 (HTTP)"));
        if (!string.Equals(customProxy?.Trim(), DefaultFallbackSocksProxy, StringComparison.OrdinalIgnoreCase))
            attempts.Add((DefaultFallbackSocksProxy, "本地回退代理 127.0.0.1:10808 (SOCKS5)"));

        Exception? lastError = null;

        for (int i = 0; i < attempts.Count; i++)
        {
            var (proxyAddr, label) = attempts[i];
            try
            {
                var content = await FetchRawAsync(sub.Url.Trim(), proxyAddr, timeoutSeconds: proxyAddr == null ? 10 : 18, ct);
                var nodes = NodeLinkParser.ParseBatch(content, sub.Name, sub.Id);
                if (nodes.Count == 0)
                    throw new InvalidOperationException("订阅拉取成功，但未解析出任何支持的节点。");

                sub.LastUpdated = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                sub.NodeCount = nodes.Count;
                return (nodes, label);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                if (i < attempts.Count - 1)
                {
                    var nextLabel = attempts[i + 1].Label;
                    log?.Invoke($"[订阅][WARN] 「{sub.Name}」通过 {label} 失败（{ex.Message}），自动切换 {nextLabel} 重试...");
                }
            }
        }

        throw new InvalidOperationException($"所有线路均拉取失败（已自动尝试直连与 10808 端口）：{lastError?.Message}", lastError);
    }

    public static async Task<(int UpdatedSubs, int TotalNodes, bool AnyChanged)> UpdateAllEnabledSubscriptionsAsync(
        AppConfigData config,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        var enabledSubs = config.Subscriptions
            .Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url))
            .ToList();

        if (enabledSubs.Count == 0)
            return (0, 0, false);

        int updatedSubs = 0;
        int totalNodes = 0;
        bool anyChanged = false;

        foreach (var sub in enabledSubs)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var (fetched, usedRoute) = await FetchSubscriptionAsync(sub, config.Settings.SubscriptionProxy, log, ct);
                MergeSubscriptionNodes(config, sub, fetched);
                updatedSubs++;
                totalNodes += fetched.Count;
                anyChanged = true;
                log?.Invoke($"[订阅] 「{sub.Name}」更新成功（{usedRoute}），共 {fetched.Count} 个节点。");
            }
            catch (Exception ex)
            {
                log?.Invoke($"[订阅][ERROR] 「{sub.Name}」更新失败：{ex.Message}");
            }
        }

        if (anyChanged)
            ConfigStore.Save(config);

        return (updatedSubs, totalNodes, anyChanged);
    }

    public static void MergeSubscriptionNodes(AppConfigData config, SubscriptionItem sub, List<ProxyNode> fetched)
    {
        var oldSubNodes = config.Nodes.Where(n => n.SubscriptionId == sub.Id).ToList();
        foreach (var newNode in fetched)
        {
            var matched = oldSubNodes.FirstOrDefault(o =>
                o.Name == newNode.Name &&
                o.Server == newNode.Server &&
                o.Port == newNode.Port &&
                o.Protocol == newNode.Protocol);
            if (matched != null)
            {
                newNode.Id = matched.Id;
                if (matched.Insecure)
                    newNode.Insecure = true;
            }
        }

        config.Nodes.RemoveAll(n => n.SubscriptionId == sub.Id);
        config.Nodes.AddRange(fetched);
    }

    private static async Task<string> FetchRawAsync(string url, string? proxyAddress, int timeoutSeconds, CancellationToken ct)
    {
        using var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        };

        if (!string.IsNullOrWhiteSpace(proxyAddress))
        {
            handler.Proxy = new WebProxy(proxyAddress);
            handler.UseProxy = true;
        }
        else
        {
            // Explicitly bypass system proxy when attempting direct first
            handler.UseProxy = false;
        }

        using var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(timeoutSeconds)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("v2rayN/7.0 clash-verge/2.0 BeeXFlow/0.1");

        var response = await client.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }
}

using System.Collections.Concurrent;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

/// <summary>
/// Monitors scenarios with AutoFailoverSameRegion enabled.
/// Rule: if the bound node has network connectivity AND valid TLS certificate (or needs no TLS),
/// never switch; if it becomes unreachable or its TLS certificate is invalid (e.g. x509),
/// automatically probe same-region nodes and hot-switch to the fastest healthy node in that region.
/// </summary>
public sealed class ScenarioFailoverService : IDisposable
{
    private readonly Func<bool> _isCoreRunning;
    private readonly Func<(List<ScenarioItem> Scenarios, List<ProxyNode> Nodes)> _snapshotProvider;
    private readonly Func<ScenarioItem, string, Task> _onSwitchNode;
    private readonly Action<string> _log;

    private readonly SemaphoreSlim _checkGate = new(1, 1);
    private readonly ConcurrentDictionary<string, DateTime> _lastWarnAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _lastSwitchAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _lastSpeedOptSwitchAt = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private DateTime _lastExpeditedTrigger = DateTime.MinValue;

    public ScenarioFailoverService(
        Func<bool> isCoreRunning,
        Func<(List<ScenarioItem> Scenarios, List<ProxyNode> Nodes)> snapshotProvider,
        Func<ScenarioItem, string, Task> onSwitchNode,
        Action<string> log)
    {
        _isCoreRunning = isCoreRunning;
        _snapshotProvider = snapshotProvider;
        _onSwitchNode = onSwitchNode;
        _log = log;
    }

    public static bool IsNodeHealthy(ProxyNode node)
    {
        if (node.Protocol == ProxyProtocol.Hysteria2)
            return true; // QUIC/UDP cannot be reliably verified by TCP SslStream

        bool hasNetwork = node.LatencyMs is > 0;
        if (!hasNetwork) return false;

        if (!LatencyTester.RequiresTls(node))
            return true;

        return node.CertStatus == NodeCertStatus.Valid;
    }

    private static string DescribeUnhealthyReason(ProxyNode node)
    {
        if (node.LatencyMs is null or <= 0)
            return "连接超时/无法连通";
        return node.CertStatus switch
        {
            NodeCertStatus.X509Error => "509 证书异常",
            NodeCertStatus.NameMismatch => "509 证书域名不符",
            NodeCertStatus.NoCert => "服务器未返回证书",
            NodeCertStatus.Failed => "TLS 握手/证书检测失败",
            _ => "节点不可用"
        };
    }

    public void Start()
    {
        Stop();
        _loopCts = new CancellationTokenSource();
        var ct = _loopCts.Token;
        _loopTask = Task.Run(() => RunLoopAsync(ct), ct);
    }

    public void Stop()
    {
        try { _loopCts?.Cancel(); } catch { }
        try { _loopCts?.Dispose(); } catch { }
        _loopCts = null;
        _loopTask = null;
    }

    /// <summary>
    /// Trigger an expedited check (rate-limited to once per 8 seconds) when sing-box logs an outbound error.
    /// </summary>
    public void NotifyOutboundErrorHint()
    {
        if (!_isCoreRunning()) return;
        var now = DateTime.UtcNow;
        if ((now - _lastExpeditedTrigger).TotalSeconds < 8) return;
        _lastExpeditedTrigger = now;

        var ct = _loopCts?.Token ?? CancellationToken.None;
        if (ct.IsCancellationRequested) return;

        _ = Task.Run(async () =>
        {
            try { await CheckAllEnabledScenariosAsync(ct); }
            catch { }
        }, ct);
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
            while (!ct.IsCancellationRequested)
            {
                if (_isCoreRunning())
                {
                    await CheckAllEnabledScenariosAsync(ct);
                }
                await Task.Delay(TimeSpan.FromSeconds(20), ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    public async Task CheckAllEnabledScenariosAsync(CancellationToken ct = default)
    {
        if (!await _checkGate.WaitAsync(0, ct))
            return;

        try
        {
            if (!_isCoreRunning()) return;

            var (scenarios, nodes) = _snapshotProvider();
            var targets = scenarios
                .Where(s => s.Enabled && s.AutoFailoverSameRegion &&
                            s.NodeId is not (ScenarioItem.DirectNodeId or ScenarioItem.BlockNodeId))
                .ToList();

            if (targets.Count == 0 || nodes.Count == 0)
                return;

            var nodeMap = nodes
                .GroupBy(n => n.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var sc in targets)
            {
                ct.ThrowIfCancellationRequested();
                if (!_isCoreRunning()) return;

                if (_lastSwitchAt.TryGetValue(sc.Id, out var lastSw) && (DateTime.UtcNow - lastSw).TotalSeconds < 12)
                    continue;

                if (!nodeMap.TryGetValue(sc.NodeId, out var currentNode))
                    continue;

                // 1. Probe current bound node first
                await LatencyTester.TestLatencyAndCertAsync(currentNode, timeoutMs: 4000, ct: ct);

                bool currentHealthy = IsNodeHealthy(currentNode);

                // If current node is healthy AND auto-fastest is NOT enabled -> strictly DO NOT switch!
                if (currentHealthy && !sc.AutoSelectFastestInRegion)
                    continue;

                var region = NodeRegionDetector.DetectRegion(currentNode);
                if (!region.IsKnown)
                {
                    if (!currentHealthy)
                    {
                        var reason = DescribeUnhealthyReason(currentNode);
                        LogRateLimited($"noregion_{sc.Id}",
                            $"[WARN] [同地区自切] 场景「{sc.Name}」当前节点「{currentNode.Name}」异常（{reason}），但未能识别其所属地区，跳过自动切换。");
                    }
                    continue;
                }

                var candidates = NodeRegionDetector.GetSameRegionCandidates(currentNode, nodes);
                if (candidates.Count == 0)
                {
                    if (!currentHealthy)
                    {
                        var reason = DescribeUnhealthyReason(currentNode);
                        LogRateLimited($"nocand_{sc.Id}",
                            $"[WARN] [同地区自切] 场景「{sc.Name}」当前{region.DisplayName}节点「{currentNode.Name}」异常（{reason}），但没有其他同地区候选节点。");
                    }
                    continue;
                }

                // If current node is healthy and we're only checking for faster same-region node, enforce speed-opt cooldown (45s)
                if (currentHealthy && _lastSpeedOptSwitchAt.TryGetValue(sc.Id, out var lastOpt) && (DateTime.UtcNow - lastOpt).TotalSeconds < 45)
                    continue;

                // 2. Probe all same-region candidates and choose the fastest node whose network AND cert are BOTH valid
                await LatencyTester.TestAllLatencyAndCertAsync(candidates, maxConcurrency: 12, ct: ct);

                var best = candidates
                    .Where(IsNodeHealthy)
                    .OrderBy(n => n.LatencyMs ?? int.MaxValue)
                    .FirstOrDefault();

                if (!currentHealthy)
                {
                    var reason = DescribeUnhealthyReason(currentNode);
                    if (best == null)
                    {
                        LogRateLimited($"allbad_{sc.Id}",
                            $"[WARN] [同地区自切] 场景「{sc.Name}」当前{region.DisplayName}节点「{currentNode.Name}」异常（{reason}），且同地区其余 {candidates.Count} 个节点均暂不可用。");
                        continue;
                    }

                    _lastSwitchAt[sc.Id] = DateTime.UtcNow;
                    _log($"[INFO] [同地区自切] 场景「{sc.Name}」当前{region.DisplayName}节点「{currentNode.Name}」异常（{reason}），已自动切换至同地区节点「{best.Name}」（{best.LatencyText} · {best.CertStatusText}）。");
                    await _onSwitchNode(sc, best.Id);
                }
                else if (best != null && best.LatencyMs is int bestMs && currentNode.LatencyMs is int curMs)
                {
                    // Auto-select fastest in same region: require meaningful improvement (>= 15ms and >= 15% faster, or >= 25ms faster) to avoid flapping
                    int diff = curMs - bestMs;
                    bool meaningfullyFaster = diff >= 25 || (diff >= 15 && bestMs <= curMs * 0.85);
                    if (meaningfullyFaster)
                    {
                        _lastSwitchAt[sc.Id] = DateTime.UtcNow;
                        _lastSpeedOptSwitchAt[sc.Id] = DateTime.UtcNow;
                        _log($"[INFO] [同地区择优] 场景「{sc.Name}」发现{region.DisplayName}更快且证书有效的节点「{best.Name}」（{best.LatencyText}，原节点「{currentNode.Name}」{currentNode.LatencyText}），已自动热切换。");
                        await _onSwitchNode(sc, best.Id);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _log($"[WARN] [同地区自切] 检测异常：{ex.Message}");
        }
        finally
        {
            _checkGate.Release();
        }
    }

    private void LogRateLimited(string key, string message)
    {
        var now = DateTime.UtcNow;
        if (_lastWarnAt.TryGetValue(key, out var last) && (now - last).TotalSeconds < 60)
            return;
        _lastWarnAt[key] = now;
        _log(message);
    }

    public void Dispose()
    {
        Stop();
        _checkGate.Dispose();
    }
}

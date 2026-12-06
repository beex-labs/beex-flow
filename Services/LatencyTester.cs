using System.Diagnostics;
using System.Net.Sockets;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public static class LatencyTester
{
    public static async Task<int> TestTcpAsync(ProxyNode node, int timeoutMs = 3000)
    {
        if (string.IsNullOrWhiteSpace(node.Server) || node.Port <= 0)
        {
            node.LatencyMs = -1;
            return -1;
        }

        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = new CancellationTokenSource(timeoutMs);
            await client.ConnectAsync(node.Server, node.Port, cts.Token);
            sw.Stop();
            var ms = (int)Math.Max(1, sw.ElapsedMilliseconds);
            node.LatencyMs = ms;
            return ms;
        }
        catch
        {
            node.LatencyMs = -1;
            return -1;
        }
    }

    public static async Task TestAllAsync(IEnumerable<ProxyNode> nodes, int maxConcurrency = 12)
    {
        using var sem = new SemaphoreSlim(maxConcurrency);
        var tasks = nodes.Select(async n =>
        {
            await sem.WaitAsync();
            try { await TestTcpAsync(n); }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }
}

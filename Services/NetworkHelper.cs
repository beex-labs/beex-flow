using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace BeeXFlow.Services;

public static class NetworkHelper
{
    public static List<string> DetectConflictingTunAdapters()
    {
        var conflicts = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (string.Equals(ni.Name, "BeeXFlow", StringComparison.OrdinalIgnoreCase))
                    continue;

                var desc = ni.Description ?? "";
                var name = ni.Name ?? "";
                bool looksLikeTun =
                    desc.Contains("Wintun", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("sing-tun", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("TAP-Windows", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("singbox_tun", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Clash", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Meta", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("utun", StringComparison.OrdinalIgnoreCase);

                if (looksLikeTun)
                {
                    var ips = ni.GetIPProperties().UnicastAddresses
                        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                        .Select(a => a.Address.ToString());
                    var ipStr = string.Join(", ", ips);
                    conflicts.Add(string.IsNullOrEmpty(ipStr) ? name : $"{name} ({ipStr})");
                }
            }
        }
        catch { }
        return conflicts;
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public record SingBoxBuildResult(
    string Json,
    int ActiveScenarioCount,
    List<string> Warnings,
    HashSet<string> RegisteredScenarioIds,
    HashSet<string> RegisteredNodeTags);

public static class SingBoxConfigBuilder
{
    public static string GetScenarioSelectorTag(string scenarioId) => $"sc_{scenarioId}";
    public static string GetNodeOutboundTag(string nodeId) => $"node_{nodeId}";

    public static SingBoxBuildResult Build(AppConfigData config)
    {
        var warnings = new List<string>();
        var settings = config.Settings ?? new AppSettings();
        var nodeMap = config.Nodes.ToDictionary(n => n.Id, n => n);

        var dnsServers = new List<Dictionary<string, object>>
        {
            new()
            {
                ["tag"] = "dns_direct",
                ["type"] = "udp",
                ["server"] = string.IsNullOrWhiteSpace(settings.DirectDns) ? "223.5.5.5" : settings.DirectDns.Trim()
            }
        };

        var dnsRules = new List<Dictionary<string, object>>();
        var remoteDnsCreated = new HashSet<string>();

        var outbounds = new List<Dictionary<string, object>>
        {
            new()
            {
                ["type"] = "direct",
                ["tag"] = "direct"
            }
        };
        var registeredNodeTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "direct" };
        var registeredScenarioIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Pre-create outbounds for ALL valid nodes in config.Nodes (not only currently bound ones)
        // so one-click node switching in Scenarios page and Tray hover submenu works live via Clash API
        // with ZERO sing-box reload and ZERO interruption to other scenarios!
        var scenarioNodeTagsOrdered = new List<string>();
        foreach (var node in config.Nodes)
        {
            if (!IsValidNodeForOutbound(node)) continue;

            var tag = GetNodeOutboundTag(node.Id);
            if (registeredNodeTags.Add(tag))
            {
                outbounds.Add(BuildOutbound(node, tag, settings.AllowInsecureTls));
                scenarioNodeTagsOrdered.Add(tag);
            }
        }

        var routeRules = new List<Dictionary<string, object>>
        {
            new() { ["action"] = "sniff" },
            new() { ["protocol"] = "dns", ["action"] = "hijack-dns" },
            new()
            {
                ["process_name"] = new[] { "BeeXFlow.exe", "sing-box.exe" },
                ["outbound"] = "direct"
            }
        };

        if (settings.BypassPrivateIp)
        {
            routeRules.Add(new Dictionary<string, object>
            {
                ["ip_is_private"] = true,
                ["outbound"] = "direct"
            });
        }

        var enabledProcRouteRules = new List<Dictionary<string, object>>();
        var enabledDomainIpRouteRules = new List<Dictionary<string, object>>();
        var disabledRouteRules = new List<Dictionary<string, object>>();

        var enabledProcDnsRules = new List<Dictionary<string, object>>();
        var enabledDomainDnsRules = new List<Dictionary<string, object>>();
        var disabledDnsRules = new List<Dictionary<string, object>>();

        int activeCount = 0;

        foreach (var sc in config.Scenarios)
        {
            var procs = sc.ProcessNames
                .Select(p => p.Trim())
                .Where(p => !string.IsNullOrEmpty(p))
                .SelectMany(p => p.Contains('.') ? new[] { p } : new[] { p, p + ".exe" })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var folders = sc.FolderPaths
                .Select(f => f.Trim().TrimEnd('\\'))
                .Where(f => !string.IsNullOrEmpty(f))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var domains = sc.Domains
                .Select(d => d.Trim())
                .Where(d => !string.IsNullOrEmpty(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var ipCidrs = sc.IpCidrs
                .Select(ip => ip.Trim())
                .Where(ip => !string.IsNullOrEmpty(ip))
                .Select(ip => ip.Contains('/') ? ip : (ip.Contains(':') ? $"{ip}/128" : $"{ip}/32"))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (procs.Count == 0 && folders.Count == 0 && domains.Count == 0 && ipCidrs.Count == 0)
            {
                if (sc.Enabled)
                    warnings.Add($"场景「{sc.Name}」未配置任何进程或规则，已跳过。");
                continue;
            }

            bool isBlock = sc.NodeId == ScenarioItem.BlockNodeId;
            bool isDirect = sc.NodeId == ScenarioItem.DirectNodeId;

            if (isBlock)
            {
                // Reject-action scenario only emits rules when enabled
                if (!sc.Enabled) continue;

                void AddRejectRule(List<Dictionary<string, object>> bucket, string matchKey, object matchValue)
                    => bucket.Add(new Dictionary<string, object> { [matchKey] = matchValue, ["action"] = "reject" });

                if (procs.Count > 0) AddRejectRule(enabledProcRouteRules, "process_name", procs);
                if (folders.Count > 0) AddRejectRule(enabledProcRouteRules, "process_path_regex", folders.Select(FolderToRegex).ToList());
                if (domains.Count > 0) AddRejectRule(enabledDomainIpRouteRules, "domain_suffix", domains);
                if (ipCidrs.Count > 0) AddRejectRule(enabledDomainIpRouteRules, "ip_cidr", ipCidrs);
                activeCount++;
                continue;
            }

            string targetOutboundTag = "direct";
            if (!isDirect)
            {
                if (!nodeMap.TryGetValue(sc.NodeId, out var node) || !registeredNodeTags.Contains(GetNodeOutboundTag(node.Id)))
                {
                    if (sc.Enabled)
                        warnings.Add($"场景「{sc.Name}」绑定的节点不存在或配置无效，已跳过。");
                    continue;
                }
                targetOutboundTag = GetNodeOutboundTag(node.Id);
            }

            // Create a dedicated per-scenario `selector` outbound so this scenario can be toggled ON/OFF
            // independently at runtime via Clash API PUT /proxies/sc_<id> with ZERO impact on other scenarios!
            var selectorTag = GetScenarioSelectorTag(sc.Id);
            var selectorChoices = new List<string>();
            if (targetOutboundTag != "direct")
                selectorChoices.Add(targetOutboundTag);
            foreach (var nt in scenarioNodeTagsOrdered)
            {
                if (!selectorChoices.Contains(nt))
                    selectorChoices.Add(nt);
            }
            selectorChoices.Add("direct");

            var defaultChoice = sc.Enabled ? targetOutboundTag : "direct";

            outbounds.Add(new Dictionary<string, object>
            {
                ["type"] = "selector",
                ["tag"] = selectorTag,
                ["outbounds"] = selectorChoices,
                ["default"] = defaultChoice
            });
            registeredScenarioIds.Add(sc.Id);

            // Per-scenario Remote DNS anti-pollution (routes DNS through the scenario's own selector!
            // So when the scenario is toggled OFF -> direct, its DNS automatically falls back to direct too!)
            if (sc.UseRemoteDns && targetOutboundTag != "direct")
            {
                var dnsTag = $"dns_sc_{sc.Id}";
                if (remoteDnsCreated.Add(dnsTag))
                {
                    var remoteServer = string.IsNullOrWhiteSpace(settings.RemoteDns) ? "1.1.1.1" : settings.RemoteDns.Trim();
                    dnsServers.Add(new Dictionary<string, object>
                    {
                        ["tag"] = dnsTag,
                        ["type"] = "https",
                        ["server"] = remoteServer,
                        ["detour"] = selectorTag
                    });
                }

                var targetProcDns = sc.Enabled ? enabledProcDnsRules : disabledDnsRules;
                var targetDomainDns = sc.Enabled ? enabledDomainDnsRules : disabledDnsRules;

                if (procs.Count > 0)
                    targetProcDns.Add(new Dictionary<string, object> { ["process_name"] = procs, ["server"] = dnsTag });
                if (folders.Count > 0)
                    targetProcDns.Add(new Dictionary<string, object> { ["process_path_regex"] = folders.Select(FolderToRegex).ToList(), ["server"] = dnsTag });
                if (domains.Count > 0)
                    targetDomainDns.Add(new Dictionary<string, object> { ["domain_suffix"] = domains, ["server"] = dnsTag });
            }

            void AddSelectorRule(List<Dictionary<string, object>> bucket, string matchKey, object matchValue)
                => bucket.Add(new Dictionary<string, object> { [matchKey] = matchValue, ["outbound"] = selectorTag });

            var targetProcRoutes = sc.Enabled ? enabledProcRouteRules : disabledRouteRules;
            var targetDomainIpRoutes = sc.Enabled ? enabledDomainIpRouteRules : disabledRouteRules;

            if (procs.Count > 0) AddSelectorRule(targetProcRoutes, "process_name", procs);
            if (folders.Count > 0) AddSelectorRule(targetProcRoutes, "process_path_regex", folders.Select(FolderToRegex).ToList());
            if (domains.Count > 0) AddSelectorRule(targetDomainIpRoutes, "domain_suffix", domains);
            if (ipCidrs.Count > 0) AddSelectorRule(targetDomainIpRoutes, "ip_cidr", ipCidrs);

            if (sc.Enabled) activeCount++;
        }

        // Strict priority order:
        // 1. Enabled scenarios' process / folder rules (app-specific rules always win over domain/IP rules)
        // 2. Enabled scenarios' domain / IP rules
        // 3. Disabled scenarios' rules (pre-registered for zero-restart hot-toggle, never shadowing enabled scenarios)
        routeRules.AddRange(enabledProcRouteRules);
        routeRules.AddRange(enabledDomainIpRouteRules);
        routeRules.AddRange(disabledRouteRules);

        dnsRules.AddRange(enabledProcDnsRules);
        dnsRules.AddRange(enabledDomainDnsRules);
        dnsRules.AddRange(disabledDnsRules);

        var dnsObj = new Dictionary<string, object>
        {
            ["servers"] = dnsServers,
            ["final"] = "dns_direct",
            ["strategy"] = "prefer_ipv4"
        };
        if (dnsRules.Count > 0)
            dnsObj["rules"] = dnsRules;

        var root = new Dictionary<string, object>
        {
            ["log"] = new Dictionary<string, object>
            {
                ["level"] = string.IsNullOrWhiteSpace(settings.LogLevel) ? "info" : settings.LogLevel,
                ["timestamp"] = true
            },
            ["experimental"] = new Dictionary<string, object>
            {
                ["clash_api"] = new Dictionary<string, object>
                {
                    ["external_controller"] = "127.0.0.1:19090"
                }
            },
            ["dns"] = dnsObj,
            ["inbounds"] = new List<Dictionary<string, object>>
            {
                new()
                {
                    ["type"] = "tun",
                    ["tag"] = "tun-in",
                    ["interface_name"] = "BeeXFlow",
                    ["address"] = new[] { "172.19.0.1/30" },
                    ["mtu"] = settings.TunMtu is >= 1280 and <= 9000 ? settings.TunMtu : 1400,
                    ["auto_route"] = true,
                    ["strict_route"] = false,
                    ["stack"] = string.IsNullOrWhiteSpace(settings.TunStack) ? "system" : settings.TunStack
                }
            },
            ["outbounds"] = outbounds,
            ["route"] = new Dictionary<string, object>
            {
                ["auto_detect_interface"] = true,
                ["default_domain_resolver"] = "dns_direct",
                ["rules"] = routeRules,
                ["final"] = "direct"
            }
        };

        var json = JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
        return new SingBoxBuildResult(json, activeCount, warnings, registeredScenarioIds, registeredNodeTags);
    }

    private static bool IsValidNodeForOutbound(ProxyNode node)
    {
        if (string.IsNullOrWhiteSpace(node.Server) || node.Port is <= 0 or > 65535)
            return false;
        if (node.Protocol is ProxyProtocol.Vless or ProxyProtocol.Vmess && string.IsNullOrWhiteSpace(node.Uuid))
            return false;
        return true;
    }

    private static string FolderToRegex(string folderPath)
    {
        var escaped = Regex.Escape(folderPath.TrimEnd('\\') + "\\");
        return $"(?i)^{escaped}";
    }

    private static Dictionary<string, object> BuildOutbound(ProxyNode node, string tag, bool globalAllowInsecure)
    {
        var ob = new Dictionary<string, object>
        {
            ["tag"] = tag,
            ["server"] = node.Server.Trim(),
            ["server_port"] = node.Port
        };

        switch (node.Protocol)
        {
            case ProxyProtocol.Shadowsocks:
                ob["type"] = "shadowsocks";
                ob["method"] = string.IsNullOrWhiteSpace(node.Method) ? "aes-256-gcm" : node.Method.Trim();
                ob["password"] = node.Password ?? "";
                break;

            case ProxyProtocol.Vless:
                ob["type"] = "vless";
                ob["uuid"] = node.Uuid.Trim();
                if (!string.IsNullOrWhiteSpace(node.Flow))
                    ob["flow"] = node.Flow.Trim();
                AttachTls(ob, node, forceTls: false, globalAllowInsecure: globalAllowInsecure);
                AttachTransport(ob, node);
                break;

            case ProxyProtocol.Vmess:
                ob["type"] = "vmess";
                ob["uuid"] = node.Uuid.Trim();
                ob["security"] = string.IsNullOrWhiteSpace(node.Method) ? "auto" : node.Method.Trim();
                ob["alter_id"] = node.AlterId;
                AttachTls(ob, node, forceTls: false, globalAllowInsecure: globalAllowInsecure);
                AttachTransport(ob, node);
                break;

            case ProxyProtocol.Trojan:
                ob["type"] = "trojan";
                ob["password"] = node.Password ?? "";
                AttachTls(ob, node, forceTls: true, globalAllowInsecure: globalAllowInsecure);
                AttachTransport(ob, node);
                break;

            case ProxyProtocol.Socks5:
                ob["type"] = "socks";
                ob["version"] = "5";
                if (!string.IsNullOrWhiteSpace(node.Username))
                    ob["username"] = node.Username;
                if (!string.IsNullOrWhiteSpace(node.Password))
                    ob["password"] = node.Password;
                break;

            case ProxyProtocol.Hysteria2:
                ob["type"] = "hysteria2";
                ob["password"] = node.Password ?? "";
                AttachTls(ob, node, forceTls: true, globalAllowInsecure: globalAllowInsecure);
                if (!string.IsNullOrWhiteSpace(node.Obfs))
                {
                    ob["obfs"] = new Dictionary<string, object>
                    {
                        ["type"] = node.Obfs.Trim(),
                        ["password"] = node.ObfsPassword ?? ""
                    };
                }
                break;
        }

        return ob;
    }

    private static void AttachTls(Dictionary<string, object> ob, ProxyNode node, bool forceTls, bool globalAllowInsecure)
    {
        var sec = (node.Security ?? "none").Trim().ToLowerInvariant();
        bool isReality = !string.IsNullOrWhiteSpace(node.RealityPublicKey);
        bool isTls = forceTls || sec == "tls" || sec == "reality" || isReality;
        if (!isTls) return;

        var tls = new Dictionary<string, object>
        {
            ["enabled"] = true
        };

        var sni = !string.IsNullOrWhiteSpace(node.Sni) ? node.Sni.Trim()
                : !string.IsNullOrWhiteSpace(node.Host) ? node.Host.Trim()
                : node.Server.Trim();
        if (!string.IsNullOrWhiteSpace(sni))
            tls["server_name"] = sni;

        if ((node.Insecure || globalAllowInsecure) && !isReality)
            tls["insecure"] = true;

        if (!string.IsNullOrWhiteSpace(node.Alpn) && !isReality)
        {
            var alpns = node.Alpn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (alpns.Length > 0) tls["alpn"] = alpns;
        }

        var fp = string.IsNullOrWhiteSpace(node.Fingerprint) ? (isReality ? "chrome" : "") : node.Fingerprint.Trim();
        if (!string.IsNullOrWhiteSpace(fp))
        {
            tls["utls"] = new Dictionary<string, object>
            {
                ["enabled"] = true,
                ["fingerprint"] = fp
            };
        }

        if (isReality)
        {
            var reality = new Dictionary<string, object>
            {
                ["enabled"] = true,
                ["public_key"] = node.RealityPublicKey.Trim()
            };
            if (!string.IsNullOrWhiteSpace(node.RealityShortId))
                reality["short_id"] = node.RealityShortId.Trim();
            tls["reality"] = reality;
        }

        ob["tls"] = tls;
    }

    private static void AttachTransport(Dictionary<string, object> ob, ProxyNode node)
    {
        var net = (node.Network ?? "tcp").Trim().ToLowerInvariant();
        if (net is "" or "tcp" or "raw") return;

        switch (net)
        {
            case "ws":
                var ws = new Dictionary<string, object>
                {
                    ["type"] = "ws",
                    ["path"] = string.IsNullOrWhiteSpace(node.Path) ? "/" : node.Path.Trim()
                };
                if (!string.IsNullOrWhiteSpace(node.Host))
                {
                    ws["headers"] = new Dictionary<string, string>
                    {
                        ["Host"] = node.Host.Trim()
                    };
                }
                ob["transport"] = ws;
                break;

            case "grpc":
                var grpc = new Dictionary<string, object>
                {
                    ["type"] = "grpc",
                    ["service_name"] = string.IsNullOrWhiteSpace(node.ServiceName) ? node.Path.Trim() : node.ServiceName.Trim()
                };
                ob["transport"] = grpc;
                break;

            case "httpupgrade":
                var hu = new Dictionary<string, object>
                {
                    ["type"] = "httpupgrade",
                    ["path"] = string.IsNullOrWhiteSpace(node.Path) ? "/" : node.Path.Trim()
                };
                if (!string.IsNullOrWhiteSpace(node.Host))
                    hu["host"] = node.Host.Trim();
                ob["transport"] = hu;
                break;
        }
    }
}

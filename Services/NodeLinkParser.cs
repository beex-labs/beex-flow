using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public static class NodeLinkParser
{
    public static List<ProxyNode> ParseBatch(string rawText, string group = "剪贴板导入", string? subscriptionId = null)
    {
        var result = new List<ProxyNode>();
        if (string.IsNullOrWhiteSpace(rawText)) return result;

        var trimmed = rawText.Trim();

        // 1. Check if it looks like Clash / Mihomo YAML subscription
        if (Regex.IsMatch(trimmed, @"(?m)^proxies\s*:"))
        {
            var yamlNodes = ParseClashYaml(trimmed, group, subscriptionId);
            if (yamlNodes.Count > 0) return yamlNodes;
        }

        // 2. Try parsing lines directly first
        var directNodes = ParseLines(trimmed, group, subscriptionId);
        if (directNodes.Count > 0) return directNodes;

        // 3. Otherwise try Base64-decoding the whole subscription payload
        var decoded = TryBase64Decode(trimmed);
        if (!string.IsNullOrWhiteSpace(decoded))
        {
            if (Regex.IsMatch(decoded, @"(?m)^proxies\s*:"))
            {
                var yamlNodes = ParseClashYaml(decoded, group, subscriptionId);
                if (yamlNodes.Count > 0) return yamlNodes;
            }
            return ParseLines(decoded, group, subscriptionId);
        }

        return result;
    }

    private static List<ProxyNode> ParseLines(string text, string group, string? subscriptionId)
    {
        var list = new List<ProxyNode>();
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
            var node = ParseSingleUri(line, group, subscriptionId);
            if (node != null) list.Add(node);
        }
        return list;
    }

    public static ProxyNode? ParseSingleUri(string uri, string group = "剪贴板导入", string? subscriptionId = null)
    {
        if (string.IsNullOrWhiteSpace(uri)) return null;
        uri = uri.Trim();
        try
        {
            if (uri.StartsWith("ss://", StringComparison.OrdinalIgnoreCase))
                return ParseShadowsocks(uri, group, subscriptionId);
            if (uri.StartsWith("vless://", StringComparison.OrdinalIgnoreCase))
                return ParseVless(uri, group, subscriptionId);
            if (uri.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
                return ParseVmess(uri, group, subscriptionId);
            if (uri.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase))
                return ParseTrojan(uri, group, subscriptionId);
            if (uri.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase) ||
                uri.StartsWith("socks://", StringComparison.OrdinalIgnoreCase))
                return ParseSocks5(uri, group, subscriptionId);
            if (uri.StartsWith("hysteria2://", StringComparison.OrdinalIgnoreCase) ||
                uri.StartsWith("hy2://", StringComparison.OrdinalIgnoreCase))
                return ParseHysteria2(uri, group, subscriptionId);
        }
        catch
        {
            return null;
        }
        return null;
    }

    private static ProxyNode? ParseShadowsocks(string uri, string group, string? subscriptionId)
    {
        var body = uri["ss://".Length..];
        var (mainPart, query, remark) = SplitUriParts(body);

        string userInfo;
        string hostPort;
        int atIdx = mainPart.LastIndexOf('@');
        if (atIdx >= 0)
        {
            userInfo = mainPart[..atIdx];
            hostPort = mainPart[(atIdx + 1)..];
        }
        else
        {
            var decoded = TryBase64Decode(mainPart);
            if (string.IsNullOrEmpty(decoded)) return null;
            int decAt = decoded.LastIndexOf('@');
            if (decAt < 0) return null;
            userInfo = decoded[..decAt];
            hostPort = decoded[(decAt + 1)..];
        }

        string method;
        string password;
        if (userInfo.Contains(':'))
        {
            int colon = userInfo.IndexOf(':');
            method = SafePercentDecode(userInfo[..colon]);
            password = SafePercentDecode(userInfo[(colon + 1)..]);
        }
        else
        {
            var decUser = TryBase64Decode(userInfo);
            if (string.IsNullOrEmpty(decUser) || !decUser.Contains(':')) return null;
            int colon = decUser.IndexOf(':');
            method = decUser[..colon];
            password = decUser[(colon + 1)..];
        }

        if (!TrySplitHostPort(hostPort, out var host, out var port)) return null;

        return new ProxyNode
        {
            Name = string.IsNullOrWhiteSpace(remark) ? $"{host}:{port}" : remark,
            Protocol = ProxyProtocol.Shadowsocks,
            Server = host,
            Port = port,
            Method = method.Trim(),
            Password = password,
            Group = group,
            SubscriptionId = subscriptionId
        };
    }

    private static ProxyNode? ParseVless(string uri, string group, string? subscriptionId)
    {
        var body = uri["vless://".Length..];
        var (mainPart, query, remark) = SplitUriParts(body);
        int atIdx = mainPart.LastIndexOf('@');
        if (atIdx < 0) return null;

        var uuid = SafePercentDecode(mainPart[..atIdx]);
        var hostPort = mainPart[(atIdx + 1)..];
        if (!TrySplitHostPort(hostPort, out var host, out var port)) return null;

        var q = ParseQuery(query);
        var security = GetQ(q, "security", "none").ToLowerInvariant();
        var network = GetQ(q, "type", "tcp").ToLowerInvariant();

        var wsHost = GetQ(q, "host", "");
        return new ProxyNode
        {
            Name = string.IsNullOrWhiteSpace(remark) ? $"{host}:{port}" : remark,
            Protocol = ProxyProtocol.Vless,
            Server = host,
            Port = port,
            Uuid = uuid,
            Flow = GetQ(q, "flow", ""),
            Security = security,
            Sni = GetQ(q, "sni", GetQ(q, "peer", GetQ(q, "servername", wsHost))),
            Fingerprint = GetQ(q, "fp", "chrome"),
            Alpn = GetQ(q, "alpn", ""),
            Insecure = IsTruthy(GetQ(q, "allowInsecure", GetQ(q, "insecure", GetQ(q, "skip-cert-verify", GetQ(q, "allow_insecure", "0"))))),
            RealityPublicKey = GetQ(q, "pbk", ""),
            RealityShortId = GetQ(q, "sid", ""),
            Network = network,
            Path = GetQ(q, "path", ""),
            Host = wsHost,
            ServiceName = GetQ(q, "serviceName", ""),
            Group = group,
            SubscriptionId = subscriptionId
        };
    }

    private static ProxyNode? ParseVmess(string uri, string group, string? subscriptionId)
    {
        var b64 = uri["vmess://".Length..].Trim();
        var jsonStr = TryBase64Decode(b64);
        if (string.IsNullOrWhiteSpace(jsonStr)) return null;

        using var doc = JsonDocument.Parse(jsonStr);
        var root = doc.RootElement;

        var host = GetJsonStr(root, "add");
        var port = GetJsonInt(root, "port", 443);
        var uuid = GetJsonStr(root, "id");
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(uuid)) return null;

        var remark = GetJsonStr(root, "ps");
        var tls = GetJsonStr(root, "tls");
        var net = GetJsonStr(root, "net");
        if (string.IsNullOrWhiteSpace(net)) net = "tcp";

        return new ProxyNode
        {
            Name = string.IsNullOrWhiteSpace(remark) ? $"{host}:{port}" : remark,
            Protocol = ProxyProtocol.Vmess,
            Server = host,
            Port = port,
            Uuid = uuid,
            AlterId = GetJsonInt(root, "aid", 0),
            Method = string.IsNullOrWhiteSpace(GetJsonStr(root, "scy")) ? "auto" : GetJsonStr(root, "scy"),
            Network = net.ToLowerInvariant(),
            Host = GetJsonStr(root, "host"),
            Path = GetJsonStr(root, "path"),
            ServiceName = net.Equals("grpc", StringComparison.OrdinalIgnoreCase) ? GetJsonStr(root, "path") : "",
            Security = tls.Equals("tls", StringComparison.OrdinalIgnoreCase) ? "tls" : "none",
            Sni = string.IsNullOrWhiteSpace(GetJsonStr(root, "sni")) ? GetJsonStr(root, "host") : GetJsonStr(root, "sni"),
            Fingerprint = string.IsNullOrWhiteSpace(GetJsonStr(root, "fp")) ? "chrome" : GetJsonStr(root, "fp"),
            Alpn = GetJsonStr(root, "alpn"),
            Insecure = IsTruthy(GetJsonStr(root, "skip-cert-verify"))
                || IsTruthy(GetJsonStr(root, "allowInsecure"))
                || IsTruthy(GetJsonStr(root, "insecure"))
                || IsTruthy(GetJsonStr(root, "allow_insecure")),
            Group = group,
            SubscriptionId = subscriptionId
        };
    }

    private static ProxyNode? ParseTrojan(string uri, string group, string? subscriptionId)
    {
        var body = uri["trojan://".Length..];
        var (mainPart, query, remark) = SplitUriParts(body);
        int atIdx = mainPart.LastIndexOf('@');
        if (atIdx < 0) return null;

        var password = SafePercentDecode(mainPart[..atIdx]);
        var hostPort = mainPart[(atIdx + 1)..];
        if (!TrySplitHostPort(hostPort, out var host, out var port)) return null;

        var q = ParseQuery(query);
        var security = GetQ(q, "security", "tls").ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(security)) security = "tls";

        var wsHost = GetQ(q, "host", "");
        return new ProxyNode
        {
            Name = string.IsNullOrWhiteSpace(remark) ? $"{host}:{port}" : remark,
            Protocol = ProxyProtocol.Trojan,
            Server = host,
            Port = port,
            Password = password,
            Security = security,
            Sni = GetQ(q, "sni", GetQ(q, "peer", GetQ(q, "servername", wsHost))),
            Fingerprint = GetQ(q, "fp", "chrome"),
            Alpn = GetQ(q, "alpn", ""),
            Insecure = IsTruthy(GetQ(q, "allowInsecure", GetQ(q, "insecure", GetQ(q, "skip-cert-verify", GetQ(q, "allow_insecure", "0"))))),
            RealityPublicKey = GetQ(q, "pbk", ""),
            RealityShortId = GetQ(q, "sid", ""),
            Network = GetQ(q, "type", "tcp").ToLowerInvariant(),
            Path = GetQ(q, "path", ""),
            Host = wsHost,
            ServiceName = GetQ(q, "serviceName", ""),
            Group = group,
            SubscriptionId = subscriptionId
        };
    }

    private static ProxyNode? ParseSocks5(string uri, string group, string? subscriptionId)
    {
        var prefixLen = uri.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase) ? "socks5://".Length : "socks://".Length;
        var body = uri[prefixLen..];
        var (mainPart, _, remark) = SplitUriParts(body);

        string username = "";
        string password = "";
        string hostPort = mainPart;

        int atIdx = mainPart.LastIndexOf('@');
        if (atIdx >= 0)
        {
            var userInfo = mainPart[..atIdx];
            hostPort = mainPart[(atIdx + 1)..];
            if (userInfo.Contains(':'))
            {
                int colon = userInfo.IndexOf(':');
                username = SafePercentDecode(userInfo[..colon]);
                password = SafePercentDecode(userInfo[(colon + 1)..]);
            }
            else
            {
                var dec = TryBase64Decode(userInfo);
                if (!string.IsNullOrEmpty(dec) && dec.Contains(':'))
                {
                    int colon = dec.IndexOf(':');
                    username = dec[..colon];
                    password = dec[(colon + 1)..];
                }
            }
        }
        else if (!mainPart.Contains(':'))
        {
            var dec = TryBase64Decode(mainPart);
            if (!string.IsNullOrEmpty(dec))
            {
                int decAt = dec.LastIndexOf('@');
                if (decAt >= 0)
                {
                    var u = dec[..decAt];
                    hostPort = dec[(decAt + 1)..];
                    int colon = u.IndexOf(':');
                    if (colon >= 0) { username = u[..colon]; password = u[(colon + 1)..]; }
                }
                else
                {
                    hostPort = dec;
                }
            }
        }

        if (!TrySplitHostPort(hostPort, out var host, out var port)) return null;

        return new ProxyNode
        {
            Name = string.IsNullOrWhiteSpace(remark) ? $"SOCKS5 {host}:{port}" : remark,
            Protocol = ProxyProtocol.Socks5,
            Server = host,
            Port = port,
            Username = username,
            Password = password,
            Group = group,
            SubscriptionId = subscriptionId
        };
    }

    private static ProxyNode? ParseHysteria2(string uri, string group, string? subscriptionId)
    {
        var prefixLen = uri.StartsWith("hysteria2://", StringComparison.OrdinalIgnoreCase) ? "hysteria2://".Length : "hy2://".Length;
        var body = uri[prefixLen..];
        var (mainPart, query, remark) = SplitUriParts(body);
        int atIdx = mainPart.LastIndexOf('@');
        if (atIdx < 0) return null;

        var password = SafePercentDecode(mainPart[..atIdx]);
        var hostPort = mainPart[(atIdx + 1)..];
        if (!TrySplitHostPort(hostPort, out var host, out var port)) return null;

        var q = ParseQuery(query);
        return new ProxyNode
        {
            Name = string.IsNullOrWhiteSpace(remark) ? $"{host}:{port}" : remark,
            Protocol = ProxyProtocol.Hysteria2,
            Server = host,
            Port = port,
            Password = password,
            Security = "tls",
            Sni = GetQ(q, "sni", GetQ(q, "peer", GetQ(q, "servername", ""))),
            Insecure = IsTruthy(GetQ(q, "insecure", GetQ(q, "allowInsecure", GetQ(q, "skip-cert-verify", GetQ(q, "allow_insecure", "0"))))),
            Obfs = GetQ(q, "obfs", ""),
            ObfsPassword = GetQ(q, "obfs-password", ""),
            Group = group,
            SubscriptionId = subscriptionId
        };
    }

    // Lightweight Clash / Mihomo YAML proxies: section parser (supports both inline {...} and multi-line YAML items)
    private static List<ProxyNode> ParseClashYaml(string yaml, string group, string? subscriptionId)
    {
        var nodes = new List<ProxyNode>();
        var lines = yaml.Split(new[] { '\r', '\n' });
        bool inProxies = false;
        Dictionary<string, string>? current = null;
        int itemIndent = -1;
        var sectionStack = new Stack<(int Indent, string Key)>();

        string? CurrentPrefix()
            => sectionStack.Count == 0 ? null : string.Join(".", sectionStack.Reverse().Select(s => s.Key));

        void FlushCurrent()
        {
            if (current == null || current.Count == 0) return;
            var node = BuildNodeFromClashMap(current, group, subscriptionId);
            if (node != null) nodes.Add(node);
            current = null;
            sectionStack.Clear();
        }

        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;

            int indent = raw.Length - raw.TrimStart().Length;

            if (indent == 0 && !trimmed.StartsWith('-'))
            {
                if (Regex.IsMatch(raw, @"^proxies\s*:"))
                {
                    inProxies = true;
                    itemIndent = -1;
                    continue;
                }
                if (inProxies)
                {
                    FlushCurrent();
                    break;
                }
                continue;
            }

            if (!inProxies) continue;

            // Inline flow mapping: - {name: ..., type: ss, server: ..., port: 443, ...}
            if (trimmed.StartsWith("- {") && trimmed.EndsWith("}") && (itemIndent < 0 || indent <= itemIndent))
            {
                FlushCurrent();
                itemIndent = indent;
                var inner = trimmed[3..^1];
                var map = ParseInlineYamlMap(inner);
                var node = BuildNodeFromClashMap(map, group, subscriptionId);
                if (node != null) nodes.Add(node);
                continue;
            }

            // Start of a new block item: - name: xxx  (or list element inside a subsection like alpn:)
            if (trimmed.StartsWith("- "))
            {
                if (itemIndent < 0 || indent <= itemIndent)
                {
                    FlushCurrent();
                    itemIndent = indent;
                    current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var rest = trimmed[2..].Trim();
                    AddYamlKeyValue(current, rest, null);
                }
                else if (current != null && sectionStack.Count > 0)
                {
                    while (sectionStack.Count > 0 && sectionStack.Peek().Indent >= indent)
                        sectionStack.Pop();
                    var listKey = CurrentPrefix();
                    if (!string.IsNullOrEmpty(listKey))
                    {
                        var val = Unquote(trimmed[2..].Trim());
                        if (!string.IsNullOrEmpty(val))
                            current[listKey] = current.TryGetValue(listKey, out var prev) && !string.IsNullOrEmpty(prev)
                                ? $"{prev},{val}"
                                : val;
                    }
                }
                continue;
            }

            if (current == null) continue;

            while (sectionStack.Count > 0 && sectionStack.Peek().Indent >= indent)
                sectionStack.Pop();

            if (trimmed.EndsWith(':') && !trimmed.Contains(": "))
            {
                var secKey = Unquote(trimmed.TrimEnd(':').Trim());
                if (!string.IsNullOrEmpty(secKey))
                    sectionStack.Push((indent, secKey));
                continue;
            }

            AddYamlKeyValue(current, trimmed, CurrentPrefix());
        }

        FlushCurrent();
        return nodes;
    }

    private static Dictionary<string, string> ParseInlineYamlMap(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Handle simple nested braces like ws-opts: {path: /ws, headers: {Host: a.com}}
        var tokens = SplitTopLevel(text, ',');
        foreach (var token in tokens)
        {
            int colon = token.IndexOf(':');
            if (colon <= 0) continue;
            var k = Unquote(token[..colon].Trim());
            var v = token[(colon + 1)..].Trim();
            if (v.StartsWith('{') && v.EndsWith('}'))
            {
                var nested = ParseInlineYamlMap(v[1..^1]);
                foreach (var kv in nested)
                    map[$"{k}.{kv.Key}"] = kv.Value;
            }
            else if (v.StartsWith('[') && v.EndsWith(']'))
            {
                var items = SplitTopLevel(v[1..^1], ',').Select(Unquote).Where(x => !string.IsNullOrEmpty(x));
                map[k] = string.Join(",", items);
            }
            else
            {
                map[k] = Unquote(v);
            }
        }
        return map;
    }

    private static List<string> SplitTopLevel(string input, char sep)
    {
        var parts = new List<string>();
        int depth = 0;
        bool inSingle = false, inDouble = false;
        int start = 0;
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '\'' && !inDouble) inSingle = !inSingle;
            else if (c == '"' && !inSingle) inDouble = !inDouble;
            else if (!inSingle && !inDouble)
            {
                if (c is '{' or '[') depth++;
                else if (c is '}' or ']') depth--;
                else if (c == sep && depth == 0)
                {
                    parts.Add(input[start..i]);
                    start = i + 1;
                }
            }
        }
        if (start < input.Length) parts.Add(input[start..]);
        return parts;
    }

    private static void AddYamlKeyValue(Dictionary<string, string> map, string line, string? prefix)
    {
        int colon = line.IndexOf(':');
        if (colon <= 0) return;
        var k = Unquote(line[..colon].Trim());
        var v = line[(colon + 1)..].Trim();
        var fullKey = string.IsNullOrEmpty(prefix) ? k : $"{prefix}.{k}";
        if (v.StartsWith('{') && v.EndsWith('}'))
        {
            var nested = ParseInlineYamlMap(v[1..^1]);
            foreach (var kv in nested)
                map[$"{fullKey}.{kv.Key}"] = kv.Value;
        }
        else if (v.StartsWith('[') && v.EndsWith(']'))
        {
            var items = SplitTopLevel(v[1..^1], ',').Select(Unquote).Where(x => !string.IsNullOrEmpty(x));
            map[fullKey] = string.Join(",", items);
        }
        else
        {
            map[fullKey] = Unquote(v);
        }
    }

    private static ProxyNode? BuildNodeFromClashMap(Dictionary<string, string> m, string group, string? subscriptionId)
    {
        if (!m.TryGetValue("type", out var type) ||
            !m.TryGetValue("server", out var server) ||
            !m.TryGetValue("port", out var portStr) ||
            !int.TryParse(portStr, out var port))
            return null;

        string G(string key, string def = "") => m.TryGetValue(key, out var val) ? val : def;
        var name = G("name", $"{server}:{port}");
        var net = G("network", "tcp").ToLowerInvariant();
        var wsPath = G("ws-opts.path", G("ws-path", ""));
        var wsHost = G("ws-opts.headers.Host", G("ws-opts.headers.host", G("ws-headers.Host", "")));
        var grpcSvc = G("grpc-opts.grpc-service-name", "");
        var insecure = IsTruthy(G("skip-cert-verify", G("allow-insecure", G("allowInsecure", G("insecure", "false")))));
        var fp = G("client-fingerprint", "chrome");
        var sni = G("servername", G("sni", G("peer", wsHost)));
        var alpn = G("alpn", "");

        switch (type.ToLowerInvariant())
        {
            case "ss":
                return new ProxyNode
                {
                    Name = name, Protocol = ProxyProtocol.Shadowsocks, Server = server, Port = port,
                    Method = G("cipher", "aes-256-gcm"), Password = G("password"), Group = group, SubscriptionId = subscriptionId
                };
            case "vless":
                var pbk = G("reality-opts.public-key");
                var sid = G("reality-opts.short-id");
                var sec = !string.IsNullOrEmpty(pbk) ? "reality" : (IsTruthy(G("tls")) ? "tls" : "none");
                return new ProxyNode
                {
                    Name = name, Protocol = ProxyProtocol.Vless, Server = server, Port = port,
                    Uuid = G("uuid"), Flow = G("flow"), Security = sec, Sni = sni, Fingerprint = fp, Alpn = alpn,
                    Insecure = insecure, RealityPublicKey = pbk, RealityShortId = sid,
                    Network = net, Path = wsPath, Host = wsHost, ServiceName = grpcSvc,
                    Group = group, SubscriptionId = subscriptionId
                };
            case "vmess":
                int.TryParse(G("alterId", "0"), out var aid);
                return new ProxyNode
                {
                    Name = name, Protocol = ProxyProtocol.Vmess, Server = server, Port = port,
                    Uuid = G("uuid"), AlterId = aid, Method = G("cipher", "auto"),
                    Security = IsTruthy(G("tls")) ? "tls" : "none", Sni = sni, Fingerprint = fp, Alpn = alpn,
                    Insecure = insecure, Network = net, Path = wsPath, Host = wsHost, ServiceName = grpcSvc,
                    Group = group, SubscriptionId = subscriptionId
                };
            case "trojan":
                return new ProxyNode
                {
                    Name = name, Protocol = ProxyProtocol.Trojan, Server = server, Port = port,
                    Password = G("password"), Security = "tls", Sni = sni, Fingerprint = fp, Alpn = alpn,
                    Insecure = insecure, Network = net, Path = wsPath, Host = wsHost, ServiceName = grpcSvc,
                    Group = group, SubscriptionId = subscriptionId
                };
            case "socks5":
                return new ProxyNode
                {
                    Name = name, Protocol = ProxyProtocol.Socks5, Server = server, Port = port,
                    Username = G("username"), Password = G("password"), Group = group, SubscriptionId = subscriptionId
                };
            case "hysteria2":
                return new ProxyNode
                {
                    Name = name, Protocol = ProxyProtocol.Hysteria2, Server = server, Port = port,
                    Password = G("password"), Security = "tls", Sni = sni, Alpn = alpn, Insecure = insecure,
                    Obfs = G("obfs"), ObfsPassword = G("obfs-password"), Group = group, SubscriptionId = subscriptionId
                };
            default:
                return null;
        }
    }

    private static (string mainPart, string query, string remark) SplitUriParts(string body)
    {
        string remark = "";
        int hashIdx = body.IndexOf('#');
        if (hashIdx >= 0)
        {
            remark = SafePercentDecode(body[(hashIdx + 1)..]);
            body = body[..hashIdx];
        }

        string query = "";
        int qIdx = body.IndexOf('?');
        if (qIdx >= 0)
        {
            query = body[(qIdx + 1)..];
            body = body[..qIdx];
        }

        body = body.TrimEnd('/');
        return (body, query, remark);
    }

    private static bool TrySplitHostPort(string hostPort, out string host, out int port)
    {
        host = "";
        port = 0;
        hostPort = hostPort.Trim().TrimEnd('/');
        if (hostPort.StartsWith('['))
        {
            int endBracket = hostPort.IndexOf(']');
            if (endBracket < 0) return false;
            host = hostPort[1..endBracket];
            var rest = hostPort[(endBracket + 1)..];
            if (!rest.StartsWith(':')) return false;
            return int.TryParse(rest[1..], out port);
        }
        int lastColon = hostPort.LastIndexOf(':');
        if (lastColon <= 0) return false;
        host = hostPort[..lastColon];
        return int.TryParse(hostPort[(lastColon + 1)..], out port);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query)) return dict;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq < 0) dict[SafePercentDecode(pair)] = "";
            else dict[SafePercentDecode(pair[..eq])] = SafePercentDecode(pair[(eq + 1)..]);
        }
        return dict;
    }

    private static string GetQ(Dictionary<string, string> q, string key, string fallback)
        => q.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val) ? val : fallback;

    private static bool IsTruthy(string v)
        => v.Equals("1") || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase);

    private static string SafePercentDecode(string s)
    {
        if (string.IsNullOrEmpty(s) || !s.Contains('%')) return s;
        try { return Uri.UnescapeDataString(s); }
        catch { return s; }
    }

    private static string Unquote(string s)
    {
        s = s.Trim();
        if (s.Length >= 2 && ((s.StartsWith('"') && s.EndsWith('"')) || (s.StartsWith('\'') && s.EndsWith('\''))))
            return s[1..^1];
        return s;
    }

    public static string? TryBase64Decode(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var clean = Regex.Replace(input.Trim(), @"\s+", "")
            .Replace('-', '+')
            .Replace('_', '/');
        int mod = clean.Length % 4;
        if (mod == 2) clean += "==";
        else if (mod == 3) clean += "=";
        else if (mod == 1) return null;

        try
        {
            var bytes = Convert.FromBase64String(clean);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static string GetJsonStr(JsonElement root, string prop)
    {
        if (!root.TryGetProperty(prop, out var el)) return "";
        return el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : el.ToString();
    }

    private static int GetJsonInt(JsonElement root, string prop, int fallback)
    {
        if (!root.TryGetProperty(prop, out var el)) return fallback;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n)) return n;
        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out var s)) return s;
        return fallback;
    }
}

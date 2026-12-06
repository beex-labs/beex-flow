using System.Text.RegularExpressions;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public class FormattedLogEntry
{
    public string Time { get; init; } = "";
    public string Category { get; init; } = "系统";   // 系统 / 核心 / 连接 / 订阅 / 内核 / 警告 / 错误
    public string LevelColor { get; init; } = "#0067C0";
    public string BadgeBg { get; init; } = "#E0F2FE";
    public string Message { get; init; } = "";
    public string RawLine { get; init; } = "";

    public bool IsImportant => Category is not ("连接" or "核心");
    public bool IsWarningOrError => Category is "警告" or "错误";
}

public static class LogFormatter
{
    private static readonly Regex AnsiRegex = new(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);
    private static readonly Regex SingBoxPrefixRegex = new(@"^(?:[+\-]\d+\s+)?(?:\d{4}-\d{2}-\d{2}\s+)?(\d{2}:\d{2}:\d{2})?\s*(TRACE|DEBUG|INFO|WARN|WARNING|ERROR|FATAL)\s*(?:\[\d+\]\s*)?(?:\[\d+\s+[^\]]+\]\s*)?(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NodeTagRegex = new(@"node_([A-Za-z0-9]+)", RegexOptions.Compiled);
    private static readonly Regex OutboundConnRegex = new(@"^outbound/([a-z0-9_]+)\[([^\]]+)\]:\s*outbound\s+(packet\s+)?connection\s+to\s+(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex InboundConnRegex = new(@"^inbound/([a-z0-9_]+)\[([^\]]+)\]:\s*inbound\s+(packet\s+)?connection\s+(?:from\s+)?(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RouterMatchRegex = new(@"^router:\s*match\[[^\]]+\]\s*(.+?)\s*=>\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static FormattedLogEntry Format(string rawLine, IReadOnlyDictionary<string, string> nodeNameById)
    {
        var clean = AnsiRegex.Replace(rawLine ?? "", "").Trim();
        var nowTime = DateTime.Now.ToString("HH:mm:ss");

        // Replace internal node_<id> with human-readable node name
        string ResolveNames(string text) => NodeTagRegex.Replace(text, m =>
        {
            var id = m.Groups[1].Value;
            return nodeNameById.TryGetValue(id, out var name) ? name : m.Value;
        });

        // 1. BeeX Flow internal tagged logs: [订阅], [内核], [INFO], [WARN], [ERROR]
        if (clean.StartsWith('['))
        {
            var resolved = ResolveNames(clean);
            if (resolved.Contains("[ERROR]", StringComparison.OrdinalIgnoreCase))
                return Make(nowTime, "错误", "#B91C1C", "#FEE2E2", StripTags(resolved), clean);
            if (resolved.Contains("[WARN]", StringComparison.OrdinalIgnoreCase))
                return Make(nowTime, "警告", "#A16207", "#FEF9C3", StripTags(resolved), clean);
            if (resolved.StartsWith("[订阅]", StringComparison.OrdinalIgnoreCase))
                return Make(nowTime, "订阅", "#0369A1", "#E0F2FE", StripTags(resolved), clean);
            if (resolved.StartsWith("[内核]", StringComparison.OrdinalIgnoreCase))
                return Make(nowTime, "内核", "#6D28D9", "#EDE9FE", StripTags(resolved), clean);

            return Make(nowTime, "系统", "#0067C0", "#DBEAFE", StripTags(resolved), clean);
        }

        // 2. sing-box core logs
        var mPrefix = SingBoxPrefixRegex.Match(clean);
        if (mPrefix.Success)
        {
            var time = string.IsNullOrEmpty(mPrefix.Groups[1].Value) ? nowTime : mPrefix.Groups[1].Value;
            var level = mPrefix.Groups[2].Value.ToUpperInvariant();
            var body = ResolveNames(mPrefix.Groups[3].Value.Trim());

            if (level is "ERROR" or "FATAL")
                return Make(time, "错误", "#B91C1C", "#FEE2E2", body, clean);
            if (level is "WARN" or "WARNING")
                return Make(time, "警告", "#A16207", "#FEF9C3", body, clean);

            // Friendly translation for sing-box outbound connections
            var mOut = OutboundConnRegex.Match(body);
            if (mOut.Success)
            {
                var proto = mOut.Groups[1].Value;
                var tag = mOut.Groups[2].Value;
                var isUdp = !string.IsNullOrEmpty(mOut.Groups[3].Value);
                var dest = mOut.Groups[4].Value;
                var netTag = isUdp ? "UDP" : "TCP";
                if (tag.Equals("direct", StringComparison.OrdinalIgnoreCase))
                    return Make(time, "连接", "#475569", "#F1F5F9", $"直连 ({netTag})  →  {dest}", clean);
                return Make(time, "连接", "#15803D", "#DCFCE7", $"代理 [{tag}] ({netTag})  →  {dest}", clean);
            }

            // Friendly translation for sing-box inbound TUN connections
            var mIn = InboundConnRegex.Match(body);
            if (mIn.Success)
            {
                var isUdp = !string.IsNullOrEmpty(mIn.Groups[3].Value);
                var info = mIn.Groups[4].Value;
                return Make(time, "核心", "#64748B", "#F1F5F9", $"TUN 接入 ({(isUdp ? "UDP" : "TCP")})：{info}", clean);
            }

            // Router rule matches
            var mRoute = RouterMatchRegex.Match(body);
            if (mRoute.Success)
            {
                var cond = mRoute.Groups[1].Value;
                var target = mRoute.Groups[2].Value;
                return Make(time, "连接", "#0369A1", "#E0F2FE", $"命中规则 ({cond})  →  {target}", clean);
            }

            if (body.Contains("sing-box started", StringComparison.OrdinalIgnoreCase))
                return Make(time, "系统", "#15803D", "#DCFCE7", "sing-box 核心已就绪启动", clean);

            return Make(time, "核心", "#475569", "#F1F5F9", body, clean);
        }

        return Make(nowTime, "核心", "#475569", "#F1F5F9", ResolveNames(clean), clean);
    }

    private static string StripTags(string text)
        => Regex.Replace(text, @"^(\[[^\]]+\]\s*)+", "").Trim();

    private static FormattedLogEntry Make(string time, string category, string fg, string bg, string message, string raw)
        => new()
        {
            Time = time,
            Category = category,
            LevelColor = fg,
            BadgeBg = bg,
            Message = message,
            RawLine = raw
        };
}

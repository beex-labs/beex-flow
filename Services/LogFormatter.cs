using System.IO;
using System.Text.RegularExpressions;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public class FormattedLogEntry
{
    public string Time { get; init; } = "";
    public string Category { get; init; } = "系统";   // 系统 / 核心 / 连接 / 订阅 / 内核 / 警告 / 错误
    public string LevelColor { get; init; } = "#0067C0";
    public string BadgeBg { get; init; } = "#E0F2FE";
    public string ProcessName { get; init; } = "";
    public string ProcessPath { get; init; } = "";
    public string Message { get; init; } = "";
    public string RawLine { get; init; } = "";

    public bool IsImportant => Category is not ("连接" or "核心");
    public bool IsWarningOrError => Category is "警告" or "错误";
}

public static class LogFormatter
{
    private static readonly Regex AnsiRegex = new(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);
    private static readonly Regex SingBoxPrefixRegex = new(
        @"^(?:[+\-]\d+\s+)?(?:\d{4}-\d{2}-\d{2}\s+)?(\d{2}:\d{2}:\d{2})?\s*(TRACE|DEBUG|INFO|WARN|WARNING|ERROR|FATAL)\s*(?:\[\d+\]\s*)?(?:\[(\d+)\s+[^\]]+\]\s*)?(.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NodeTagRegex = new(@"node_([A-Za-z0-9]+)", RegexOptions.Compiled);
    private static readonly Regex OutboundConnRegex = new(@"^outbound/([a-z0-9_]+)\[([^\]]+)\]:\s*outbound\s+(packet\s+)?connection\s+to\s+(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex InboundConnRegex = new(@"^inbound/([a-z0-9_]+)\[([^\]]+)\]:\s*inbound\s+(packet\s+)?connection\s+(?:from\s+)?(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RouterMatchRegex = new(@"^router:\s*match\[[^\]]+\]\s*(.+?)\s*=>\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FoundProcPathRegex = new(@"found\s+process\s+path:\s*(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FoundProcNameRegex = new(@"found\s+process\s+name:\s*([^\s,]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ExePathFallbackRegex = new(@"([A-Za-z]:\\[^\r\n""'<>|]+?\.exe)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly object ConnCacheLock = new();
    private static readonly Dictionary<string, (string Name, string Path)> ConnProcessMap = new(StringComparer.Ordinal);
    private static readonly Queue<string> ConnProcessOrder = new();
    private const int MaxConnCacheSize = 4000;

    public static void ClearConnectionCache()
    {
        lock (ConnCacheLock)
        {
            ConnProcessMap.Clear();
            ConnProcessOrder.Clear();
        }
    }

    private static void TrackConnectionProcess(string connId, string procName, string procPath)
    {
        if (string.IsNullOrEmpty(connId) || string.IsNullOrEmpty(procName)) return;
        lock (ConnCacheLock)
        {
            if (!ConnProcessMap.ContainsKey(connId))
            {
                ConnProcessOrder.Enqueue(connId);
                while (ConnProcessOrder.Count > MaxConnCacheSize)
                {
                    var old = ConnProcessOrder.Dequeue();
                    ConnProcessMap.Remove(old);
                }
            }
            ConnProcessMap[connId] = (procName, procPath);
        }
    }

    private static bool TryGetConnectionProcess(string connId, out string procName, out string procPath)
    {
        procName = "";
        procPath = "";
        if (string.IsNullOrEmpty(connId)) return false;
        lock (ConnCacheLock)
        {
            if (ConnProcessMap.TryGetValue(connId, out var info))
            {
                procName = info.Name;
                procPath = info.Path;
                return true;
            }
        }
        return false;
    }

    public static FormattedLogEntry Format(string rawLine, IReadOnlyDictionary<string, string> nodeNameById)
    {
        var clean = AnsiRegex.Replace(rawLine ?? "", "").Trim();
        var nowTime = DateTime.Now.ToString("HH:mm:ss");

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
            var connId = mPrefix.Groups[3].Value;
            var body = ResolveNames(mPrefix.Groups[4].Value.Trim());

            string procName = "";
            string procPath = "";

            var mPath = FoundProcPathRegex.Match(body);
            if (mPath.Success)
            {
                procPath = mPath.Groups[1].Value.Trim().Trim('"');
                try { procName = Path.GetFileName(procPath); } catch { procName = procPath; }
                TrackConnectionProcess(connId, procName, procPath);
            }
            else
            {
                var mName = FoundProcNameRegex.Match(body);
                if (mName.Success)
                {
                    procName = mName.Groups[1].Value.Trim().Trim('"');
                    TrackConnectionProcess(connId, procName, procPath);
                }
                else if (!TryGetConnectionProcess(connId, out procName, out procPath))
                {
                    var mExe = ExePathFallbackRegex.Match(body);
                    if (mExe.Success)
                    {
                        procPath = mExe.Groups[1].Value.Trim();
                        try { procName = Path.GetFileName(procPath); } catch { procName = procPath; }
                    }
                }
            }

            if (level is "ERROR" or "FATAL")
                return Make(time, "错误", "#B91C1C", "#FEE2E2", body, clean, procName, procPath);
            if (level is "WARN" or "WARNING")
                return Make(time, "警告", "#A16207", "#FEF9C3", body, clean, procName, procPath);

            // Friendly translation for sing-box outbound connections
            var mOut = OutboundConnRegex.Match(body);
            if (mOut.Success)
            {
                var tag = mOut.Groups[2].Value;
                var isUdp = !string.IsNullOrEmpty(mOut.Groups[3].Value);
                var dest = mOut.Groups[4].Value;
                var netTag = isUdp ? "UDP" : "TCP";
                if (tag.Equals("direct", StringComparison.OrdinalIgnoreCase))
                    return Make(time, "连接", "#475569", "#F1F5F9", $"直连 ({netTag})  →  {dest}", clean, procName, procPath);
                return Make(time, "连接", "#15803D", "#DCFCE7", $"代理 [{tag}] ({netTag})  →  {dest}", clean, procName, procPath);
            }

            // Friendly translation for sing-box inbound TUN connections
            var mIn = InboundConnRegex.Match(body);
            if (mIn.Success)
            {
                var isUdp = !string.IsNullOrEmpty(mIn.Groups[3].Value);
                var info = mIn.Groups[4].Value;
                return Make(time, "核心", "#64748B", "#F1F5F9", $"TUN 接入 ({(isUdp ? "UDP" : "TCP")})：{info}", clean, procName, procPath);
            }

            // Router rule matches
            var mRoute = RouterMatchRegex.Match(body);
            if (mRoute.Success)
            {
                var cond = mRoute.Groups[1].Value;
                var target = mRoute.Groups[2].Value;
                return Make(time, "连接", "#0369A1", "#E0F2FE", $"命中规则 ({cond})  →  {target}", clean, procName, procPath);
            }

            if (body.Contains("sing-box started", StringComparison.OrdinalIgnoreCase))
                return Make(time, "系统", "#15803D", "#DCFCE7", "sing-box 核心已就绪启动", clean, procName, procPath);

            return Make(time, "核心", "#475569", "#F1F5F9", body, clean, procName, procPath);
        }

        return Make(nowTime, "核心", "#475569", "#F1F5F9", ResolveNames(clean), clean);
    }

    private static string StripTags(string text)
        => Regex.Replace(text, @"^(\[[^\]]+\]\s*)+", "").Trim();

    private static FormattedLogEntry Make(
        string time, string category, string fg, string bg, string message, string raw,
        string procName = "", string procPath = "")
        => new()
        {
            Time = time,
            Category = category,
            LevelColor = fg,
            BadgeBg = bg,
            ProcessName = procName,
            ProcessPath = procPath,
            Message = message,
            RawLine = raw
        };
}

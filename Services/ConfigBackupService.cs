using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public class BackupImportResult
{
    public int NodesOverwritten { get; set; }
    public int NodesAdded { get; set; }
    public int ScenariosOverwritten { get; set; }
    public int ScenariosAdded { get; set; }
    public int SubscriptionsOverwritten { get; set; }
    public int SubscriptionsAdded { get; set; }
    public bool SettingsUpdated { get; set; }

    public string ToSummaryText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("配置导入完成（重名已覆盖，不重名已增量添加）：");
        sb.AppendLine();
        sb.AppendLine($"• 节点：覆盖 {NodesOverwritten} 个，新增 {NodesAdded} 个");
        sb.AppendLine($"• 场景：覆盖 {ScenariosOverwritten} 个，新增 {ScenariosAdded} 个");
        sb.AppendLine($"• 订阅：覆盖 {SubscriptionsOverwritten} 个，新增 {SubscriptionsAdded} 个");
        if (SettingsUpdated) sb.AppendLine("• 系统设置选项：已全部同步覆盖");
        return sb.ToString().TrimEnd();
    }
}

public static class ConfigBackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void ExportToZip(AppConfigData config, string zipFilePath)
    {
        var dir = Path.GetDirectoryName(zipFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        if (File.Exists(zipFilePath))
            File.Delete(zipFilePath);

        using var fs = new FileStream(zipFilePath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false, entryNameEncoding: Encoding.UTF8);

        // 1. Full config.json (Nodes, Subscriptions, Scenarios, Settings)
        var configEntry = archive.CreateEntry("config.json", CompressionLevel.Optimal);
        using (var writer = new StreamWriter(configEntry.Open(), new UTF8Encoding(false)))
        {
            writer.Write(JsonSerializer.Serialize(config, JsonOptions));
        }

        // 2. Metadata summary
        var meta = new
        {
            App = "BeeX Flow",
            FormatVersion = 1,
            ExportedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Nodes = config.Nodes.Count,
            Scenarios = config.Scenarios.Count,
            Subscriptions = config.Subscriptions.Count
        };
        var metaEntry = archive.CreateEntry("backup-meta.json", CompressionLevel.Optimal);
        using (var writer = new StreamWriter(metaEntry.Open(), new UTF8Encoding(false)))
        {
            writer.Write(JsonSerializer.Serialize(meta, JsonOptions));
        }
    }

    public static BackupImportResult ImportFromZip(string zipFilePath, AppConfigData target)
    {
        if (!File.Exists(zipFilePath))
            throw new FileNotFoundException("找不到指定的压缩包文件。", zipFilePath);

        AppConfigData? imported;
        using (var archive = ZipFile.OpenRead(zipFilePath))
        {
            var entry = archive.Entries.FirstOrDefault(e =>
                e.FullName.Equals("config.json", StringComparison.OrdinalIgnoreCase) ||
                e.FullName.Equals("data/config.json", StringComparison.OrdinalIgnoreCase) ||
                e.FullName.EndsWith("/config.json", StringComparison.OrdinalIgnoreCase));

            if (entry == null)
                throw new InvalidDataException("该 ZIP 压缩包中未找到 BeeX Flow 的 config.json 配置文件。");

            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            var json = reader.ReadToEnd();
            imported = JsonSerializer.Deserialize<AppConfigData>(json, JsonOptions);
        }

        if (imported == null)
            throw new InvalidDataException("配置文件内容为空或格式无效。");

        return MergeInto(imported, target);
    }

    public static BackupImportResult MergeInto(AppConfigData imported, AppConfigData target)
    {
        var result = new BackupImportResult();
        target.Nodes ??= new List<ProxyNode>();
        target.Subscriptions ??= new List<SubscriptionItem>();
        target.Scenarios ??= new List<ScenarioItem>();
        target.Settings ??= new AppSettings();

        // 1. Merge Subscriptions (by Name: overwrite if duplicate, add if new)
        var subIdMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var existingSubIds = new HashSet<string>(target.Subscriptions.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);

        foreach (var impSub in imported.Subscriptions ?? new List<SubscriptionItem>())
        {
            var normName = (impSub.Name ?? "").Trim();
            var existing = target.Subscriptions.FirstOrDefault(s =>
                string.Equals((s.Name ?? "").Trim(), normName, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                subIdMap[impSub.Id] = existing.Id;
                existing.Url = impSub.Url ?? "";
                existing.Enabled = impSub.Enabled;
                existing.LastUpdated = impSub.LastUpdated;
                existing.NodeCount = impSub.NodeCount;
                result.SubscriptionsOverwritten++;
            }
            else
            {
                var newSub = new SubscriptionItem
                {
                    Id = string.IsNullOrWhiteSpace(impSub.Id) || existingSubIds.Contains(impSub.Id)
                        ? Guid.NewGuid().ToString("N")[..10]
                        : impSub.Id,
                    Name = impSub.Name ?? "导入订阅",
                    Url = impSub.Url ?? "",
                    Enabled = impSub.Enabled,
                    LastUpdated = impSub.LastUpdated,
                    NodeCount = impSub.NodeCount
                };
                existingSubIds.Add(newSub.Id);
                subIdMap[impSub.Id] = newSub.Id;
                target.Subscriptions.Add(newSub);
                result.SubscriptionsAdded++;
            }
        }

        // 2. Merge Nodes (by Name: overwrite if duplicate while preserving existing ID, add if new)
        var nodeIdMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var existingNodeIds = new HashSet<string>(target.Nodes.Select(n => n.Id), StringComparer.OrdinalIgnoreCase);

        foreach (var impNode in imported.Nodes ?? new List<ProxyNode>())
        {
            var oldId = impNode.Id;
            var cloned = impNode.Clone();
            if (!string.IsNullOrEmpty(cloned.SubscriptionId) && subIdMap.TryGetValue(cloned.SubscriptionId, out var mappedSubId))
                cloned.SubscriptionId = mappedSubId;

            var normName = (cloned.Name ?? "").Trim();
            var existingIdx = target.Nodes.FindIndex(n =>
                string.Equals((n.Name ?? "").Trim(), normName, StringComparison.OrdinalIgnoreCase));

            if (existingIdx >= 0)
            {
                var keepId = target.Nodes[existingIdx].Id;
                cloned.Id = keepId;
                target.Nodes[existingIdx] = cloned;
                nodeIdMap[oldId] = keepId;
                result.NodesOverwritten++;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(cloned.Id) || existingNodeIds.Contains(cloned.Id))
                    cloned.Id = Guid.NewGuid().ToString("N")[..12];
                existingNodeIds.Add(cloned.Id);
                nodeIdMap[oldId] = cloned.Id;
                target.Nodes.Add(cloned);
                result.NodesAdded++;
            }
        }

        // 3. Merge Scenarios (by Name: overwrite if duplicate while preserving existing ID, add if new)
        var scenarioIdMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var existingScenarioIds = new HashSet<string>(target.Scenarios.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);

        foreach (var impSc in imported.Scenarios ?? new List<ScenarioItem>())
        {
            var oldId = impSc.Id;
            var cloned = impSc.Clone();

            // Remap NodeId to the merged node ID
            if (cloned.NodeId is not (ScenarioItem.DirectNodeId or ScenarioItem.BlockNodeId) &&
                nodeIdMap.TryGetValue(cloned.NodeId, out var mappedNodeId))
            {
                cloned.NodeId = mappedNodeId;
            }

            var normName = (cloned.Name ?? "").Trim();
            var existingIdx = target.Scenarios.FindIndex(s =>
                string.Equals((s.Name ?? "").Trim(), normName, StringComparison.OrdinalIgnoreCase));

            if (existingIdx >= 0)
            {
                var keepId = target.Scenarios[existingIdx].Id;
                cloned.Id = keepId;
                target.Scenarios[existingIdx] = cloned;
                scenarioIdMap[oldId] = keepId;
                result.ScenariosOverwritten++;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(cloned.Id) || existingScenarioIds.Contains(cloned.Id))
                    cloned.Id = Guid.NewGuid().ToString("N")[..10];
                existingScenarioIds.Add(cloned.Id);
                scenarioIdMap[oldId] = cloned.Id;
                target.Scenarios.Add(cloned);
                result.ScenariosAdded++;
            }
        }

        // 4. Overwrite Settings
        if (imported.Settings != null)
        {
            target.Settings = imported.Settings;
            result.SettingsUpdated = true;
        }

        return result;
    }
}

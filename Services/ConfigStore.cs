using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public static class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string BaseDir => AppDomain.CurrentDomain.BaseDirectory;
    public static string DataDir => Path.Combine(BaseDir, "data");
    public static string BinDir => Path.Combine(BaseDir, "bin");
    public static string ConfigFilePath => Path.Combine(DataDir, "config.json");
    public static string RuntimeSingBoxConfigPath => Path.Combine(DataDir, "sing-box-runtime.json");
    public static string SingBoxExePath => Path.Combine(BinDir, "sing-box.exe");

    public static AppConfigData Load()
    {
        Directory.CreateDirectory(DataDir);
        if (!File.Exists(ConfigFilePath))
        {
            var initial = CreateDefaultConfig();
            Save(initial);
            return initial;
        }

        try
        {
            var json = File.ReadAllText(ConfigFilePath);
            var data = JsonSerializer.Deserialize<AppConfigData>(json, JsonOptions);
            return data ?? CreateDefaultConfig();
        }
        catch
        {
            // Backup corrupted file and recreate clean config
            try
            {
                File.Copy(ConfigFilePath, ConfigFilePath + ".bak", overwrite: true);
            }
            catch { }
            return CreateDefaultConfig();
        }
    }

    public static void Save(AppConfigData data)
    {
        Directory.CreateDirectory(DataDir);
        var json = JsonSerializer.Serialize(data, JsonOptions);
        var tmp = ConfigFilePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, ConfigFilePath, overwrite: true);
    }

    private static AppConfigData CreateDefaultConfig()
    {
        return new AppConfigData
        {
            Nodes = new List<ProxyNode>(),
            Subscriptions = new List<SubscriptionItem>(),
            Scenarios = new List<ScenarioItem>(),
            Settings = new AppSettings()
        };
    }
}

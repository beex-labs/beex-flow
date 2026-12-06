using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public class SingBoxManager : IDisposable
{
    private const string ClashApiBase = "http://127.0.0.1:19090";

    private Process? _process;
    private ChildProcessJob? _processJob;
    private readonly object _lock = new();
    private readonly HttpClient _apiHttp = new() { Timeout = TimeSpan.FromSeconds(3) };

    public HashSet<string> RegisteredScenarioIds { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> RegisteredNodeTags { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsRunning
    {
        get
        {
            lock (_lock)
            {
                return _process != null && !_process.HasExited;
            }
        }
    }

    public int ActiveScenarioCount { get; private set; }
    public string LastGeneratedJson { get; private set; } = "";
    public DateTime? StartedAt { get; private set; }

    public event Action<string>? LogReceived;
    public event Action<bool>? StateChanged;

    public void UpdateActiveScenarioCount(int count) => ActiveScenarioCount = count;

    public bool CanHotToggleScenario(ScenarioItem scenario)
    {
        if (!IsRunning) return false;
        if (scenario.NodeId == ScenarioItem.BlockNodeId) return false;
        if (!RegisteredScenarioIds.Contains(scenario.Id)) return false;

        if (!scenario.Enabled || scenario.NodeId == ScenarioItem.DirectNodeId)
            return true;

        var targetTag = SingBoxConfigBuilder.GetNodeOutboundTag(scenario.NodeId);
        return RegisteredNodeTags.Contains(targetTag);
    }

    /// <summary>
    /// Hot-switches a single scenario's selector outbound via Clash API WITHOUT restarting sing-box
    /// and WITHOUT interrupting any other running scenario (e.g. UU Remote stays connected!).
    /// Also closes only this scenario's existing connections so the toggle takes effect immediately.
    /// </summary>
    public async Task<(bool Ok, string Message)> HotSwitchScenarioAsync(ScenarioItem scenario, bool closeOnlyThisScenarioConnections = true)
    {
        if (!CanHotToggleScenario(scenario))
            return (false, "该场景是新增规则或绑定了新节点，需执行一次「重载生效」注册后即可支持独立热开关。");

        var selectorTag = SingBoxConfigBuilder.GetScenarioSelectorTag(scenario.Id);
        var targetTag = (!scenario.Enabled || scenario.NodeId == ScenarioItem.DirectNodeId)
            ? "direct"
            : SingBoxConfigBuilder.GetNodeOutboundTag(scenario.NodeId);

        try
        {
            var payload = JsonSerializer.Serialize(new { name = targetTag });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var resp = await _apiHttp.PutAsync($"{ClashApiBase}/proxies/{Uri.EscapeDataString(selectorTag)}", content);
            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync();
                return (false, $"热切换失败 ({(int)resp.StatusCode})：{errBody}");
            }

            int closedCount = 0;
            if (closeOnlyThisScenarioConnections)
            {
                closedCount = await CloseConnectionsBySelectorAsync(selectorTag);
            }

            var actionLabel = scenario.Enabled ? $"开启 → {scenario.NodeDisplayName}" : "关闭 (切回直连)";
            LogReceived?.Invoke($"[INFO] 已独立热切换场景「{scenario.Name}」：{actionLabel}（仅刷新本场景 {closedCount} 条连接，其他场景 0 中断）");
            return (true, $"已独立切换：{actionLabel}");
        }
        catch (Exception ex)
        {
            return (false, $"热切换请求失败：{ex.Message}");
        }
    }

    private async Task<int> CloseConnectionsBySelectorAsync(string selectorTag)
    {
        int closed = 0;
        try
        {
            var json = await _apiHttp.GetStringAsync($"{ClashApiBase}/connections");
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("connections", out var conns) || conns.ValueKind != JsonValueKind.Array)
                return 0;

            var toClose = new List<string>();
            foreach (var conn in conns.EnumerateArray())
            {
                if (!conn.TryGetProperty("id", out var idEl)) continue;
                var id = idEl.GetString();
                if (string.IsNullOrEmpty(id)) continue;

                if (conn.TryGetProperty("chains", out var chains) && chains.ValueKind == JsonValueKind.Array)
                {
                    bool belongsToThisScenario = chains.EnumerateArray()
                        .Any(c => string.Equals(c.GetString(), selectorTag, StringComparison.OrdinalIgnoreCase));
                    if (belongsToThisScenario)
                        toClose.Add(id);
                }
            }

            foreach (var id in toClose)
            {
                try
                {
                    await _apiHttp.DeleteAsync($"{ClashApiBase}/connections/{Uri.EscapeDataString(id)}");
                    closed++;
                }
                catch { }
            }
        }
        catch { }
        return closed;
    }

    public async Task<(bool Ok, string Message)> StartAsync(AppConfigData config)
    {
        Stop();

        var exePath = ConfigStore.SingBoxExePath;
        if (!File.Exists(exePath))
            return (false, $"找不到核心程序：{exePath}");

        var build = SingBoxConfigBuilder.Build(config);
        LastGeneratedJson = build.Json;
        ActiveScenarioCount = build.ActiveScenarioCount;
        RegisteredScenarioIds = build.RegisteredScenarioIds;
        RegisteredNodeTags = build.RegisteredNodeTags;

        foreach (var w in build.Warnings)
            LogReceived?.Invoke($"[WARN] {w}");

        if (build.RegisteredScenarioIds.Count == 0 && build.ActiveScenarioCount == 0)
            return (false, "没有可启动的有效场景（请先配置至少一个带进程/规则且绑定有效节点的场景）。");

        Directory.CreateDirectory(ConfigStore.DataDir);
        await File.WriteAllTextAsync(ConfigStore.RuntimeSingBoxConfigPath, build.Json, new UTF8Encoding(false));

        // 1. Validate config with `sing-box check` first
        var checkResult = await RunCheckAsync(exePath, ConfigStore.RuntimeSingBoxConfigPath);
        if (!checkResult.Ok)
        {
            LogReceived?.Invoke($"[ERROR] 配置校验失败：{checkResult.Output}");
            return (false, $"sing-box 配置校验失败：\n{checkResult.Output}");
        }

        // 2. Clean any orphaned sing-box.exe from our own bin folder
        KillOrphanedSingBox();

        // 3. Launch sing-box.exe
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = $"run -c \"{ConfigStore.RuntimeSingBoxConfigPath}\"",
            WorkingDirectory = ConfigStore.BinDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                LogReceived?.Invoke(e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
                LogReceived?.Invoke(e.Data);
        };
        proc.Exited += (_, _) =>
        {
            lock (_lock)
            {
                if (_process == proc)
                {
                    _process = null;
                    StartedAt = null;
                }
            }
            LogReceived?.Invoke("[INFO] sing-box 核心进程已退出。");
            StateChanged?.Invoke(false);
        };

        var job = new ChildProcessJob();
        lock (_lock)
        {
            _process = proc;
            _processJob = job;
            StartedAt = DateTime.Now;
        }

        proc.Start();
        job.AssignProcess(proc);
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        await Task.Delay(500);
        if (proc.HasExited)
        {
            StateChanged?.Invoke(false);
            return (false, "sing-box 启动后立即退出，请查看「运行日志」排查原因（通常为权限不足或端口/网卡冲突）。");
        }

        LogReceived?.Invoke($"[INFO] BeeX Flow 已启动：当前开启 {build.ActiveScenarioCount} 个场景（共预注册 {build.RegisteredScenarioIds.Count} 个可独立热开关场景）。");
        StateChanged?.Invoke(true);
        return (true, $"已启动 {build.ActiveScenarioCount} 个场景");
    }

    public void Stop()
    {
        Process? proc;
        ChildProcessJob? job;
        lock (_lock)
        {
            proc = _process;
            _process = null;
            job = _processJob;
            _processJob = null;
            StartedAt = null;
            ActiveScenarioCount = 0;
            RegisteredScenarioIds.Clear();
            RegisteredNodeTags.Clear();
        }

        if (proc != null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
            LogReceived?.Invoke("[INFO] 已停止 BeeX Flow 核心服务。");
        }

        try { job?.Dispose(); } catch { }
        KillOrphanedSingBox();
        StateChanged?.Invoke(false);
    }

    private static async Task<(bool Ok, string Output)> RunCheckAsync(string exePath, string configPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = $"check -c \"{configPath}\"",
            WorkingDirectory = ConfigStore.BinDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var proc = Process.Start(psi)!;
        var stdout = await proc.StandardOutput.ReadToEndAsync();
        var stderr = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();

        var combined = (stdout + "\n" + stderr).Trim();
        return (proc.ExitCode == 0, combined);
    }

    public static void KillOrphanedSingBox()
    {
        try
        {
            var myExe = Path.GetFullPath(ConfigStore.SingBoxExePath);
            foreach (var p in Process.GetProcessesByName("sing-box"))
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (path != null && Path.GetFullPath(path).Equals(myExe, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill(entireProcessTree: true);
                        p.WaitForExit(2000);
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
    }

    public void Dispose()
    {
        Stop();
        _apiHttp.Dispose();
    }
}

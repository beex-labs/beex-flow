using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BeeXFlow.Services;

public record CoreStatusInfo(bool HasSingBox, string SingBoxVersion, bool HasWintun);

public record CoreUpdateCheckResult(
    bool HasSingBox,
    string InstalledVersion,
    string LatestVersion,
    bool HasUpdate,
    bool HasWintun,
    bool CheckSucceeded,
    string ErrorMessage = "");

public static class CoreUpdaterService
{
    private const string SingBoxLatestApi = "https://api.github.com/repos/SagerNet/sing-box/releases/latest";
    private const string WintunDownloadUrl = "https://www.wintun.net/builds/wintun-0.14.1.zip";
    private const string FallbackHttpProxy = "http://127.0.0.1:10808";
    private const string FallbackSocksProxy = "socks5://127.0.0.1:10808";

    public static async Task<CoreUpdateCheckResult> CheckOfficialCoreUpdateAsync(
        string? customProxy = null,
        CancellationToken ct = default)
    {
        var installed = GetInstalledCoreInfo();
        try
        {
            var (releaseJson, _) = await FetchStringWithFallbackAsync(SingBoxLatestApi, customProxy, null, ct);
            using var doc = JsonDocument.Parse(releaseJson);
            var root = doc.RootElement;
            var rawTag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
            var latestVer = string.IsNullOrWhiteSpace(rawTag) ? "" : $"v{rawTag.Trim().TrimStart('v', 'V')}";

            bool hasUpdate = installed.HasSingBox && !string.IsNullOrEmpty(latestVer) &&
                             IsNewerVersion(installed.SingBoxVersion, latestVer);

            return new CoreUpdateCheckResult(
                installed.HasSingBox,
                installed.SingBoxVersion,
                latestVer,
                hasUpdate,
                installed.HasWintun,
                CheckSucceeded: !string.IsNullOrEmpty(latestVer));
        }
        catch (Exception ex)
        {
            return new CoreUpdateCheckResult(
                installed.HasSingBox,
                installed.SingBoxVersion,
                "",
                HasUpdate: false,
                installed.HasWintun,
                CheckSucceeded: false,
                ErrorMessage: ex.Message);
        }
    }

    public static bool IsNewerVersion(string installedVersion, string latestVersion)
    {
        if (string.IsNullOrWhiteSpace(latestVersion)) return false;
        if (string.IsNullOrWhiteSpace(installedVersion)) return true;

        var inst = ParseSemVer(installedVersion);
        var lat = ParseSemVer(latestVersion);
        if (inst == null || lat == null)
            return !string.Equals(installedVersion.Trim(), latestVersion.Trim(), StringComparison.OrdinalIgnoreCase);

        int cmp = lat.Value.Core.CompareTo(inst.Value.Core);
        if (cmp != 0) return cmp > 0;

        // Same numeric version: stable (no prerelease) is newer than prerelease
        if (!string.IsNullOrEmpty(inst.Value.Pre) && string.IsNullOrEmpty(lat.Value.Pre))
            return true;
        if (string.IsNullOrEmpty(inst.Value.Pre) && !string.IsNullOrEmpty(lat.Value.Pre))
            return false;

        return string.Compare(lat.Value.Pre, inst.Value.Pre, StringComparison.OrdinalIgnoreCase) > 0;
    }

    private static (Version Core, string Pre)? ParseSemVer(string raw)
    {
        var s = raw.Trim().TrimStart('v', 'V');
        var m = Regex.Match(s, @"^(\d+)\.(\d+)(?:\.(\d+))?(?:-([0-9A-Za-z\.\-]+))?");
        if (!m.Success) return null;
        int major = int.Parse(m.Groups[1].Value);
        int minor = int.Parse(m.Groups[2].Value);
        int patch = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        var pre = m.Groups[4].Success ? m.Groups[4].Value : "";
        return (new Version(major, minor, patch), pre);
    }

    public static CoreStatusInfo GetInstalledCoreInfo()
    {
        var sbPath = ConfigStore.SingBoxExePath;
        var wtPath = Path.Combine(ConfigStore.BinDir, "wintun.dll");
        bool hasSb = File.Exists(sbPath);
        bool hasWt = File.Exists(wtPath);
        string ver = "未安装";

        if (hasSb)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo
                {
                    FileName = sbPath,
                    Arguments = "version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });
                if (p != null)
                {
                    var outText = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(2500);
                    var firstLine = outText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                    var m = Regex.Match(firstLine, @"sing-box\s+version\s+(\S+)", RegexOptions.IgnoreCase);
                    ver = m.Success ? $"v{m.Groups[1].Value.TrimStart('v')}" : (string.IsNullOrWhiteSpace(firstLine) ? "已安装" : firstLine.Trim());
                }
            }
            catch
            {
                ver = "已安装";
            }
        }

        return new CoreStatusInfo(hasSb, ver, hasWt);
    }

    public static async Task<(bool Ok, string Message)> InstallOrUpdateOfficialCoreAsync(
        string? customProxy = null,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(ConfigStore.BinDir);
        var tmpDir = Path.Combine(Path.GetTempPath(), $"beexflow_core_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        try
        {
            onProgress?.Invoke("正在查询 SagerNet/sing-box 官方最新版本...");
            var (releaseJson, routeLabel) = await FetchStringWithFallbackAsync(SingBoxLatestApi, customProxy, onProgress, ct);

            using var doc = JsonDocument.Parse(releaseJson);
            var root = doc.RootElement;
            var tagName = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "latest") : "latest";

            string? downloadUrl = null;
            string? assetName = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    if (Regex.IsMatch(name, @"^sing-box-.*-windows-amd64\.zip$", RegexOptions.IgnoreCase))
                    {
                        assetName = name;
                        downloadUrl = a.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() : null;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(downloadUrl))
                return (false, $"在官方版本 {tagName} 中未找到 windows-amd64.zip 资产。");

            onProgress?.Invoke($"正在下载官方原版 {assetName} ({tagName})...");
            var sbZipPath = Path.Combine(tmpDir, assetName ?? "sing-box.zip");
            await DownloadFileWithFallbackAsync(downloadUrl, sbZipPath, customProxy, onProgress, ct);

            onProgress?.Invoke("正在解压并验证 sing-box.exe...");
            var sbExtractDir = Path.Combine(tmpDir, "sb");
            ZipFile.ExtractToDirectory(sbZipPath, sbExtractDir, overwriteFiles: true);
            var extractedExe = Directory.EnumerateFiles(sbExtractDir, "sing-box.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (string.IsNullOrEmpty(extractedExe))
                return (false, "解压官方压缩包后未找到 sing-box.exe。");

            // Ensure no old sing-box.exe locks the target path
            SingBoxManager.KillOrphanedSingBox();
            await Task.Delay(300, ct);

            var destSb = ConfigStore.SingBoxExePath;
            File.Copy(extractedExe, destSb, overwrite: true);

            // Ensure official wintun.dll is present
            var destWintun = Path.Combine(ConfigStore.BinDir, "wintun.dll");
            if (!File.Exists(destWintun))
            {
                onProgress?.Invoke("正在下载 WireGuard 官方签名版 wintun.dll...");
                var wtZipPath = Path.Combine(tmpDir, "wintun.zip");
                await DownloadFileWithFallbackAsync(WintunDownloadUrl, wtZipPath, customProxy, onProgress, ct);

                var wtExtractDir = Path.Combine(tmpDir, "wt");
                ZipFile.ExtractToDirectory(wtZipPath, wtExtractDir, overwriteFiles: true);
                var extractedDll = Directory.EnumerateFiles(wtExtractDir, "wintun.dll", SearchOption.AllDirectories)
                    .FirstOrDefault(p => p.Contains("amd64", StringComparison.OrdinalIgnoreCase));
                if (string.IsNullOrEmpty(extractedDll))
                    return (false, "解压 wintun 压缩包后未找到 amd64/wintun.dll。");

                File.Copy(extractedDll, destWintun, overwrite: true);
            }

            var info = GetInstalledCoreInfo();
            onProgress?.Invoke($"官方内核就绪：{info.SingBoxVersion}（线路：{routeLabel}）");
            return (true, $"官方纯净内核已安装/更新成功！\n当前版本：{info.SingBoxVersion}\nWintun 驱动：{(info.HasWintun ? "已就绪" : "缺失")}");
        }
        catch (Exception ex)
        {
            return (false, $"安装/更新官方内核失败：{ex.Message}");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    private static List<(string? Proxy, string Label)> BuildRouteAttempts(string? customProxy)
    {
        var list = new List<(string? Proxy, string Label)>();
        if (!string.IsNullOrWhiteSpace(customProxy))
            list.Add((customProxy.Trim(), $"自定义代理({customProxy.Trim()})"));
        list.Add((null, "直连"));
        if (!string.Equals(customProxy?.Trim(), FallbackHttpProxy, StringComparison.OrdinalIgnoreCase))
            list.Add((FallbackHttpProxy, "本地代理 127.0.0.1:10808 (HTTP)"));
        if (!string.Equals(customProxy?.Trim(), FallbackSocksProxy, StringComparison.OrdinalIgnoreCase))
            list.Add((FallbackSocksProxy, "本地代理 127.0.0.1:10808 (SOCKS5)"));
        return list;
    }

    private static async Task<(string Body, string RouteLabel)> FetchStringWithFallbackAsync(
        string url, string? customProxy, Action<string>? onProgress, CancellationToken ct)
    {
        var attempts = BuildRouteAttempts(customProxy);
        Exception? lastErr = null;
        for (int i = 0; i < attempts.Count; i++)
        {
            var (proxy, label) = attempts[i];
            try
            {
                using var client = CreateHttpClient(proxy, proxy == null ? 10 : 25);
                var resp = await client.GetAsync(url, ct);
                resp.EnsureSuccessStatusCode();
                var text = await resp.Content.ReadAsStringAsync(ct);
                return (text, label);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                lastErr = ex;
                if (i < attempts.Count - 1)
                    onProgress?.Invoke($"{label} 失败，自动切换 {attempts[i + 1].Label} 重试...");
            }
        }
        throw new InvalidOperationException($"无法访问官方接口：{lastErr?.Message}", lastErr);
    }

    private static async Task DownloadFileWithFallbackAsync(
        string url, string destPath, string? customProxy, Action<string>? onProgress, CancellationToken ct)
    {
        var attempts = BuildRouteAttempts(customProxy);
        Exception? lastErr = null;
        for (int i = 0; i < attempts.Count; i++)
        {
            var (proxy, label) = attempts[i];
            try
            {
                using var client = CreateHttpClient(proxy, proxy == null ? 15 : 120);
                using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await netStream.CopyToAsync(fs, ct);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                lastErr = ex;
                if (i < attempts.Count - 1)
                    onProgress?.Invoke($"{label} 下载失败，自动切换 {attempts[i + 1].Label} 重试...");
            }
        }
        throw new InvalidOperationException($"文件下载失败：{lastErr?.Message}", lastErr);
    }

    private static HttpClient CreateHttpClient(string? proxyAddress, int timeoutSec)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            UseProxy = !string.IsNullOrWhiteSpace(proxyAddress),
            Proxy = string.IsNullOrWhiteSpace(proxyAddress) ? null : new WebProxy(proxyAddress)
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeoutSec) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BeeXFlow/0.1");
        return client;
    }
}

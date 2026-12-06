using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace BeeXFlow.Services;

public static class AutoStartService
{
    private const string TaskName = "BeeXFlowAutoStart";

    public static bool IsEnabled()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TaskName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            proc.WaitForExit(3000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static (bool Ok, string Message) SetEnabled(bool enable)
    {
        if (!enable)
        {
            var (ok, err) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            return ok || err.Contains("ERROR: The system cannot find", StringComparison.OrdinalIgnoreCase) || err.Contains("找不到", StringComparison.OrdinalIgnoreCase)
                ? (true, "已关闭开机自启")
                : (false, $"移除开机自启失败：{err}");
        }

        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
            return (false, "无法获取当前程序路径");

        var workDir = Path.GetDirectoryName(exePath) ?? ConfigStore.BaseDir;
        var currentUser = WindowsIdentity.GetCurrent().Name;

        // Task Scheduler XML: logon trigger + HighestAvailable (no UAC popup) + battery friendly + unlimited run time
        var xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>BeeX Flow Multi-Scenario AutoStart</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{SecurityElement.Escape(currentUser)}</UserId>
      <Delay>PT5S</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{SecurityElement.Escape(currentUser)}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>false</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(exePath)}</Command>
      <Arguments>--autostart</Arguments>
      <WorkingDirectory>{SecurityElement.Escape(workDir)}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

        var tmpXml = Path.Combine(Path.GetTempPath(), $"beexflow_task_{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tmpXml, xml, Encoding.Unicode);
            var (ok, output) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tmpXml}\" /F");
            return ok
                ? (true, "已开启开机自启（以最高权限静默运行，免 UAC 弹窗）")
                : (false, $"注册开机自启失败：{output}");
        }
        finally
        {
            try { File.Delete(tmpXml); } catch { }
        }
    }

    private static (bool Ok, string Output) RunSchtasks(string args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            return (proc.ExitCode == 0, (stdout + " " + stderr).Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}

using System.Diagnostics;
using System.Text;

namespace TempFolderManager.Services;

public sealed class TaskOperationResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool RequiresAdmin { get; init; }
}

/// <summary>
/// 通过 Windows 任务计划程序实现自动清理。
/// 使用 schtasks.exe + 任务 XML，注册在当前用户下、以交互令牌运行，
/// 因此不需要管理员权限，也不会常驻后台。
/// </summary>
public static class ScheduledTaskService
{
    public const string HourlyTaskName = "TempFolderManager_AutoCleanup";
    public const string LogonTaskName = "TempFolderManager_LogonCleanup";

    private const string TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public static bool IsInstalled(out string detail)
    {
        var hourly = TaskExists(HourlyTaskName);
        var logon = TaskExists(LogonTaskName);
        detail = $"每小时清理任务：{(hourly ? "已安装" : "未安装")}；登录检查任务：{(logon ? "已安装" : "未安装")}";
        return hourly && logon;
    }

    public static bool TaskExists(string taskName)
    {
        try
        {
            var (code, _, _) = RunSchtasks("/Query", "/TN", taskName);
            return code == 0;
        }
        catch
        {
            return false;
        }
    }

    public static TaskOperationResult Install(int intervalHours, bool onLogon)
    {
        if (intervalHours is < 1 or > 24)
        {
            intervalHours = 1;
        }

        if (string.IsNullOrWhiteSpace(AppInfo.ExePath) || !File.Exists(AppInfo.ExePath))
        {
            return new TaskOperationResult { Success = false, Message = "无法确定程序路径，请从 EXE 所在位置运行" };
        }

        var messages = new List<string>();
        var ok = true;
        var needAdmin = false;

        var hourlyXml = BuildTaskXml(intervalHours, logonTrigger: false);
        var hourlyResult = CreateTask(HourlyTaskName, hourlyXml);
        if (!hourlyResult.Success)
        {
            ok = false;
            needAdmin |= hourlyResult.RequiresAdmin;
            messages.Add("每小时任务：" + hourlyResult.Message);
        }
        else
        {
            messages.Add($"已创建每小时清理任务（每 {intervalHours} 小时执行一次）");
        }

        if (onLogon)
        {
            var logonXml = BuildTaskXml(intervalHours, logonTrigger: true);
            var logonResult = CreateTask(LogonTaskName, logonXml);
            if (!logonResult.Success)
            {
                ok = false;
                needAdmin |= logonResult.RequiresAdmin;
                messages.Add("登录任务：" + logonResult.Message);
            }
            else
            {
                messages.Add("已创建登录后检查任务");
            }
        }
        else
        {
            var del = DeleteTask(LogonTaskName);
            messages.Add(del.Success ? "已移除登录后检查任务" : "登录后检查任务本就未安装");
        }

        LogService.Info("安装计划任务：" + string.Join("；", messages) + (ok ? "" : "（存在失败项）"));
        return new TaskOperationResult
        {
            Success = ok,
            Message = string.Join("；", messages),
            RequiresAdmin = needAdmin
        };
    }

    public static TaskOperationResult Uninstall()
    {
        var messages = new List<string>();
        var ok = true;

        foreach (var name in new[] { HourlyTaskName, LogonTaskName })
        {
            if (!TaskExists(name))
            {
                messages.Add($"{name} 未安装");
                continue;
            }

            var r = DeleteTask(name);
            messages.Add(r.Success ? $"{name} 已删除" : $"{name} 删除失败：{r.Message}");
            ok &= r.Success;
        }

        LogService.Info("卸载计划任务：" + string.Join("；", messages));
        return new TaskOperationResult { Success = ok, Message = string.Join("；", messages) };
    }

    private static TaskOperationResult CreateTask(string taskName, string xml)
    {
        var tempXml = Path.Combine(Path.GetTempPath(), AppInfo.AppName + "-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            // schtasks /XML 要求 UTF-16 编码
            File.WriteAllText(tempXml, xml, Encoding.Unicode);

            var (code, stdout, stderr) = RunSchtasks("/Create", "/TN", taskName, "/XML", tempXml, "/F");
            if (code == 0)
            {
                return new TaskOperationResult { Success = true, Message = "创建成功" };
            }

            var text = (stdout + " " + stderr).Trim();
            var needAdmin = text.Contains("拒绝访问", StringComparison.OrdinalIgnoreCase) ||
                            text.Contains("Access is denied", StringComparison.OrdinalIgnoreCase);

            // XML 方式失败时退回命令行参数方式
            var fallback = CreateTaskByCommandLine(taskName, xml.Contains("LogonTrigger", StringComparison.Ordinal));
            if (fallback.Success)
            {
                return fallback;
            }

            return new TaskOperationResult
            {
                Success = false,
                Message = string.IsNullOrWhiteSpace(text) ? $"退出码 {code}" : text,
                RequiresAdmin = needAdmin
            };
        }
        catch (Exception ex)
        {
            return new TaskOperationResult { Success = false, Message = "创建任务异常：" + ex.Message };
        }
        finally
        {
            try
            {
                if (File.Exists(tempXml))
                {
                    File.Delete(tempXml);
                }
            }
            catch
            {
                // 忽略
            }
        }
    }

    private static TaskOperationResult CreateTaskByCommandLine(string taskName, bool logon)
    {
        try
        {
            var tr = $"\"{AppInfo.ExePath}\" --cleanup";
            var (code, stdout, stderr) = logon
                ? RunSchtasks("/Create", "/TN", taskName, "/TR", tr, "/SC", "ONLOGON", "/IT", "/F")
                : RunSchtasks("/Create", "/TN", taskName, "/TR", tr, "/SC", "HOURLY", "/MO", "1", "/IT", "/F");

            if (code == 0)
            {
                return new TaskOperationResult { Success = true, Message = "创建成功（命令行方式）" };
            }

            var text = (stdout + " " + stderr).Trim();
            return new TaskOperationResult
            {
                Success = false,
                Message = string.IsNullOrWhiteSpace(text) ? $"退出码 {code}" : text,
                RequiresAdmin = text.Contains("拒绝访问", StringComparison.OrdinalIgnoreCase)
            };
        }
        catch (Exception ex)
        {
            return new TaskOperationResult { Success = false, Message = ex.Message };
        }
    }

    private static TaskOperationResult DeleteTask(string taskName)
    {
        try
        {
            var (code, stdout, stderr) = RunSchtasks("/Delete", "/TN", taskName, "/F");
            if (code == 0)
            {
                return new TaskOperationResult { Success = true, Message = "已删除" };
            }

            var text = (stdout + " " + stderr).Trim();
            return new TaskOperationResult
            {
                Success = false,
                Message = string.IsNullOrWhiteSpace(text) ? $"退出码 {code}" : text
            };
        }
        catch (Exception ex)
        {
            return new TaskOperationResult { Success = false, Message = ex.Message };
        }
    }

    private static (int Code, string StdOut, string StdErr) RunSchtasks(params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            return (-1, string.Empty, "无法启动 schtasks.exe");
        }

        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        if (!proc.WaitForExit(30000))
        {
            try
            {
                proc.Kill(true);
            }
            catch
            {
                // 忽略
            }

            return (-1, stdout, "schtasks 执行超时");
        }

        return (proc.ExitCode, stdout, stderr);
    }

    private static string BuildTaskXml(int intervalHours, bool logonTrigger)
    {
        var userId = Escape($"{Environment.UserDomainName}\\{Environment.UserName}");
        var command = Escape(AppInfo.ExePath);

        var trigger = logonTrigger
            ? $"""
                   <LogonTrigger>
                     <Enabled>true</Enabled>
                     <UserId>{userId}</UserId>
                     <Delay>PT1M</Delay>
                   </LogonTrigger>
               """
            : $"""
                   <TimeTrigger>
                     <Repetition>
                       <Interval>PT{intervalHours}H</Interval>
                       <StopAtDurationEnd>false</StopAtDurationEnd>
                     </Repetition>
                     <StartBoundary>{DateTime.Now.AddMinutes(5):yyyy-MM-ddTHH:mm:ss}</StartBoundary>
                     <Enabled>true</Enabled>
                   </TimeTrigger>
               """;

        var uri = logonTrigger ? LogonTaskName : HourlyTaskName;

        return $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.4" xmlns="{TaskNamespace}">
                  <RegistrationInfo>
                    <Description>{Escape(AppInfo.DisplayName)} - 自动清理到期临时文件夹（移入回收站）</Description>
                    <URI>\{Escape(uri)}</URI>
                  </RegistrationInfo>
                  <Triggers>
                {trigger}
                  </Triggers>
                  <Principals>
                    <Principal id="Author">
                      <UserId>{userId}</UserId>
                      <LogonType>InteractiveToken</LogonType>
                      <RunLevel>LeastPrivilege</RunLevel>
                    </Principal>
                  </Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <AllowHardTerminate>true</AllowHardTerminate>
                    <StartWhenAvailable>true</StartWhenAvailable>
                    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                    <AllowStartOnDemand>true</AllowStartOnDemand>
                    <Enabled>true</Enabled>
                    <Hidden>false</Hidden>
                    <ExecutionTimeLimit>PT1H</ExecutionTimeLimit>
                    <Priority>7</Priority>
                  </Settings>
                  <Actions Context="Author">
                    <Exec>
                      <Command>"{command}"</Command>
                      <Arguments>--cleanup</Arguments>
                    </Exec>
                  </Actions>
                </Task>
                """;
    }

    private static string Escape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}

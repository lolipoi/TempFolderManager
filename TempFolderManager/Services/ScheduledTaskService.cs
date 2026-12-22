using System.Diagnostics;
using System.Text;
using System.Xml.Linq;

namespace TempFolderManager.Services;

public sealed class TaskOperationResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool RequiresAdmin { get; init; }
}

/// <summary>单个自动清理计划任务的真实状态。</summary>
public enum ScheduledTaskState
{
    /// <summary>任务不存在（尚未注册）。</summary>
    Missing,

    /// <summary>任务存在但已被禁用（任务本身或触发器）。</summary>
    Disabled,

    /// <summary>任务已注册且处于启用状态。</summary>
    Enabled
}

/// <summary>两个自动清理计划任务的整体状态。</summary>
public sealed class ScheduledTaskStatus
{
    public ScheduledTaskState Hourly { get; init; }
    public ScheduledTaskState Logon { get; init; }

    /// <summary>「每小时清理」与「登录检查」两个任务都已注册并开启。</summary>
    public bool IsFullyActive => Hourly == ScheduledTaskState.Enabled && Logon == ScheduledTaskState.Enabled;

    public string Detail => $"每小时清理任务：{Describe(Hourly)}；登录检查任务：{Describe(Logon)}";

    public static string Describe(ScheduledTaskState state) => state switch
    {
        ScheduledTaskState.Enabled => "已开启",
        ScheduledTaskState.Disabled => "已被禁用",
        _ => "未安装"
    };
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

    /// <summary>两个计划任务都已注册且处于启用状态时返回 true；detail 描述各自状态。</summary>
    public static bool IsInstalled(out string detail)
    {
        var status = GetStatus();
        detail = status.Detail;
        return status.IsFullyActive;
    }

    /// <summary>只读查询两个自动清理计划任务是否存在且已开启。</summary>
    public static ScheduledTaskStatus GetStatus()
    {
        return new ScheduledTaskStatus
        {
            Hourly = GetTaskState(HourlyTaskName),
            Logon = GetTaskState(LogonTaskName)
        };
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

    /// <summary>
    /// 读取单个计划任务的真实状态：未安装 / 已被禁用 / 已开启。
    /// 通过 schtasks /Query /XML 判断启用状态（只看结构字段，不受系统语言影响）。
    /// </summary>
    public static ScheduledTaskState GetTaskState(string taskName)
    {
        try
        {
            var (code, stdout, _) = RunSchtasks("/Query", "/TN", taskName, "/XML");
            if (code != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                return ScheduledTaskState.Missing;
            }

            var start = stdout.IndexOf("<Task", StringComparison.Ordinal);
            if (start < 0)
            {
                return ScheduledTaskState.Missing;
            }

            return ParseTaskXmlState(stdout[start..]);
        }
        catch
        {
            return ScheduledTaskState.Missing;
        }
    }

    /// <summary>
    /// 解析任务计划程序导出的 XML 判断启用状态。
    /// 注意：任务启用时导出的 XML 不含 &lt;Enabled&gt; 节点（架构默认值为 true），
    /// 任务被禁用时 &lt;Settings&gt; 下才会出现 &lt;Enabled&gt;false&lt;/Enabled&gt;。
    /// </summary>
    internal static ScheduledTaskState ParseTaskXmlState(string taskXml)
    {
        try
        {
            var doc = XDocument.Parse(taskXml);
            var root = doc.Root;
            if (root is null)
            {
                return ScheduledTaskState.Enabled;
            }

            XNamespace ns = TaskNamespace;
            var settingsEnabled = root.Element(ns + "Settings")?.Element(ns + "Enabled")?.Value?.Trim();
            if (string.Equals(settingsEnabled, "false", StringComparison.OrdinalIgnoreCase))
            {
                return ScheduledTaskState.Disabled;
            }

            // 触发器全部被单独禁用时，任务同样不会被触发
            var triggers = root.Element(ns + "Triggers")?.Elements().ToList();
            if (triggers is { Count: > 0 })
            {
                var anyEnabled = triggers.Any(t =>
                {
                    var enabled = t.Element(ns + "Enabled")?.Value?.Trim();
                    return enabled is null || !string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase);
                });

                if (!anyEnabled)
                {
                    return ScheduledTaskState.Disabled;
                }
            }

            return ScheduledTaskState.Enabled;
        }
        catch
        {
            // 解析失败时退回文本判断：明确的 false 视为禁用，否则按已开启处理（任务确实存在）
            return taskXml.Contains("<Enabled>false</Enabled>", StringComparison.OrdinalIgnoreCase)
                ? ScheduledTaskState.Disabled
                : ScheduledTaskState.Enabled;
        }
    }

    /// <summary>
    /// 安装自动清理任务：始终同时安装「每 N 小时循环」与「登录后立即检查」两个任务。
    /// 登录后检查是自动清理的固有组成部分，不再作为独立开关。
    /// </summary>
    public static TaskOperationResult Install(int intervalHours)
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

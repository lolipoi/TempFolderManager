using System.Diagnostics;
using System.Text;
using TempFolderManager.Forms;
using TempFolderManager.Services;
using TempFolderManager.UI;

namespace TempFolderManager;

internal static class Program
{
    private const string MainMutexName = @"Local\TempFolderManager_MainInstance";
    private const string CleanupMutexName = @"Local\TempFolderManager_Cleanup";

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AttachConsole(int dwProcessId);

    private const int AttachParentProcess = -1;

    /// <summary>本程序是 WinExe，命令行模式下附加到调用方控制台以便输出结果。</summary>
    private static void EnsureConsole()
    {
        try
        {
            AttachConsole(AttachParentProcess);
        }
        catch
        {
            // 忽略
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        var mode = "gui";
        string? arg1 = null;

        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith("--", StringComparison.OrdinalIgnoreCase))
            {
                mode = a[2..].ToLowerInvariant();
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    arg1 = args[i + 1];
                    i++;
                }
            }
        }

        try
        {
            AppInfo.EnsureDirectories();
        }
        catch
        {
            // 后续会再尝试
        }

        switch (mode)
        {
            case "cleanup":
                return RunCleanup();

            case "delete":
                return RunDelete(arg1);

            case "create":
                return RunCreate(arg1);

            case "manage":
                return RunGui("manage");

            case "install-menu":
                EnsureConsole();
                return RunCli(ContextMenuService.Install());

            case "uninstall-menu":
                EnsureConsole();
                return RunCli(ContextMenuService.Uninstall());

            case "install-task":
            {
                EnsureConsole();
                var cfg = ConfigService.Load();
                var r = ScheduledTaskService.Install(cfg.CleanupIntervalHours, cfg.RunOnLogon);
                return RunCli(new ContextMenuResult
                {
                    Success = r.Success, Message = r.Message, RequiresAdmin = r.RequiresAdmin
                });
            }

            case "uninstall-task":
            {
                EnsureConsole();
                var r = ScheduledTaskService.Uninstall();
                return RunCli(new ContextMenuResult
                {
                    Success = r.Success, Message = r.Message, RequiresAdmin = r.RequiresAdmin
                });
            }

            case "selftest":
                EnsureConsole();
                return Diagnostics.SelfTest.Run();

            case "e2e":
                EnsureConsole();
                return E2ETest.Run();

            case "layouttest":
                EnsureConsole();
                return Diagnostics.LayoutTest.Run();

            case "test-notify":
            {
                EnsureConsole();
                var identityOk = NotificationService.EnsureIdentity(out var idMsg);
                Console.WriteLine("通知身份：" + idMsg);
                var sent = NotificationService.Show("临时文件夹管理器", "这是一条测试通知，用于验证 Toast 是否可用。");
                Console.WriteLine(sent ? "测试通知已发送" : "测试通知发送失败（详见 app.log）");
                return sent ? 0 : 1;
            }

            case "help":
            case "h":
            case "?":
                ShowHelp();
                return 0;

            default:
                return RunGui(null);
        }
    }

    private static void ShowHelp()
    {
        var text = new StringBuilder();
        text.AppendLine($"{AppInfo.DisplayName} v{AppInfo.Version}");
        text.AppendLine();
        text.AppendLine("用法：TempFolderManager.exe [参数]");
        text.AppendLine();
        text.AppendLine("  （无参数）            打开主窗口");
        text.AppendLine("  --manage              打开主窗口并定位到文件夹管理");
        text.AppendLine("  --create <目录>       在指定目录打开「新建临时文件夹」窗口");
        text.AppendLine("  --cleanup             执行一次清理检查后退出（供计划任务调用）");
        text.AppendLine("  --delete <记录ID>     把指定记录移入回收站（与界面「提前删除」同一流程）");
        text.AppendLine("  --install-menu        安装右键菜单");
        text.AppendLine("  --uninstall-menu      卸载右键菜单");
        text.AppendLine("  --install-task        安装自动清理计划任务");
        text.AppendLine("  --uninstall-task      卸载自动清理计划任务");
        text.AppendLine("  --selftest            在沙箱目录中运行自检（不触碰真实数据）");
        text.AppendLine("  --test-notify         注册通知身份并发送一条测试 Toast 通知");
        text.AppendLine("  --help                显示本帮助");
        MessageBox.Show(text.ToString(), AppInfo.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static int RunCli(ContextMenuResult result)
    {
        Console.WriteLine(result.Message);
        return result.Success ? 0 : 1;
    }

    private static int RunCleanup()
    {
        // 防止多个清理任务并发执行
        using var mutex = new Mutex(true, CleanupMutexName, out var created);
        if (!created)
        {
            LogService.Cleanup("已有清理任务在运行，本次跳过");
            return 0;
        }

        try
        {
            var cfg = ConfigService.Load();
            var report = CleanupService.Run(sendNotifications: cfg.NotifyOnCleanup);
            return report.AbortedDueToCorruption ? 2 : 0;
        }
        catch (Exception ex)
        {
            LogService.Error("清理任务异常", ex);
            return 1;
        }
    }

    /// <summary>按记录 ID 把单个临时文件夹移入回收站（与界面「提前删除」走完全相同的流程）。</summary>
    private static int RunDelete(string? idText)
    {
        EnsureConsole();
        if (!Guid.TryParse(idText, out var id))
        {
            Console.WriteLine("用法：TempFolderManager.exe --delete <记录ID>");
            return 1;
        }

        var item = CleanupService.DeleteSingle(id);
        Console.WriteLine(item.Success
            ? $"已移入回收站：{item.Folder?.FullPath}"
            : $"未执行删除，原文件夹已保留：{item.Message}");
        return item.Success ? 0 : 1;
    }

    private static int RunCreate(string? parentDirectory)    {
        using var mutex = new Mutex(true, MainMutexName + "_create_" + Environment.TickCount64 % 100000, out _);
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(Theme.BaseFont);

        var parent = parentDirectory;
        if (!string.IsNullOrWhiteSpace(parent) && !Directory.Exists(parent))
        {
            parent = null;
        }

        using var form = new CreateFolderForm(parent);
        Application.Run(form);
        return form.CreatedFolder is null ? 1 : 0;
    }

    private static int RunGui(string? startPage)
    {
        using var mutex = new Mutex(true, MainMutexName, out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show($"{AppInfo.DisplayName} 已在运行。\n请在任务栏中查看已打开的窗口。",
                AppInfo.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(Theme.BaseFont);

        Application.ThreadException += (_, e) =>
        {
            LogService.Error("界面线程未处理异常", e.Exception);
            MessageBox.Show("发生未预期的错误，已记录到日志：\n" + e.Exception.Message,
                AppInfo.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                LogService.Error("未处理异常", ex);
            }
        };

        try
        {
            var cfg = ConfigService.Load();
            Theme.Dark = cfg.DarkTheme;
            NotificationService.EnsureIdentity(out _);
        }
        catch (Exception ex)
        {
            LogService.Error("启动初始化失败", ex);
        }

        Application.Run(new MainForm(startPage));
        return 0;
    }
}

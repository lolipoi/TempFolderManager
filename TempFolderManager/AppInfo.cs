using System.Diagnostics;

namespace TempFolderManager;

/// <summary>
/// 全局常量与路径。全部数据保存在当前用户的 LocalAppData 下，不需要管理员权限。
/// </summary>
public static class AppInfo
{
    public const string AppName = "TempFolderManager";
    public const string DisplayName = "临时文件夹管理器";
    public const string Version = "1.0.4";

    /// <summary>Toast 通知使用的应用身份（AUMID）。</summary>
    public const string AppUserModelId = "TempFolderManager.Desktop";

    /// <summary>
    /// 写入每个临时文件夹内部的标识文件。清理前必须校验该文件，
    /// 用于确认目标确实是本程序创建的那个文件夹。
    /// </summary>
    public const string MarkerFileName = ".tfm-id.txt";

    public static string DataDirectory { get; private set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

    /// <summary>仅供自检模式使用：把数据目录重定向到沙箱目录，避免污染真实数据。</summary>
    public static void OverrideDataDirectory(string directory)
    {
        DataDirectory = directory;
    }

    public static string ConfigPath => Path.Combine(DataDirectory, "config.json");
    public static string FoldersPath => Path.Combine(DataDirectory, "folders.json");
    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");
    public static string AppLogPath => Path.Combine(DataDirectory, "app.log");

    public static string StartMenuShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Windows\Start Menu\Programs",
        AppName + ".lnk");

    /// <summary>当前可执行文件的完整路径（单文件发布后即 EXE 本身）。</summary>
    public static string ExePath
    {
        get
        {
            var p = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(p) && File.Exists(p))
            {
                return p!;
            }

            try
            {
                var m = Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(m) && File.Exists(m))
                {
                    return m!;
                }
            }
            catch
            {
                // 忽略，回退到入口程序集位置
            }

            return System.AppContext.BaseDirectory;
        }
    }

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}

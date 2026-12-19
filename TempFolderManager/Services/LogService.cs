using System.Text;

namespace TempFolderManager.Services;

/// <summary>运行日志与清理日志。日志只记录路径、状态与错误原因，绝不记录用户文件内容。</summary>
public static class LogService
{
    private static readonly object Sync = new();
    private const long MaxLogBytes = 5 * 1024 * 1024;

    public static void Info(string message) => Write(AppInfo.AppLogPath, "INFO", message);

    public static void Warn(string message) => Write(AppInfo.AppLogPath, "WARN", message);

    public static void Error(string message, Exception? ex = null)
    {
        var text = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write(AppInfo.AppLogPath, "ERROR", text);
    }

    /// <summary>写入清理专用日志（logs\cleanup-yyyyMMdd.log）。</summary>
    public static void Cleanup(string message)
    {
        var path = Path.Combine(AppInfo.LogsDirectory, "cleanup-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
        Write(path, "CLEAN", message);
    }

    private static void Write(string path, string level, string message)
    {
        try
        {
            AppInfo.EnsureDirectories();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            lock (Sync)
            {
                RollIfTooLarge(path);
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(path, line, new UTF8Encoding(false));
            }
        }
        catch
        {
            // 日志失败不影响主流程
        }
    }

    private static void RollIfTooLarge(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (fi.Exists && fi.Length > MaxLogBytes)
            {
                var rolled = path + ".old";
                if (File.Exists(rolled))
                {
                    File.Delete(rolled);
                }

                File.Move(path, rolled, overwrite: true);
            }
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>读取清理日志（倒序拼接，最多返回最近 N 行）。</summary>
    public static string ReadCleanupLogs(int maxLines = 500)
    {
        try
        {
            if (!Directory.Exists(AppInfo.LogsDirectory))
            {
                return "（暂无清理日志）";
            }

            var files = Directory.GetFiles(AppInfo.LogsDirectory, "cleanup-*.log")
                .OrderByDescending(f => f, StringComparer.Ordinal)
                .Take(7)
                .ToList();

            if (files.Count == 0)
            {
                return "（暂无清理日志）";
            }

            var sb = new StringBuilder();
            foreach (var f in files)
            {
                sb.AppendLine($"===== {Path.GetFileName(f)} =====");
                var lines = File.ReadAllLines(f, Encoding.UTF8);
                var take = Math.Max(0, lines.Length - maxLines);
                for (var i = take; i < lines.Length; i++)
                {
                    sb.AppendLine(lines[i]);
                }

                sb.AppendLine();
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return "读取日志失败：" + ex.Message;
        }
    }
}

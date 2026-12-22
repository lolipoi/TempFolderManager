namespace TempFolderManager.Models;

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>预设文件夹名称，顺序即界面显示顺序。</summary>
    public List<string> Presets { get; set; } = new();

    /// <summary>默认有效期（天）。</summary>
    public int DefaultValidDays { get; set; } = 7;

    /// <summary>
    /// 自动清理间隔（小时）。自动清理是否生效只以 Windows 计划任务的真实状态为准
    /// （由设置页的「保存并安装计划任务 / 卸载计划任务」按钮操作），不再保存「启用」开关，
    /// 登录 Windows 后立即检查一次，因此也不单独保留「登录后检查」开关。
    /// </summary>
    public int CleanupIntervalHours { get; set; } = 1;

    public bool NotifyOnCreate { get; set; } = true;

    public bool NotifyOnCleanup { get; set; } = true;

    /// <summary>
    /// 为 true 时，创建临时文件夹后不再弹窗提醒「计划任务未开启」。
    /// 可在「自动清理设置」页面重新勾选恢复提醒。
    /// </summary>
    public bool SuppressTaskReminder { get; set; }

    /// <summary>是否使用深色主题。</summary>
    public bool DarkTheme { get; set; }

    /// <summary>上次创建时使用的父目录。</summary>
    public string? LastParentDirectory { get; set; }

    public DateTimeOffset LastModified { get; set; } = DateTimeOffset.Now;

    public static List<string> DefaultPresets() => new()
    {
        "临时资料",
        "临时文件",
        "待处理",
        "下载暂存",
        "工作缓存"
    };

    public void Normalize()
    {
        if (DefaultValidDays is < 1 or > 3650)
        {
            DefaultValidDays = 7;
        }

        if (CleanupIntervalHours is < 1 or > 24)
        {
            CleanupIntervalHours = 1;
        }

        Presets ??= new List<string>();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleaned = new List<string>();
        foreach (var p in Presets)
        {
            if (string.IsNullOrWhiteSpace(p))
            {
                continue;
            }

            var t = p.Trim();
            if (t.Length > 80)
            {
                t = t[..80];
            }

            if (seen.Add(t))
            {
                cleaned.Add(t);
            }
        }

        Presets = cleaned;
    }
}

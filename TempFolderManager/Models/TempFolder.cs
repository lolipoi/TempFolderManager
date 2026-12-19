using System.Text.Json.Serialization;

namespace TempFolderManager.Models;

/// <summary>临时文件夹记录的生命周期状态。</summary>
public enum FolderStatus
{
    /// <summary>仍在有效期内。</summary>
    Active = 0,

    /// <summary>已到期，等待下一次自动清理。</summary>
    Expired = 1,

    /// <summary>已成功移入回收站（可从回收站恢复）。</summary>
    Recycled = 2,

    /// <summary>路径已不存在（被用户手动删除或移动）。</summary>
    Missing = 3,

    /// <summary>安全校验未通过，拒绝执行任何删除操作。</summary>
    Blocked = 4,

    /// <summary>回收站操作失败，原文件夹已保留。</summary>
    Failed = 5
}

public sealed class TempFolder
{
    /// <summary>记录唯一 ID，同时写入文件夹内部的标识文件。</summary>
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>完整规范路径。</summary>
    public string FullPath { get; set; } = string.Empty;

    public string ParentPath { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public FolderStatus Status { get; set; } = FolderStatus.Active;

    /// <summary>是否由本程序创建并登记。非本程序创建的记录永远不会被清理。</summary>
    public bool CreatedByApp { get; set; } = true;

    public string MarkerFileName { get; set; } = AppInfo.MarkerFileName;

    public DateTimeOffset? LastCheckedAt { get; set; }

    public DateTimeOffset? RecycledAt { get; set; }

    public string? LastError { get; set; }

    public int FailCount { get; set; }

    [JsonIgnore]
    public bool IsExpired => DateTimeOffset.Now >= ExpiresAt;

    [JsonIgnore]
    public TimeSpan Remaining => ExpiresAt - DateTimeOffset.Now;

    public string RemainingText
    {
        get
        {
            var r = Remaining;
            if (r <= TimeSpan.Zero)
            {
                var o = -r;
                if (o.TotalDays >= 1)
                {
                    return $"已过期 {(int)o.TotalDays} 天 {o.Hours} 小时";
                }

                return o.TotalHours >= 1 ? $"已过期 {(int)o.TotalHours} 小时" : "已过期";
            }

            if (r.TotalDays >= 1)
            {
                return $"{(int)r.TotalDays} 天 {r.Hours} 小时";
            }

            return r.TotalHours >= 1 ? $"{(int)r.TotalHours} 小时 {r.Minutes} 分" : $"{r.Minutes} 分钟";
        }
    }

    public static string StatusText(FolderStatus status) => status switch
    {
        FolderStatus.Active => "有效",
        FolderStatus.Expired => "已到期（待清理）",
        FolderStatus.Recycled => "已移入回收站",
        FolderStatus.Missing => "文件夹不存在",
        FolderStatus.Blocked => "安全校验未通过",
        FolderStatus.Failed => "清理失败",
        _ => status.ToString()
    };
}

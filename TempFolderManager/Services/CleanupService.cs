using TempFolderManager.Models;
using TempFolderManager.Security;

namespace TempFolderManager.Services;

public sealed class CleanupItemResult
{
    public TempFolder Folder { get; init; } = null!;
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class CleanupReport
{
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public int Checked { get; init; }
    public int Recycled { get; init; }
    public int Failed { get; init; }
    public int Skipped { get; init; }
    public List<CleanupItemResult> Items { get; init; } = new();
    public bool AbortedDueToCorruption { get; init; }
}

/// <summary>
/// 自动清理执行模块。命令行 `TempFolderManager.exe --cleanup` 直接调用本服务后退出，
/// 不依赖主界面运行。
/// </summary>
public static class CleanupService
{
    private static readonly object Sync = new();

    /// <summary>
    /// 手动提前删除指定记录。走与自动清理完全相同的安全校验与回收站流程，
    /// 不要求记录已到期。
    /// </summary>
    public static CleanupItemResult DeleteSingle(Guid id)
    {
        lock (Sync)
        {
            var list = FolderStore.Load(out var corrupted);
            if (corrupted)
            {
                return new CleanupItemResult
                {
                    Success = false,
                    Message = "配置文件损坏，已拒绝执行任何删除操作"
                };
            }

            var f = list.FirstOrDefault(x => x.Id == id);
            if (f is null)
            {
                return new CleanupItemResult { Success = false, Message = "记录不存在" };
            }

            f.LastCheckedAt = DateTimeOffset.Now;

            if (!Directory.Exists(f.FullPath))
            {
                f.Status = FolderStatus.Missing;
                f.LastError = "文件夹已不存在（可能被手动删除或移动）";
                FolderStore.Save(list);
                LogService.Cleanup($"手动删除跳过（文件夹不存在）：{f.FullPath}");
                return new CleanupItemResult { Folder = f, Success = false, Message = f.LastError! };
            }

            var check = PathSafetyValidator.ValidateForCleanup(f);
            if (!check.Ok)
            {
                f.Status = FolderStatus.Blocked;
                f.LastError = check.Reason;
                f.FailCount++;
                FolderStore.Save(list);
                LogService.Cleanup($"手动删除被拒绝：{f.FullPath} —— {check.Reason}");
                return new CleanupItemResult { Folder = f, Success = false, Message = check.Reason };
            }

            if (!RecycleBinService.Probe(f.FullPath, out var probeReason))
            {
                f.Status = FolderStatus.Failed;
                f.LastError = "回收站不可用，已保留原文件夹：" + probeReason;
                f.FailCount++;
                FolderStore.Save(list);
                LogService.Cleanup($"手动删除放弃（回收站不可用）：{f.FullPath} —— {probeReason}");
                return new CleanupItemResult { Folder = f, Success = false, Message = f.LastError! };
            }

            var result = RecycleBinService.SendToRecycleBin(f.FullPath);
            if (result.Success && result.ConfirmedRecycled)
            {
                f.Status = FolderStatus.Recycled;
                f.RecycledAt = DateTimeOffset.Now;
                f.LastError = null;
                FolderStore.Save(list);
                LogService.Cleanup($"手动删除，已移入回收站：{f.FullPath}");
                return new CleanupItemResult { Folder = f, Success = true, Message = result.Message };
            }

            f.Status = FolderStatus.Failed;
            f.LastError = result.Message;
            f.FailCount++;
            FolderStore.Save(list);
            LogService.Cleanup($"手动删除失败：{f.FullPath} —— {result.Message}");
            return new CleanupItemResult { Folder = f, Success = false, Message = result.Message };
        }
    }

    public static CleanupReport Run(bool sendNotifications = true)
    {
        lock (Sync)
        {
            var started = DateTimeOffset.Now;
            var items = new List<CleanupItemResult>();
            var recycled = 0;
            var failed = 0;
            var skipped = 0;
            var checkedCount = 0;

            LogService.Cleanup("===== 开始清理检查 =====");

            // 读取记录。若文件损坏，Load 会隔离文件并返回空列表 —— 此时绝不执行任何删除。
            var list = FolderStore.Load(out var corrupted);
            if (corrupted)
            {
                LogService.Cleanup("folders.json 损坏，已中止本次清理，未删除任何文件");
                LogService.Cleanup("===== 清理检查结束（中止）=====");
                return new CleanupReport
                {
                    StartedAt = started,
                    FinishedAt = DateTimeOffset.Now,
                    AbortedDueToCorruption = true,
                    Items = items
                };
            }

            var now = DateTimeOffset.Now;
            var changed = false;

            foreach (var f in list)
            {
                checkedCount++;
                f.LastCheckedAt = now;

                if (f.Status == FolderStatus.Recycled)
                {
                    skipped++;
                    continue;
                }

                if (!f.CreatedByApp)
                {
                    skipped++;
                    LogService.Cleanup($"跳过（非本程序创建）：{f.FullPath}");
                    continue;
                }

                if (!Directory.Exists(f.FullPath))
                {
                    if (f.Status != FolderStatus.Missing)
                    {
                        f.Status = FolderStatus.Missing;
                        f.LastError = "文件夹已不存在（可能被手动删除或移动）";
                        changed = true;
                    }

                    skipped++;
                    LogService.Cleanup($"跳过（文件夹不存在）：{f.FullPath}");
                    continue;
                }

                if (f.ExpiresAt > now)
                {
                    if (f.Status is FolderStatus.Expired or FolderStatus.Failed)
                    {
                        f.Status = FolderStatus.Active;
                        f.LastError = null;
                        changed = true;
                    }

                    skipped++;
                    continue;
                }

                // ---- 到期：进入安全删除流程 ----
                var check = PathSafetyValidator.ValidateForCleanup(f);
                if (!check.Ok)
                {
                    f.Status = check.Reason.Contains("文件夹不存在", StringComparison.Ordinal)
                        ? FolderStatus.Missing
                        : FolderStatus.Blocked;
                    f.LastError = check.Reason;
                    f.FailCount++;
                    changed = true;
                    failed++;

                    LogService.Cleanup($"拒绝清理：{f.FullPath} —— {check.Reason}");
                    items.Add(new CleanupItemResult { Folder = f, Success = false, Message = check.Reason });
                    continue;
                }

                // 先探测回收站在该位置确实可用，避免 Shell 静默改为永久删除
                if (!RecycleBinService.Probe(f.FullPath, out var probeReason))
                {
                    f.Status = FolderStatus.Failed;
                    f.LastError = "回收站不可用，已保留原文件夹：" + probeReason;
                    f.FailCount++;
                    changed = true;
                    failed++;

                    LogService.Cleanup($"放弃清理（回收站不可用）：{f.FullPath} —— {probeReason}");
                    items.Add(new CleanupItemResult { Folder = f, Success = false, Message = f.LastError! });
                    continue;
                }

                var result = RecycleBinService.SendToRecycleBin(f.FullPath);
                if (result.Success && result.ConfirmedRecycled)
                {
                    f.Status = FolderStatus.Recycled;
                    f.RecycledAt = DateTimeOffset.Now;
                    f.LastError = null;
                    recycled++;
                    LogService.Cleanup($"已移入回收站：{f.FullPath}（{result.Message}）");
                    items.Add(new CleanupItemResult { Folder = f, Success = true, Message = result.Message });
                }
                else
                {
                    f.Status = FolderStatus.Failed;
                    f.LastError = result.Message;
                    f.FailCount++;
                    failed++;
                    LogService.Cleanup($"清理失败：{f.FullPath} —— {result.Message}");
                    items.Add(new CleanupItemResult { Folder = f, Success = false, Message = result.Message });
                }

                changed = true;
            }

            if (changed)
            {
                FolderStore.Save(list);
            }

            LogService.Cleanup(
                $"===== 清理检查结束：检查 {checkedCount}，移入回收站 {recycled}，失败 {failed}，跳过 {skipped} =====");

            if (sendNotifications && items.Count > 0)
            {
                try
                {
                    NotificationService.NotifyCleanupResult(items);
                }
                catch (Exception ex)
                {
                    LogService.Error("发送清理通知失败（不影响清理结果）", ex);
                }
            }

            return new CleanupReport
            {
                StartedAt = started,
                FinishedAt = DateTimeOffset.Now,
                Checked = checkedCount,
                Recycled = recycled,
                Failed = failed,
                Skipped = skipped,
                Items = items
            };
        }
    }
}

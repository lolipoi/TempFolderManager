using System.Globalization;
using System.Text;
using TempFolderManager.Models;
using TempFolderManager.Security;

namespace TempFolderManager.Services;

public sealed class CreateResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public TempFolder? Folder { get; init; }
}

/// <summary>
/// 临时文件夹的创建、查询、续期、状态刷新等业务逻辑。
/// 删除动作统一交给 CleanupService / RecycleBinService。
/// </summary>
public static class FolderService
{
    private static readonly object Sync = new();

    public static List<TempFolder> GetAll()
    {
        lock (Sync)
        {
            var list = FolderStore.Load(out _);
            return list.OrderBy(f => f.ExpiresAt).ToList();
        }
    }

    private const int MaxNameLength = 100;

    /// <summary>
    /// 若目标路径已被同名文件夹或文件占用，则自动在名称后追加日期编号（yyMMdd，例如 261220）；
    /// 若该名称仍被占用，继续追加 -2、-3…；未占用时原样返回请求的名称。
    /// 非法名称保持原样，交由安全校验给出明确拒绝原因。
    /// </summary>
    private static string ResolveAvailableName(string? parentDirectory, string requestedName, out bool renamed)
    {
        renamed = false;
        if (requestedName.Length == 0 ||
            requestedName.Length > MaxNameLength ||
            requestedName.Contains("..", StringComparison.Ordinal) ||
            (requestedName.StartsWith('.') && requestedName.Length <= 2) ||
            requestedName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return requestedName;
        }

        var parent = PathSafetyValidator.TryNormalize(parentDirectory);
        if (parent is null || !IsPathOccupied(parent, requestedName))
        {
            return requestedName;
        }

        var dateCode = DateTime.Now.ToString("yyMMdd", CultureInfo.InvariantCulture);
        for (var n = 1; n <= 999; n++)
        {
            var suffix = n == 1 ? dateCode : dateCode + "-" + n.ToString(CultureInfo.InvariantCulture);
            var maxBase = MaxNameLength - suffix.Length;
            if (maxBase < 1)
            {
                break;
            }

            var baseName = requestedName.Length > maxBase ? requestedName[..maxBase] : requestedName;
            var candidate = baseName + suffix;
            if (!IsPathOccupied(parent, candidate))
            {
                renamed = true;
                return candidate;
            }
        }

        return requestedName;
    }

    private static bool IsPathOccupied(string parent, string name)
    {
        try
        {
            var path = Path.Combine(parent, name);
            return Directory.Exists(path) || File.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 创建临时文件夹并登记。全部安全检查在写入前完成。
    /// </summary>
    public static CreateResult Create(string? parentDirectory, string folderName, DateTimeOffset expiresAt)
    {
        lock (Sync)
        {
            try
            {
                if (expiresAt <= DateTimeOffset.Now.AddMinutes(1))
                {
                    return new CreateResult { Success = false, Message = "到期时间必须晚于当前时间" };
                }

            var requestedName = (folderName ?? string.Empty).Trim();

            // 同名文件夹已存在时不覆盖也不报错：自动追加日期编号（yyMMdd，如 261220），
            // 仍重复则继续追加 -2、-3…；最终名称同样交给安全校验做完整检查。
            var finalName = ResolveAvailableName(parentDirectory, requestedName, out var renamed);

            var check = PathSafetyValidator.ValidateForCreation(parentDirectory, finalName, out var fullPath);
            if (!check.Ok)
            {
                LogService.Warn($"拒绝创建：{check.Reason}（父目录={parentDirectory}，名称={finalName}）");
                return new CreateResult { Success = false, Message = check.Reason };
            }

            // 创建目录
            Directory.CreateDirectory(fullPath);

                var record = new TempFolder
                {
                    Id = Guid.NewGuid(),
                    Name = Path.GetFileName(fullPath),
                    FullPath = fullPath,
                    ParentPath = Path.GetDirectoryName(fullPath) ?? string.Empty,
                    CreatedAt = DateTimeOffset.Now,
                    ExpiresAt = expiresAt,
                    Status = FolderStatus.Active,
                    CreatedByApp = true,
                    MarkerFileName = AppInfo.MarkerFileName
                };

                // 写入标识文件：证明该文件夹由本程序创建
                var markerPath = Path.Combine(fullPath, AppInfo.MarkerFileName);
                File.WriteAllText(markerPath, record.Id.ToString("D"), new UTF8Encoding(false));
                try
                {
                    File.SetAttributes(markerPath, FileAttributes.Hidden);
                }
                catch
                {
                    // 隐藏失败不影响功能
                }

                var list = FolderStore.Load(out _);
                list.Add(record);
                FolderStore.Save(list);

                LogService.Info(renamed
                    ? $"同名文件夹已存在，自动改名后创建：{fullPath}，到期 {expiresAt:yyyy-MM-dd HH:mm}"
                    : $"已创建临时文件夹：{fullPath}，到期 {expiresAt:yyyy-MM-dd HH:mm}");
                return new CreateResult
                {
                    Success = true,
                    Message = renamed ? $"同名已存在，已创建为「{record.Name}」" : "创建成功",
                    Folder = record
                };
            }
            catch (UnauthorizedAccessException)
            {
                LogService.Warn($"创建失败（权限不足）：{parentDirectory}\\{folderName}");
                return new CreateResult { Success = false, Message = "权限不足，无法在该位置创建文件夹" };
            }
            catch (IOException ex)
            {
                LogService.Warn($"创建失败：{ex.Message}");
                return new CreateResult { Success = false, Message = "创建失败：" + ex.Message };
            }
            catch (Exception ex)
            {
                LogService.Error("创建临时文件夹异常", ex);
                return new CreateResult { Success = false, Message = "创建失败：" + ex.Message };
            }
        }
    }

    /// <summary>
    /// 刷新所有记录的状态（文件夹是否还存在、是否到期、是否可通过安全校验），不执行任何删除。
    /// </summary>
    public static List<TempFolder> Refresh()
    {
        lock (Sync)
        {
            var list = FolderStore.Load(out var corrupted);
            var changed = false;

            foreach (var f in list)
            {
                if (f.Status == FolderStatus.Recycled)
                {
                    continue;
                }

                var newStatus = f.Status;
                string? error = null;

                if (!Directory.Exists(f.FullPath))
                {
                    newStatus = FolderStatus.Missing;
                    error = "文件夹已不存在（可能被手动删除或移动）";
                }
                else
                {
                    // 完整重跑清理前的安全校验（只校验、不删除），
                    // 让列表如实显示「为什么这个文件夹不能被清理」，而不是把上次的失败原因抹掉。
                    var check = PathSafetyValidator.ValidateForCleanup(f);
                    if (!check.Ok)
                    {
                        newStatus = FolderStatus.Blocked;
                        error = check.Reason;
                    }
                    else
                    {
                        newStatus = f.ExpiresAt <= DateTimeOffset.Now ? FolderStatus.Expired : FolderStatus.Active;
                        error = null;
                    }
                }

                if (f.Status != newStatus || f.LastError != error)
                {
                    f.Status = newStatus;
                    f.LastError = error;
                    changed = true;
                }

                f.LastCheckedAt = DateTimeOffset.Now;
                changed = true;
            }

            if (changed && !corrupted)
            {
                FolderStore.Save(list);
            }

            return list.OrderBy(f => f.ExpiresAt).ToList();
        }
    }

    public static bool UpdateExpiry(Guid id, DateTimeOffset newExpiry, out string message)
    {
        lock (Sync)
        {
            message = string.Empty;
            var list = FolderStore.Load(out _);
            var f = list.FirstOrDefault(x => x.Id == id);
            if (f is null)
            {
                message = "记录不存在";
                return false;
            }

            if (newExpiry <= DateTimeOffset.Now.AddMinutes(1))
            {
                message = "到期时间必须晚于当前时间";
                return false;
            }

            f.ExpiresAt = newExpiry;
            if (f.Status == FolderStatus.Expired)
            {
                f.Status = FolderStatus.Active;
            }

            FolderStore.Save(list);
            LogService.Info($"修改有效期：{f.FullPath} -> {newExpiry:yyyy-MM-dd HH:mm}");
            message = "有效期已更新";
            return true;
        }
    }

    /// <summary>立即续期：在原到期时间（若已过期则从现在）基础上增加 days 天。</summary>
    public static bool Renew(Guid id, int days, out string message)
    {
        lock (Sync)
        {
            message = string.Empty;
            if (days is < 1 or > 3650)
            {
                message = "续期天数需在 1 ~ 3650 之间";
                return false;
            }

            var list = FolderStore.Load(out _);
            var f = list.FirstOrDefault(x => x.Id == id);
            if (f is null)
            {
                message = "记录不存在";
                return false;
            }

            var baseTime = f.ExpiresAt > DateTimeOffset.Now ? f.ExpiresAt : DateTimeOffset.Now;
            f.ExpiresAt = baseTime.AddDays(days);
            if (f.Status is FolderStatus.Expired or FolderStatus.Failed)
            {
                f.Status = FolderStatus.Active;
                f.LastError = null;
            }

            FolderStore.Save(list);
            LogService.Info($"续期 {days} 天：{f.FullPath} -> {f.ExpiresAt:yyyy-MM-dd HH:mm}");
            message = $"已续期至 {f.ExpiresAt:yyyy-MM-dd HH:mm}";
            return true;
        }
    }

    /// <summary>仅移除记录，不触碰磁盘上的任何文件。</summary>
    public static bool RemoveRecord(Guid id, out string message)
    {
        lock (Sync)
        {
            message = string.Empty;
            var list = FolderStore.Load(out _);
            var f = list.FirstOrDefault(x => x.Id == id);
            if (f is null)
            {
                message = "记录不存在";
                return false;
            }

            list.Remove(f);
            FolderStore.Save(list);
            LogService.Info($"仅移除记录（未删除文件）：{f.FullPath}");
            message = "记录已移除，磁盘上的文件夹未做任何改动";
            return true;
        }
    }

    public static bool OpenInExplorer(Guid id, out string message)
    {
        message = string.Empty;
        var f = GetAll().FirstOrDefault(x => x.Id == id);
        if (f is null)
        {
            message = "记录不存在";
            return false;
        }

        if (!Directory.Exists(f.FullPath))
        {
            message = "文件夹已不存在";
            return false;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + f.FullPath + "\"",
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception ex)
        {
            message = "打开失败：" + ex.Message;
            return false;
        }
    }
}

using System.Text;
using Microsoft.Win32;
using TempFolderManager.Models;
using TempFolderManager.Native;

namespace TempFolderManager.Security;

public readonly struct SafetyResult
{
    public bool Ok { get; }
    public string Reason { get; }

    private SafetyResult(bool ok, string reason)
    {
        Ok = ok;
        Reason = reason;
    }

    public static SafetyResult Pass() => new(true, string.Empty);

    public static SafetyResult Fail(string reason) => new(false, reason);

    public override string ToString() => Ok ? "OK" : Reason;
}

/// <summary>
/// 安全验证模块：所有创建与清理操作都必须先通过这里。
/// 设计原则：任何一项检查无法确认时，一律判定为「不安全」，保留文件，绝不删除。
/// </summary>
public static class PathSafetyValidator
{
    /// <summary>路径中任意层级都不允许出现的目录名。</summary>
    private static readonly HashSet<string> BlockedSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin",
        "System Volume Information",
        "Windows",
        "Windows.old",
        "$Windows.~BT",
        "$Windows.~WS",
        "Program Files",
        "Program Files (x86)",
        "ProgramData",
        "Documents and Settings",
        "Recovery",
        "Boot",
        "EFI",
        "PerfLogs",
        "MSOCache",
        "Config.MSI",
        "Intel",
        "AMD",
        "NVIDIA"
    };

    /// <summary>不允许被登记为临时文件夹本身的路径（可以作为上级目录）。</summary>
    private static readonly List<string> ProtectedExactPaths = BuildProtectedExactPaths();

    private static List<string> BuildProtectedExactPaths()
    {
        var list = new List<string>();
        void Add(Environment.SpecialFolder folder)
        {
            try
            {
                var p = Environment.GetFolderPath(folder);
                if (!string.IsNullOrWhiteSpace(p))
                {
                    list.Add(p);
                }
            }
            catch
            {
                // 忽略
            }
        }

        Add(Environment.SpecialFolder.UserProfile);
        Add(Environment.SpecialFolder.Desktop);
        Add(Environment.SpecialFolder.DesktopDirectory);
        Add(Environment.SpecialFolder.Personal);
        Add(Environment.SpecialFolder.MyPictures);
        Add(Environment.SpecialFolder.MyMusic);
        Add(Environment.SpecialFolder.MyVideos);
        Add(Environment.SpecialFolder.Favorites);
        Add(Environment.SpecialFolder.CommonDesktopDirectory);
        Add(Environment.SpecialFolder.CommonDocuments);
        Add(Environment.SpecialFolder.CommonPictures);
        Add(Environment.SpecialFolder.CommonMusic);
        Add(Environment.SpecialFolder.CommonVideos);
        Add(Environment.SpecialFolder.StartMenu);
        Add(Environment.SpecialFolder.CommonStartMenu);
        Add(Environment.SpecialFolder.Startup);
        Add(Environment.SpecialFolder.CommonStartup);
        Add(Environment.SpecialFolder.SendTo);
        Add(Environment.SpecialFolder.Templates);
        Add(Environment.SpecialFolder.Recent);
        Add(Environment.SpecialFolder.ApplicationData);
        Add(Environment.SpecialFolder.LocalApplicationData);
        Add(Environment.SpecialFolder.CommonApplicationData);
        Add(Environment.SpecialFolder.System);
        Add(Environment.SpecialFolder.SystemX86);
        Add(Environment.SpecialFolder.Windows);
        Add(Environment.SpecialFolder.ProgramFiles);
        Add(Environment.SpecialFolder.ProgramFilesX86);
        Add(Environment.SpecialFolder.CommonProgramFiles);
        Add(Environment.SpecialFolder.CommonProgramFilesX86);
        Add(Environment.SpecialFolder.Fonts);
        Add(Environment.SpecialFolder.NetworkShortcuts);
        Add(Environment.SpecialFolder.PrinterShortcuts);
        Add(Environment.SpecialFolder.Cookies);
        Add(Environment.SpecialFolder.History);
        Add(Environment.SpecialFolder.InternetCache);

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            foreach (var name in new[]
                     {
                         "Downloads", "OneDrive", "OneDrive - Personal", "Contacts", "Links",
                         "Saved Games", "Searches", "3D Objects", "Videos", "Pictures",
                         "Documents", "Music", "Desktop", "Public"
                     })
            {
                list.Add(Path.Combine(profile, name));
            }
        }

        var publicProfile = Environment.GetEnvironmentVariable("PUBLIC");
        if (!string.IsNullOrWhiteSpace(publicProfile))
        {
            list.Add(publicProfile);
        }

        // 各磁盘的 Users 根目录本身（其下级目录允许使用）
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                var root = drive.RootDirectory.FullName;
                list.Add(Path.Combine(root, "Users"));
                list.Add(Path.Combine(root, "Users", "Public"));
                list.Add(Path.Combine(root, "Documents and Settings"));
            }
            catch
            {
                // 忽略
            }
        }

        list.Add(AppInfo.DataDirectory);

        return list
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(TryNormalize)
            .Where(p => p is not null)
            .Select(p => p!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>规范化路径，失败返回 null。</summary>
    public static string? TryNormalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var full = Path.GetFullPath(path.Trim().Trim('"'));
            if (full.Length > 2 && full.EndsWith(Path.DirectorySeparatorChar))
            {
                full = full.TrimEnd(Path.DirectorySeparatorChar);
            }

            return full;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsUnder(string path, string root)
    {
        if (path.Equals(root, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 基础结构检查：绝对路径、无路径穿越、无危险段、非盘符根、非 UNC、非受保护目录。
    /// </summary>
    public static SafetyResult ValidatePathStructure(string? rawPath, out string normalized)
    {
        normalized = string.Empty;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return SafetyResult.Fail("路径为空");
        }

        var trimmed = rawPath.Trim().Trim('"');
        if (trimmed.Contains("..", StringComparison.Ordinal))
        {
            return SafetyResult.Fail("路径包含 .. 等穿越片段");
        }

        if (trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return SafetyResult.Fail("路径包含非法字符");
        }

        string full;
        try
        {
            full = Path.GetFullPath(trimmed);
        }
        catch (Exception ex)
        {
            return SafetyResult.Fail("路径无法解析：" + ex.Message);
        }

        if (!Path.IsPathRooted(full))
        {
            return SafetyResult.Fail("不是绝对路径");
        }

        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return SafetyResult.Fail("不支持网络路径（UNC），该类位置没有回收站");
        }

        var root = Path.GetPathRoot(full) ?? string.Empty;
        if (string.IsNullOrEmpty(root))
        {
            return SafetyResult.Fail("无法确定所在磁盘");
        }

        if (full.TrimEnd(Path.DirectorySeparatorChar).Equals(root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return SafetyResult.Fail("不允许将整个磁盘登记为临时文件夹");
        }

        // 至少两级目录深度：拒绝 D:\xxx 这类顶层目录
        var relative = full[root.Length..].Trim(Path.DirectorySeparatorChar);
        var segments = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return SafetyResult.Fail("文件夹层级过浅（必须位于磁盘根目录的下一级以下）");
        }

        foreach (var seg in segments)
        {
            if (BlockedSegments.Contains(seg))
            {
                return SafetyResult.Fail($"路径包含受保护的系统目录段：{seg}");
            }
        }

        foreach (var protectedPath in ProtectedExactPaths)
        {
            if (full.Equals(protectedPath, StringComparison.OrdinalIgnoreCase))
            {
                return SafetyResult.Fail("不允许将用户目录或系统目录本身登记为临时文件夹");
            }

            if (IsUnder(protectedPath, full))
            {
                return SafetyResult.Fail("该路径是受保护目录的上级目录，拒绝登记");
            }
        }

        // 本程序自身的数据目录必须受到保护（其下级与上级都不允许登记）
        if (IsUnder(full, AppInfo.DataDirectory))
        {
            return SafetyResult.Fail("不允许在本程序的数据目录内登记临时文件夹");
        }

        // 保护本程序自身：只禁止「程序所在目录本身」以及「包含程序 EXE 的目录」。
        // 注意：绝不能禁止程序所在目录的【下级】目录 —— 便携版 EXE 常被直接放在桌面，
        // 若按「位于 EXE 目录下」一律拒绝，桌面上的所有临时文件夹都会永远无法清理。
        try
        {
            var exePath = TryNormalize(AppInfo.ExePath);
            if (exePath is not null)
            {
                var exeDir = TryNormalize(Path.GetDirectoryName(exePath));
                if (exeDir is not null && full.Equals(exeDir, StringComparison.OrdinalIgnoreCase))
                {
                    return SafetyResult.Fail("不允许将本程序所在目录本身登记为临时文件夹");
                }

                // full 是 EXE 的上级目录 → 清理会把程序自己删掉
                if (IsUnder(exePath, full))
                {
                    return SafetyResult.Fail("该目录包含本程序的可执行文件，不能登记为临时文件夹");
                }
            }
        }
        catch
        {
            // 忽略
        }

        normalized = full.Length > 2 ? full.TrimEnd(Path.DirectorySeparatorChar) : full;
        return SafetyResult.Pass();
    }

    /// <summary>
    /// 检查路径本身或其任何上级目录是否为符号链接 / 目录联接。
    /// </summary>
    public static SafetyResult ValidateNoReparsePoints(string fullPath)
    {
        try
        {
            var current = fullPath;
            while (!string.IsNullOrEmpty(current))
            {
                var root = Path.GetPathRoot(current);
                if (root is not null && current.TrimEnd(Path.DirectorySeparatorChar)
                        .Equals(root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                if (Directory.Exists(current) || File.Exists(current))
                {
                    var attrs = File.GetAttributes(current);
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                    {
                        return SafetyResult.Fail($"路径或其上级目录是符号链接/目录联接：{current}");
                    }
                }

                var parent = Directory.GetParent(current);
                if (parent is null)
                {
                    break;
                }

                current = parent.FullName;
            }
        }
        catch (Exception ex)
        {
            return SafetyResult.Fail("无法检查符号链接状态：" + ex.Message);
        }

        // 二次确认：解析最终路径，必须与登记路径完全一致
        var final = PathNative.TryGetFinalPath(fullPath);
        if (final is null)
        {
            return SafetyResult.Fail("无法解析文件夹的真实路径（可能被占用或权限不足）");
        }

        var normalizedFinal = TryNormalize(final);
        if (normalizedFinal is null ||
            !normalizedFinal.Equals(fullPath, StringComparison.OrdinalIgnoreCase))
        {
            return SafetyResult.Fail($"真实路径与登记路径不一致（疑似被链接替换）：{final}");
        }

        return SafetyResult.Pass();
    }

    /// <summary>校验记录本身的字段完整性，防止因配置文件损坏而猜测删除目标。</summary>
    public static SafetyResult ValidateRecordIntegrity(TempFolder? record)
    {
        if (record is null)
        {
            return SafetyResult.Fail("记录为空");
        }

        if (record.Id == Guid.Empty)
        {
            return SafetyResult.Fail("记录缺少唯一 ID");
        }

        if (!record.CreatedByApp)
        {
            return SafetyResult.Fail("该记录不是由本程序创建，禁止处理");
        }

        if (!string.Equals(record.MarkerFileName, AppInfo.MarkerFileName, StringComparison.Ordinal))
        {
            return SafetyResult.Fail("记录中的标识文件名被篡改");
        }

        if (record.CreatedAt == default || record.ExpiresAt == default)
        {
            return SafetyResult.Fail("记录缺少时间信息");
        }

        if (string.IsNullOrWhiteSpace(record.Name))
        {
            return SafetyResult.Fail("记录缺少名称");
        }

        return SafetyResult.Pass();
    }

    /// <summary>校验文件夹内部的标识文件，证明它确实是本程序创建的那一个。</summary>
    public static SafetyResult ValidateMarker(TempFolder record)
    {
        try
        {
            var markerPath = Path.Combine(record.FullPath, AppInfo.MarkerFileName);
            if (!File.Exists(markerPath))
            {
                return SafetyResult.Fail("文件夹内缺少本程序的标识文件，已被用户修改或替换");
            }

            var content = File.ReadAllText(markerPath, Encoding.UTF8).Trim();
            if (!Guid.TryParse(content, out var id) || id != record.Id)
            {
                return SafetyResult.Fail("标识文件内容与记录 ID 不匹配，已被替换");
            }

            return SafetyResult.Pass();
        }
        catch (Exception ex)
        {
            return SafetyResult.Fail("无法读取标识文件：" + ex.Message);
        }
    }

    /// <summary>
    /// 创建文件夹前的完整校验。
    /// </summary>
    public static SafetyResult ValidateForCreation(string? parentDirectory, string? folderName, out string fullPath)
    {
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(folderName))
        {
            return SafetyResult.Fail("文件夹名称不能为空");
        }

        var name = folderName.Trim();
        if (name.Length > 100)
        {
            return SafetyResult.Fail("文件夹名称过长（最多 100 个字符）");
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.Contains(Path.DirectorySeparatorChar) ||
            name.Contains(Path.AltDirectorySeparatorChar) ||
            name.Contains("..", StringComparison.Ordinal))
        {
            return SafetyResult.Fail("文件夹名称包含非法字符");
        }

        if (name.StartsWith('.') && name.Length <= 2)
        {
            return SafetyResult.Fail("文件夹名称无效");
        }

        if (BlockedSegments.Contains(name))
        {
            return SafetyResult.Fail("该名称属于受保护的系统目录名");
        }

        var parent = TryNormalize(parentDirectory);
        if (parent is null)
        {
            return SafetyResult.Fail("父目录无效");
        }

        if (!Directory.Exists(parent))
        {
            return SafetyResult.Fail("父目录不存在");
        }

        var candidate = Path.Combine(parent, name);
        var structure = ValidatePathStructure(candidate, out var normalized);
        if (!structure.Ok)
        {
            return structure;
        }

        // 名称规范化后必须仍然落在父目录内（防止任何形式的逃逸）
        var parentOfNormalized = Directory.GetParent(normalized)?.FullName;
        if (parentOfNormalized is null ||
            !TryNormalize(parentOfNormalized)!.Equals(parent, StringComparison.OrdinalIgnoreCase))
        {
            return SafetyResult.Fail("目标路径未落在指定的父目录内");
        }

        if (Directory.Exists(normalized) || File.Exists(normalized))
        {
            return SafetyResult.Fail("同名文件夹或文件已存在");
        }

        var reparse = ValidateNoReparsePoints(parent);
        if (!reparse.Ok)
        {
            return reparse;
        }

        var drive = new DriveInfo(Path.GetPathRoot(normalized) ?? "C:\\");
        if (drive.DriveType != DriveType.Fixed)
        {
            return SafetyResult.Fail($"仅支持本地固定磁盘，当前磁盘类型为 {drive.DriveType}");
        }

        if (!drive.IsReady)
        {
            return SafetyResult.Fail("目标磁盘未就绪");
        }

        if (!RecycleBinSupport.IsAvailable(normalized, out var reason))
        {
            return SafetyResult.Fail("该位置不支持回收站：" + reason);
        }

        fullPath = normalized;
        return SafetyResult.Pass();
    }

    /// <summary>
    /// 清理前的最终校验。全部通过才允许执行回收站操作。
    /// </summary>
    public static SafetyResult ValidateForCleanup(TempFolder? record)
    {
        var integrity = ValidateRecordIntegrity(record);
        if (!integrity.Ok)
        {
            return integrity;
        }

        var r = record!;

        var structure = ValidatePathStructure(r.FullPath, out var normalized);
        if (!structure.Ok)
        {
            return structure;
        }

        if (!normalized.Equals(r.FullPath, StringComparison.OrdinalIgnoreCase))
        {
            return SafetyResult.Fail("登记路径与规范化路径不一致");
        }

        if (!Directory.Exists(normalized))
        {
            return SafetyResult.Fail("文件夹不存在");
        }

        var reparse = ValidateNoReparsePoints(normalized);
        if (!reparse.Ok)
        {
            return reparse;
        }

        var marker = ValidateMarker(r);
        if (!marker.Ok)
        {
            return marker;
        }

        if (!RecycleBinSupport.IsAvailable(normalized, out var rbReason))
        {
            return SafetyResult.Fail("回收站不可用，已保留原文件夹：" + rbReason);
        }

        return SafetyResult.Pass();
    }
}

/// <summary>判断某个位置是否真正具备「移入回收站」能力。</summary>
public static class RecycleBinSupport
{
    public static bool IsAvailable(string fullPath, out string reason)
    {
        reason = string.Empty;
        try
        {
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(root))
            {
                reason = "无法确定磁盘";
                return false;
            }

            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed)
            {
                reason = $"磁盘类型为 {drive.DriveType}，不保证回收站可用";
                return false;
            }

            if (!RecycleBinNative.Query(root, out _, out _))
            {
                reason = "系统报告该磁盘没有可用的回收站";
                return false;
            }

            // 组策略：禁止使用回收站（删除即永久删除）
            if (ReadDword(Registry.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoRecycleFiles") == 1 ||
                ReadDword(Registry.LocalMachine,
                    @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoRecycleFiles") == 1)
            {
                reason = "系统策略已禁用回收站（NoRecycleFiles）";
                return false;
            }

            // 卷级别的「直接删除」设置
            if (IsVolumeNukeOnDelete(root))
            {
                reason = "该磁盘已设置为删除时不使用回收站";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            reason = "检查回收站状态失败：" + ex.Message;
            return false;
        }
    }

    private static int? ReadDword(RegistryKey hive, string subKey, string name)
    {
        try
        {
            using var key = hive.OpenSubKey(subKey);
            var v = key?.GetValue(name);
            if (v is int i)
            {
                return i;
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsVolumeNukeOnDelete(string root)
    {
        try
        {
            var volumeGuid = GetVolumeGuid(root);
            if (string.IsNullOrEmpty(volumeGuid))
            {
                return false;
            }

            using var key = Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volumes\{volumeGuid}");
            var v = key?.GetValue("NukeOnDelete");
            return v is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetVolumeGuid(string root)
    {
        try
        {
            var sb = new StringBuilder(64);
            if (!GetVolumeNameForVolumeMountPointW(root, sb, sb.Capacity))
            {
                return null;
            }

            var s = sb.ToString(); // 形如 \\?\Volume{GUID}\
            var start = s.IndexOf('{');
            var end = s.IndexOf('}');
            if (start < 0 || end <= start)
            {
                return null;
            }

            return s.Substring(start, end - start + 1);
        }
        catch
        {
            return null;
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string lpszVolumeMountPoint, StringBuilder lpszVolumeName, int cchBufferLength);
}

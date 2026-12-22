using Microsoft.Win32;

namespace TempFolderManager.Services;

public sealed class ContextMenuResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool RequiresAdmin { get; init; }
}

/// <summary>
/// 右键菜单集成（注册表，HKCU，无需管理员权限）。
///
/// 覆盖位置（共 4 个菜单项）：
///   1. 桌面空白处：HKCU\Software\Classes\DesktopBackground\Shell（新建、管理）
///   2. 文件夹窗口背景：HKCU\Software\Classes\Directory\Background\shell（新建、管理）
///
/// v1.0.6 起不再注册「文件夹本身」位置的「在此文件夹中新建临时文件夹」；
/// 旧版本可能已写入该键，安装 / 卸载时会自动清理（见 LegacyEntries）。
///
/// 限制说明：Windows 11 的新式右键菜单只显示实现了 IExplorerCommand 的
/// Shell 扩展（需注册进程外 COM 服务器），传统注册表项会出现在
/// 「显示更多选项」中。本程序选择稳定性优先，注册传统菜单项。
/// </summary>
public static class ContextMenuService
{
    private const string Base = @"Software\Classes";

    private sealed record Entry(string KeyName, string MenuText, string Arguments, string Location, IconKind Icon);

    private enum IconKind
    {
        NewFolder,
        Manage
    }

    private static List<Entry> BuildEntries() => new()
    {
        new Entry("TempFolderManager.New", "新建临时文件夹", "--create", "DesktopBackground", IconKind.NewFolder),
        new Entry("TempFolderManager.Manage", "管理临时文件夹", "--manage", "DesktopBackground", IconKind.Manage),

        new Entry("TempFolderManager.New", "新建临时文件夹", "--create", "DirectoryBackground", IconKind.NewFolder),
        new Entry("TempFolderManager.Manage", "管理临时文件夹", "--manage", "DirectoryBackground", IconKind.Manage)
    };

    /// <summary>
    /// 旧版本（≤ v1.0.5）曾注册在「文件夹本身」位置的菜单项。
    /// 现在不再注册，但旧版本可能已留下注册表键；安装与卸载时都会删除本程序自己的这个键。
    /// </summary>
    private static readonly (string KeyName, string Location)[] LegacyEntries =
    {
        ("TempFolderManager.New", "Directory")
    };

    /// <summary>供自检读取的只读入口：当前声明的注册项（不访问注册表）。</summary>
    internal static IReadOnlyList<(string Location, string MenuText)> DeclaredEntries()
        => BuildEntries().Select(e => (e.Location, e.MenuText)).ToList();

    /// <summary>供自检读取的只读入口：需要保留清理的旧版遗留位置。</summary>
    internal static IReadOnlyList<string> DeclaredLegacyLocations()
        => LegacyEntries.Select(x => x.Location).ToList();

    private static string GetParentKeyPath(string location) => location switch
    {
        "DesktopBackground" => $@"{Base}\DesktopBackground\Shell",
        "DirectoryBackground" => $@"{Base}\Directory\Background\shell",
        "Directory" => $@"{Base}\Directory\shell",
        _ => throw new ArgumentOutOfRangeException(nameof(location))
    };

    private static string GetVerbKeyPath(Entry e) => $@"{GetParentKeyPath(e.Location)}\{e.KeyName}";

    private static string BuildCommand(string arguments)
    {
        // 背景菜单使用 %V 传递当前目录；文件夹项使用 %1
        var arg = arguments == "--create" ? " \"%V\"" : string.Empty;
        return $"\"{AppInfo.ExePath}\" {arguments}{arg}";
    }

    public static bool IsInstalled(out string detail)
    {
        var installed = 0;
        var total = 0;
        foreach (var e in BuildEntries())
        {
            total++;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(GetVerbKeyPath(e) + @"\command");
                if (key?.GetValue(null) is string s && s.Contains(AppInfo.ExePath, StringComparison.OrdinalIgnoreCase))
                {
                    installed++;
                }
            }
            catch
            {
                // 忽略
            }
        }

        detail = $"已注册 {installed}/{total} 个菜单项";
        return installed == total;
    }

    /// <summary>是否还存在旧版本遗留在「文件夹本身」位置的菜单项。</summary>
    public static bool HasLegacyEntry(out string detail)
    {
        var found = new List<string>();
        foreach (var (keyName, location) in LegacyEntries)
        {
            try
            {
                using var parent = Registry.CurrentUser.OpenSubKey(GetParentKeyPath(location));
                using var existing = parent?.OpenSubKey(keyName);
                if (existing is not null)
                {
                    found.Add($@"{GetParentKeyPath(location)}\{keyName}");
                }
            }
            catch
            {
                // 忽略
            }
        }

        detail = string.Join("；", found);
        return found.Count > 0;
    }

    /// <summary>删除本程序旧版本遗留的注册表键（只删自己的 TempFolderManager.* 键）。</summary>
    private static int RemoveLegacyEntries()
    {
        var removed = 0;
        foreach (var (keyName, location) in LegacyEntries)
        {
            try
            {
                using var parent = Registry.CurrentUser.OpenSubKey(GetParentKeyPath(location), writable: true);
                if (parent is null)
                {
                    continue;
                }

                using (var existing = parent.OpenSubKey(keyName))
                {
                    if (existing is null)
                    {
                        continue;
                    }
                }

                parent.DeleteSubKeyTree(keyName, throwOnMissingSubKey: false);
                removed++;
            }
            catch (Exception ex)
            {
                LogService.Warn($"清理旧版右键菜单遗留项失败：{GetParentKeyPath(location)}\\{keyName}：{ex.Message}");
            }
        }

        return removed;
    }

    public static ContextMenuResult Install()
    {
        if (string.IsNullOrWhiteSpace(AppInfo.ExePath) || !File.Exists(AppInfo.ExePath))
        {
            return new ContextMenuResult { Success = false, Message = "无法确定程序路径，请从 EXE 所在位置运行" };
        }

        // 先把菜单图标释放到数据目录，注册表的 Icon 值需要指向真实存在的 .ico 文件
        var iconProblem = IconService.EnsureMenuIcons();

        // 清除旧版本遗留在「文件夹本身」位置的菜单项
        var legacyRemoved = RemoveLegacyEntries();

        var errors = new List<string>();
        var count = 0;

        foreach (var e in BuildEntries())
        {
            try
            {
                using var verb = Registry.CurrentUser.CreateSubKey(GetVerbKeyPath(e));
                if (verb is null)
                {
                    errors.Add($"无法创建注册表项：{GetVerbKeyPath(e)}");
                    continue;
                }

                verb.SetValue(null, e.MenuText, RegistryValueKind.String);
                verb.SetValue("MUIVerb", e.MenuText, RegistryValueKind.String);
                verb.SetValue("Icon", ResolveIconValue(e.Icon), RegistryValueKind.String);

                using var cmd = verb.CreateSubKey("command");
                cmd?.SetValue(null, BuildCommand(e.Arguments), RegistryValueKind.String);
                count++;
            }
            catch (UnauthorizedAccessException)
            {
                errors.Add($"权限不足：{GetVerbKeyPath(e)}");
            }
            catch (Exception ex)
            {
                errors.Add($"{GetVerbKeyPath(e)}：{ex.Message}");
            }
        }

        if (iconProblem.Length > 0)
        {
            LogService.Warn("右键菜单图标准备不完整：" + iconProblem);
        }

        if (errors.Count > 0)
        {
            LogService.Warn("安装右键菜单部分失败：" + string.Join("；", errors));
            return new ContextMenuResult
            {
                Success = false,
                Message = $"已注册 {count} 项，失败 {errors.Count} 项：" + string.Join("；", errors),
                RequiresAdmin = errors.Any(x => x.Contains("权限不足", StringComparison.Ordinal))
            };
        }

        LogService.Info($"右键菜单安装成功，共 {count} 项" + (legacyRemoved > 0 ? $"，并清理旧版遗留 {legacyRemoved} 项" : string.Empty));
        return new ContextMenuResult
        {
            Success = true,
            Message = $"已成功注册 {count} 个右键菜单项。Windows 11 请在右键菜单中点击「显示更多选项」查看。"
                      + (legacyRemoved > 0 ? $"已清除旧版遗留的 {legacyRemoved} 项。「文件夹本身」右键不再显示本程序菜单。" : string.Empty)
                      + (iconProblem.Length > 0 ? $"（图标未能加载：{iconProblem}）" : string.Empty)
        };
    }

    /// <summary>
    /// 生成注册表 Icon 值。优先使用释放出来的独立 .ico（菜单图标更贴合语义），
    /// 失败时回退到 EXE 自带图标，保证菜单项始终有图标。
    /// </summary>
    private static string ResolveIconValue(IconKind kind)
    {
        var path = kind == IconKind.NewFolder ? IconService.NewFolderIconPath : IconService.ManageIconPath;
        if (File.Exists(path))
        {
            // 路径可能含空格，按注册表惯例加引号
            return $"\"{path}\"";
        }

        return $"\"{AppInfo.ExePath}\",0";
    }

    public static ContextMenuResult Uninstall()
    {
        var errors = new List<string>();
        var removed = 0;

        foreach (var e in BuildEntries())
        {
            try
            {
                using var parent = Registry.CurrentUser.OpenSubKey(GetParentKeyPath(e.Location), writable: true);
                if (parent is null)
                {
                    continue;
                }

                using (var existing = parent.OpenSubKey(e.KeyName))
                {
                    if (existing is null)
                    {
                        continue;
                    }
                }

                // 只删除本程序自己的键，绝不触碰其他软件的菜单
                parent.DeleteSubKeyTree(e.KeyName, throwOnMissingSubKey: false);
                removed++;
            }
            catch (UnauthorizedAccessException)
            {
                errors.Add($"权限不足：{GetVerbKeyPath(e)}");
            }
            catch (Exception ex)
            {
                errors.Add($"{GetVerbKeyPath(e)}：{ex.Message}");
            }
        }

        // 旧版本遗留在「文件夹本身」位置的菜单项不属于当前注册项，但卸载时一并清理
        removed += RemoveLegacyEntries();

        if (errors.Count > 0)
        {
            LogService.Warn("卸载右键菜单部分失败：" + string.Join("；", errors));
            return new ContextMenuResult
            {
                Success = false,
                Message = $"已移除 {removed} 项，失败 {errors.Count} 项：" + string.Join("；", errors),
                RequiresAdmin = errors.Any(x => x.Contains("权限不足", StringComparison.Ordinal))
            };
        }

        // 菜单项已全部移除，释放出来的图标文件不再被引用
        if (removed > 0)
        {
            IconService.RemoveMenuIcons();
        }

        LogService.Info($"右键菜单已卸载，共移除 {removed} 项");
        return new ContextMenuResult
        {
            Success = true,
            Message = removed == 0 ? "未发现已注册的菜单项，无需卸载" : $"已移除 {removed} 个右键菜单项"
        };
    }
}

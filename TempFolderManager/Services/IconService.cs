using System.Drawing;

namespace TempFolderManager.Services;

/// <summary>
/// 图标资源管理。
///
/// 单文件 EXE 内部无法被注册表的 Icon 值按索引引用多个图标，
/// 因此右键菜单用的两个小图标在安装菜单时释放到数据目录，注册表直接指向 .ico 文件。
/// 程序图标与窗口图标则直接从内嵌资源读取，不依赖任何外部文件。
/// </summary>
public static class IconService
{
    private const string ResourcePrefix = "TempFolderManager.Assets.";

    private static Icon? _appIcon;
    private static readonly object Sync = new();

    public static string IconsDirectory => Path.Combine(AppInfo.DataDirectory, "icons");

    public static string NewFolderIconPath => Path.Combine(IconsDirectory, "menu-new.ico");

    public static string ManageIconPath => Path.Combine(IconsDirectory, "menu-manage.ico");

    /// <summary>
    /// 程序图标（用于窗口标题栏与任务栏）。
    /// 取 32px 尺寸，Windows 会按需自行缩放。
    /// </summary>
    public static Icon? AppIcon
    {
        get
        {
            lock (Sync)
            {
                if (_appIcon is not null)
                {
                    return _appIcon;
                }

                try
                {
                    using var stream = OpenResource("app.ico");
                    if (stream is null)
                    {
                        return null;
                    }

                    // Icon 持有流的所有权，因此这里不能用 using
                    _appIcon = new Icon(stream, new Size(32, 32));
                    return _appIcon;
                }
                catch (Exception ex)
                {
                    LogService.Warn("读取程序图标失败（已忽略）：" + ex.Message);
                    return null;
                }
            }
        }
    }

    /// <summary>把右键菜单需要的图标释放到数据目录。返回失败原因（成功为空）。</summary>
    public static string EnsureMenuIcons()
    {
        try
        {
            Directory.CreateDirectory(IconsDirectory);
            var problems = new List<string>();

            foreach (var (name, path) in new[] { ("menu-new.ico", NewFolderIconPath), ("menu-manage.ico", ManageIconPath) })
            {
                try
                {
                    using var stream = OpenResource(name);
                    if (stream is null)
                    {
                        problems.Add($"缺少内嵌图标资源 {name}");
                        continue;
                    }

                    using var fs = File.Create(path);
                    stream.CopyTo(fs);
                }
                catch (Exception ex)
                {
                    problems.Add($"写入 {name} 失败：{ex.Message}");
                }
            }

            return problems.Count == 0 ? string.Empty : string.Join("；", problems);
        }
        catch (Exception ex)
        {
            return "创建图标目录失败：" + ex.Message;
        }
    }

    /// <summary>卸载右键菜单后清理释放出来的图标文件（仅删除本程序自己写的两个文件）。</summary>
    public static void RemoveMenuIcons()
    {
        foreach (var path in new[] { NewFolderIconPath, ManageIconPath })
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // 图标文件残留不影响功能，忽略
            }
        }
    }

    private static Stream? OpenResource(string fileName)
    {
        var asm = typeof(IconService).Assembly;
        return asm.GetManifestResourceStream(ResourcePrefix + fileName);
    }
}

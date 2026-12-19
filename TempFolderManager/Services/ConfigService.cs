using TempFolderManager.Models;
using TempFolderManager.Security;
using TempFolderManager.Storage;

namespace TempFolderManager.Services;

/// <summary>用户配置（预设名称、有效期、主题等）的读写。</summary>
public static class ConfigService
{
    private static readonly object Sync = new();

    public static AppConfig Load()
    {
        lock (Sync)
        {
            AppInfo.EnsureDirectories();

            if (!JsonStorage.TryRead<AppConfig>(AppInfo.ConfigPath, out var cfg, out var error) || cfg is null)
            {
                if (File.Exists(AppInfo.ConfigPath))
                {
                    var q = JsonStorage.Quarantine(AppInfo.ConfigPath);
                    LogService.Warn($"config.json 无法读取（{error}），已隔离为 {q ?? "（隔离失败）"}，使用默认配置");
                }

                cfg = new AppConfig { Presets = AppConfig.DefaultPresets() };
                cfg.Normalize();
                Save(cfg);
                return cfg;
            }

            cfg.Normalize();
            return cfg;
        }
    }

    public static void Save(AppConfig config)
    {
        lock (Sync)
        {
            AppInfo.EnsureDirectories();
            config.LastModified = DateTimeOffset.Now;
            try
            {
                JsonStorage.Write(AppInfo.ConfigPath, config);
            }
            catch (Exception ex)
            {
                LogService.Error("保存配置失败", ex);
            }
        }
    }
}

/// <summary>临时文件夹记录的读取与保存（folders.json）。</summary>
public static class FolderStore
{
    private static readonly object Sync = new();

    public static List<TempFolder> Load(out bool corrupted)
    {
        corrupted = false;
        lock (Sync)
        {
            AppInfo.EnsureDirectories();

            if (!File.Exists(AppInfo.FoldersPath))
            {
                return new List<TempFolder>();
            }

            if (JsonStorage.TryRead<List<TempFolder>>(AppInfo.FoldersPath, out var list, out var error) || list is not null)
            {
                return list ?? new List<TempFolder>();
            }

            // 配置文件损坏：隔离，绝不猜测任何删除目标
            corrupted = true;
            var q = JsonStorage.Quarantine(AppInfo.FoldersPath);
            LogService.Error($"folders.json 损坏（{error}），已隔离为 {q ?? "（隔离失败）"}；本次不执行任何清理操作");
            return new List<TempFolder>();
        }
    }

    public static void Save(IEnumerable<TempFolder> folders)
    {
        lock (Sync)
        {
            AppInfo.EnsureDirectories();
            try
            {
                JsonStorage.Write(AppInfo.FoldersPath, folders.ToList());
            }
            catch (Exception ex)
            {
                LogService.Error("保存 folders.json 失败", ex);
            }
        }
    }
}

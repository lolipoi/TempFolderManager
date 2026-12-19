using Microsoft.Win32;
using TempFolderManager.Native;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace TempFolderManager.Services;

/// <summary>
/// Windows 原生 Toast 通知。
/// 未打包的普通 EXE 不能直接发送 Toast，必须先注册应用身份（AUMID）：
/// 1) 在开始菜单创建带 AppUserModelID 的快捷方式；
/// 2) 在 HKCU\Software\Classes\AppUserModelId 下登记显示名与图标。
/// 通知失败只记录日志，绝不影响清理与创建功能。
/// </summary>
public static class NotificationService
{
    private const string AumidRegistryPath = @"Software\Classes\AppUserModelId\" + AppInfo.AppUserModelId;

    private static bool _identityEnsured;
    private static readonly object Sync = new();

    /// <summary>注册通知所需的应用身份。可重复调用。</summary>
    public static bool EnsureIdentity(out string message)
    {
        lock (Sync)
        {
            message = string.Empty;
            var problems = new List<string>();

            try
            {
                // 1) 注册表登记 AUMID（显示名 + 图标）
                using (var key = Registry.CurrentUser.CreateSubKey(AumidRegistryPath))
                {
                    if (key is null)
                    {
                        problems.Add("无法写入 AUMID 注册表项");
                    }
                    else
                    {
                        key.SetValue("DisplayName", AppInfo.DisplayName, RegistryValueKind.String);
                        key.SetValue("IconUri", AppInfo.ExePath, RegistryValueKind.String);
                        key.SetValue("IconBackgroundColor", "0xFF2F6FEB", RegistryValueKind.String);
                        key.SetValue("ShowInSettings", 1, RegistryValueKind.DWord);
                    }
                }
            }
            catch (Exception ex)
            {
                problems.Add("注册表写入失败：" + ex.Message);
            }

            try
            {
                // 2) 开始菜单快捷方式（携带 AppUserModelID）
                if (!ShellLinkFactory.CreateShortcut(
                        AppInfo.StartMenuShortcutPath,
                        AppInfo.ExePath,
                        string.Empty,
                        AppInfo.DisplayName,
                        AppInfo.AppUserModelId,
                        out var err))
                {
                    problems.Add(string.IsNullOrEmpty(err) ? "创建开始菜单快捷方式失败" : err);
                }
            }
            catch (Exception ex)
            {
                problems.Add("创建快捷方式异常：" + ex.Message);
            }

            _identityEnsured = problems.Count == 0;
            message = _identityEnsured ? "通知身份已就绪" : string.Join("；", problems);

            if (!_identityEnsured)
            {
                LogService.Warn("通知身份注册不完整：" + message);
            }

            return _identityEnsured;
        }
    }

    public static bool IdentityRegistered
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(AumidRegistryPath);
                return key?.GetValue("DisplayName") is not null && File.Exists(AppInfo.StartMenuShortcutPath);
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>发送一条 Toast。失败返回 false 并写日志，不抛异常。</summary>
    public static bool Show(string title, string body)
    {
        try
        {
            if (!_identityEnsured && !IdentityRegistered)
            {
                EnsureIdentity(out _);
            }

            var xml = $"""
                        <toast activationType="protocol">
                          <visual>
                            <binding template="ToastGeneric">
                              <text>{Escape(title)}</text>
                              <text>{Escape(body)}</text>
                            </binding>
                          </visual>
                        </toast>
                        """;

            var doc = new XmlDocument();
            doc.LoadXml(xml);

            var toast = new ToastNotification(doc)
            {
                ExpirationTime = DateTimeOffset.Now.AddHours(6)
            };

            var notifier = ToastNotificationManager.CreateToastNotifier(AppInfo.AppUserModelId);
            notifier.Show(toast);
            LogService.Info($"已发送通知：{title} / {body}");
            return true;
        }
        catch (Exception ex)
        {
            LogService.Warn($"发送通知失败（已忽略）：{ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    public static void NotifyCreated(Models.TempFolder folder)
    {
        Show("临时文件夹创建成功",
            $"「{folder.Name}」到期时间：{folder.ExpiresAt:yyyy-MM-dd HH:mm}");
    }

    public static void NotifyCleanupResult(List<CleanupItemResult> items)
    {
        var ok = items.Where(i => i.Success).ToList();
        var bad = items.Where(i => !i.Success).ToList();

        foreach (var item in ok.Take(3))
        {
            Show("临时文件夹已清理", $"「{item.Folder.Name}」已移入回收站。");
        }

        if (ok.Count > 3)
        {
            Show("临时文件夹已清理", $"另有 {ok.Count - 3} 个到期文件夹已移入回收站。");
        }

        foreach (var item in bad.Take(3))
        {
            Show("临时文件夹清理失败", $"「{item.Folder.Name}」{Shorten(item.Message)}");
        }

        if (bad.Count > 3)
        {
            Show("临时文件夹清理失败", $"另有 {bad.Count - 3} 个文件夹清理失败，详见清理日志。");
        }
    }

    private static string Shorten(string text)
    {
        const int max = 120;
        return text.Length <= max ? text : text[..max] + "…";
    }

    private static string Escape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
            .Replace("\"", "&quot;").Replace("'", "&apos;");
}

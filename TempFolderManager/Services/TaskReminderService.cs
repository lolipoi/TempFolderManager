using TempFolderManager.Forms;
using TempFolderManager.Models;

namespace TempFolderManager.Services;

/// <summary>
/// 创建临时文件夹后检查自动清理计划任务是否已注册并开启；
/// 若未生效则提醒用户，可选择立即开启（确认）、不再提醒或取消。
/// </summary>
public static class TaskReminderService
{
    /// <summary>
    /// 是否需要提醒：用户没有选择「不再提醒」，且计划任务没有全部处于开启状态。
    /// </summary>
    public static bool ShouldRemind(AppConfig config, bool tasksActive)
        => !config.SuppressTaskReminder && !tasksActive;

    /// <summary>
    /// 创建成功后调用：检查两个计划任务是否都已注册且已启用。
    /// 未生效且未关闭提醒时弹出三选项对话框：
    ///   确认     → 立即安装并开启自动清理计划任务
    ///   不再提醒 → 写入配置，之后可在「自动清理设置」页面重新勾选恢复
    ///   取消     → 本次不处理，下次创建仍会检查并提醒
    /// </summary>
    public static void PromptAfterCreate(IWin32Window owner, AppConfig config)
    {
        try
        {
            if (config.SuppressTaskReminder)
            {
                return;
            }

            var status = ScheduledTaskService.GetStatus();
            if (!ShouldRemind(config, status.IsFullyActive))
            {
                return;
            }

            using var dlg = new TaskReminderDialog(status.Detail);
            dlg.ShowDialog(owner);

            switch (dlg.Choice)
            {
                case TaskReminderChoice.NeverRemind:
                    config.SuppressTaskReminder = true;
                    ConfigService.Save(config);
                    LogService.Info("创建后提醒：用户选择不再提醒计划任务未开启（可在自动清理设置页恢复）");
                    break;

                case TaskReminderChoice.Confirm:
                    var r = ScheduledTaskService.Install(config.CleanupIntervalHours);
                    if (r.Success)
                    {
                        LogService.Info("创建后提醒：用户确认开启自动清理，计划任务已安装并开启");
                    }
                    else
                    {
                        LogService.Warn("创建后提醒：用户确认开启自动清理，但计划任务安装失败：" + r.Message);
                    }

                    MessageBox.Show(owner,
                        r.Success ? "已安装并开启自动清理计划任务。\n" + r.Message : "计划任务安装失败：" + r.Message,
                        AppInfo.DisplayName,
                        MessageBoxButtons.OK,
                        r.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    break;

                default:
                    LogService.Info("创建后提醒：用户选择取消（本次不处理计划任务）");
                    break;
            }
        }
        catch (Exception ex)
        {
            LogService.Error("创建后检查计划任务并提醒失败", ex);
        }
    }
}

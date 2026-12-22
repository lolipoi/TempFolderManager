using TempFolderManager.Models;
using TempFolderManager.Services;
using TempFolderManager.UI;

namespace TempFolderManager.Forms;

/// <summary>自动清理、通知与外观的设置界面（右键菜单在左侧独立的「右键菜单」页管理）。</summary>
public sealed class SettingsForm : UserControl
{
    private readonly AppConfig _config;

    private NumericUpDown _interval = null!;
    private CheckBox _remindTask = null!;
    private CheckBox _notifyCreate = null!;
    private CheckBox _notifyCleanup = null!;
    private CheckBox _darkTheme = null!;
    private Label _taskStatus = null!;
    private Label _identityStatus = null!;
    private Label _message = null!;

    /// <summary>需要随窗口宽度自动换行的文字标签。</summary>
    private readonly List<Label> _wrapLabels = new();

    public event Action? ThemeChanged;

    /// <summary>任务 / 右键菜单 / 通知身份状态发生变化时触发，主窗口据此刷新底部状态栏。</summary>
    public event Action? StatusChanged;

    public SettingsForm()
    {
        _config = ConfigService.Load();
        InitializeComponent();
        RefreshStatus();
        ApplyWrapWidth();
    }

    private void InitializeComponent()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        Padding = new Padding(18, 14, 18, 14);
        AutoScroll = true;

        // 注意：内容区必须用 Dock=Top + AutoSize，而不是 Dock=Fill。
        // Fill 会把内容区永远拉伸到容器大小、永远不产生溢出，AutoScroll 因此永远不出现滚动条，
        // 超出部分直接被裁掉。Top + AutoSize 让高度由内容决定，超出时滚动条才会生效。
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        Controls.Add(root);

        // 内容区宽度变化时同步给各段文字，避免固定宽度导致横向滚动条
        Resize += (_, _) => ApplyWrapWidth();

        root.Controls.Add(new Label
        {
            Text = "自动清理、通知与外观设置",
            Font = Theme.TitleFont,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 12)
        });

        // 操作结果提示放在页面顶部：设置页较长，若放在页面最底部，点上方按钮后提示落在
        // 可视区之外，看起来就像「点了没反应」。
        _message = MakeWrapLabel(string.Empty, muted: true);
        _message.Margin = new Padding(2, 0, 0, 10);
        root.Controls.Add(_message);

        // ---- 自动清理 ----
        // 卡片用自增高的 TableLayoutPanel：Panel + Dock=Top 子控件在 AutoSize 下会塌成 0 高
        var c1 = Theme.MakeCardLayout();
        var card1 = c1;

        c1.Controls.Add(Theme.MakeLabel("自动清理（Windows 任务计划程序）", bold: true));

        // 自动清理不再有独立的「启用」复选框：是否生效完全由 Windows 计划任务的真实状态决定，
        // 用下方「保存并安装计划任务 / 卸载计划任务」按钮操作，任务状态直接显示在卡片底部。
        // 原复选框只是配置镜像，勾选了却没安装任务时反而误导，v1.0.6 移除。
        c1.Controls.Add(MakeWrapLabel("到期文件夹自动移入回收站（可随时从回收站还原）", muted: true));

        // 「登录后立即检查一次」不再是独立开关：安装计划任务即包含登录后检查 + 按间隔循环，
        // 避免两个复选框描述同一件事、还可以出现「启用清理但不登录检查」的别扭组合。
        var intervalRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 2, 0, 4)
        };
        intervalRow.Controls.Add(Theme.MakeLabel("登录 Windows 后立即检查一次，之后每", muted: true));
        _interval = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 24,
            Value = Math.Clamp(_config.CleanupIntervalHours, 1, 24),
            Width = 70,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.BaseFont,
            Margin = new Padding(6, 0, 6, 0)
        };
        intervalRow.Controls.Add(_interval);
        intervalRow.Controls.Add(Theme.MakeLabel("小时检查一次", muted: true));
        c1.Controls.Add(intervalRow);

        // 创建后检查计划任务并提醒：点击过提醒框的「不再提醒」后，勾选此处即可恢复
        _remindTask = MakeCheck("创建临时文件夹后，若计划任务未开启则提醒");
        _remindTask.Margin = new Padding(0, 6, 0, 2);
        _remindTask.Checked = !_config.SuppressTaskReminder;
        _remindTask.CheckedChanged += (_, _) => OnRemindTaskChanged();
        c1.Controls.Add(_remindTask);

        var btnRow1 = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 8, 0, 6)
        };
        var applyBtn = Theme.MakeButton("保存并安装计划任务", primary: true);
        applyBtn.Width = 168;
        applyBtn.Click += (_, _) => SaveAndInstallTasks();
        btnRow1.Controls.Add(applyBtn);

        var removeBtn = Theme.MakeButton("卸载计划任务", danger: true);
        removeBtn.Width = 128;
        removeBtn.Click += (_, _) => UninstallTasks();
        btnRow1.Controls.Add(removeBtn);

        var runNowBtn = Theme.MakeButton("立即执行一次清理");
        runNowBtn.Width = 156;
        runNowBtn.Click += (_, _) => RunNow();
        btnRow1.Controls.Add(runNowBtn);
        c1.Controls.Add(btnRow1);

        _taskStatus = MakeWrapLabel(string.Empty, muted: true);
        _taskStatus.Margin = new Padding(0, 2, 0, 0);
        c1.Controls.Add(_taskStatus);

        c1.Controls.Add(MakeWrapLabel(
            "自动清理是否生效以上方任务状态为准：点击「保存并安装计划任务」启用并安装，点「卸载计划任务」关闭。" +
            "清理由计划任务独立执行，主程序无需保持运行；任务以当前用户身份运行，不需要管理员权限。",
            muted: true));
        root.Controls.Add(card1);

        // ---- 通知 ----
        // 卡片用自增高的 TableLayoutPanel：Panel + Dock=Top 子控件在 AutoSize 下会塌成 0 高
        var c2 = Theme.MakeCardLayout();
        var card2 = c2;

        c2.Controls.Add(Theme.MakeLabel("Windows 通知", bold: true));
        _notifyCreate = MakeCheck("创建成功时发送通知");
        _notifyCreate.Checked = _config.NotifyOnCreate;
        c2.Controls.Add(_notifyCreate);

        _notifyCleanup = MakeCheck("清理成功 / 失败时发送通知（后台清理同样生效）");
        _notifyCleanup.Checked = _config.NotifyOnCleanup;
        c2.Controls.Add(_notifyCleanup);

        var identityBtn = Theme.MakeButton("修复通知身份");
        identityBtn.Width = 120;
        identityBtn.Margin = new Padding(0, 8, 0, 0);
        identityBtn.Click += (_, _) =>
        {
            var ok = NotificationService.EnsureIdentity(out var msg);
            SetMessage(ok ? "通知身份已注册" : "通知身份注册不完整：" + msg, !ok);
            RefreshStatus();
        };
        c2.Controls.Add(identityBtn);

        _identityStatus = MakeWrapLabel(string.Empty, muted: true);
        _identityStatus.Margin = new Padding(0, 2, 0, 0);
        c2.Controls.Add(_identityStatus);
        root.Controls.Add(card2);

        // ---- 外观 ----
        // 卡片用自增高的 TableLayoutPanel：Panel + Dock=Top 子控件在 AutoSize 下会塌成 0 高
        var c4 = Theme.MakeCardLayout();
        var card4 = c4;
        c4.Controls.Add(Theme.MakeLabel("外观", bold: true));
        _darkTheme = MakeCheck("使用深色主题（重启程序后完全生效）");
        _darkTheme.Checked = _config.DarkTheme;
        _darkTheme.CheckedChanged += (_, _) =>
        {
            _config.DarkTheme = _darkTheme.Checked;
            ConfigService.Save(_config);
            ThemeChanged?.Invoke();
        };
        c4.Controls.Add(_darkTheme);
        root.Controls.Add(card4);
    }

    // ---- 供自检 / 布局测试读取的只读入口 ----
    internal CheckBox RemindTaskCheckBox => _remindTask;
    internal Label MessageLabel => _message;

    /// <summary>创建会自动换行、宽度随容器自适应的文字标签。</summary>
    private Label MakeWrapLabel(string text, bool muted = false, bool warning = false)
    {
        var l = new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = warning ? Theme.Warning : (muted ? Theme.TextMuted : Theme.Text),
            Font = Theme.SmallFont,
            Margin = new Padding(0, 6, 0, 0)
        };
        _wrapLabels.Add(l);
        return l;
    }

    /// <summary>按当前内容区宽度设置所有换行标签的最大宽度，避免出现横向滚动条。</summary>
    private void ApplyWrapWidth()
    {
        var w = Math.Max(240, ClientSize.Width - Padding.Horizontal - 40);
        foreach (var l in _wrapLabels)
        {
            l.MaximumSize = new Size(w, 0);
        }

        if (_message is not null)
        {
            _message.MaximumSize = new Size(w, 0);
        }
    }

    private CheckBox MakeCheck(string text)
    {
        return new CheckBox
        {
            Text = text,
            AutoSize = true,
            ForeColor = Theme.Text,
            Font = Theme.BaseFont,
            Margin = new Padding(0, 4, 0, 2)
        };
    }

    private void RefreshStatus()
    {
        ScheduledTaskService.IsInstalled(out var taskDetail);
        _taskStatus.Text = taskDetail;

        _identityStatus.Text = NotificationService.IdentityRegistered
            ? "通知身份：已注册"
            : "通知身份：未注册";

        StatusChanged?.Invoke();
    }

    internal void SetMessage(string text, bool error)
    {
        _message.Text = text;
        _message.ForeColor = error ? Theme.Danger : Theme.Success;
    }

    private void OnRemindTaskChanged()
    {
        _config.SuppressTaskReminder = !_remindTask.Checked;
        ConfigService.Save(_config);
        SetMessage(_remindTask.Checked
            ? "已恢复提醒：创建临时文件夹后会检查计划任务状态"
            : "已关闭提醒：创建临时文件夹后不再提示（重新勾选即可恢复）", false);
    }

    private void SaveAndInstallTasks()
    {
        // 这个按钮的语义就是「启用并安装计划任务」：
        // 点击它始终启用并安装两个计划任务；需要关闭自动清理时使用旁边的「卸载计划任务」。
        _config.CleanupIntervalHours = (int)_interval.Value;
        _config.SuppressTaskReminder = !_remindTask.Checked;
        _config.NotifyOnCreate = _notifyCreate.Checked;
        _config.NotifyOnCleanup = _notifyCleanup.Checked;
        _config.DarkTheme = _darkTheme.Checked;
        ConfigService.Save(_config);

        // 先显示「正在处理」，避免 schtasks 执行期间界面看起来毫无反应
        SetMessage("正在保存并安装计划任务…", false);
        _message.Update();

        TaskOperationResult r;
        try
        {
            r = ScheduledTaskService.Install(_config.CleanupIntervalHours);
        }
        catch (Exception ex)
        {
            LogService.Error("安装计划任务异常", ex);
            r = new TaskOperationResult { Success = false, Message = "安装计划任务异常：" + ex.Message };
        }

        var extra = r.RequiresAdmin ? "（部分操作可能需要管理员权限）" : string.Empty;
        SetMessage((r.Success ? "设置已保存。" : "设置已保存，但计划任务安装失败：") + r.Message + extra, !r.Success);
        RefreshStatus();
    }

    private void UninstallTasks()
    {
        SetMessage("正在卸载计划任务…", false);
        _message.Update();

        TaskOperationResult r;
        try
        {
            r = ScheduledTaskService.Uninstall();
        }
        catch (Exception ex)
        {
            LogService.Error("卸载计划任务异常", ex);
            r = new TaskOperationResult { Success = false, Message = "卸载计划任务异常：" + ex.Message };
        }

        ConfigService.Save(_config);
        SetMessage(r.Message, !r.Success);
        RefreshStatus();
    }

    private void RunNow()
    {
        // 立即执行前先把界面上的选项落盘，避免用到旧的 _config 值
        _config.CleanupIntervalHours = (int)_interval.Value;
        _config.SuppressTaskReminder = !_remindTask.Checked;
        _config.NotifyOnCreate = _notifyCreate.Checked;
        _config.NotifyOnCleanup = _notifyCleanup.Checked;
        _config.DarkTheme = _darkTheme.Checked;
        ConfigService.Save(_config);

        SetMessage("正在执行清理检查…", false);
        _message.Update();
        try
        {
            var report = CleanupService.Run(sendNotifications: _notifyCleanup.Checked);
            var text = report.AbortedDueToCorruption
                ? "配置文件损坏，已中止清理，未删除任何文件。"
                : $"检查 {report.Checked} 条，移入回收站 {report.Recycled} 个，失败 {report.Failed} 个，跳过 {report.Skipped} 个。";
            SetMessage(text, report.Failed > 0 || report.AbortedDueToCorruption);
        }
        catch (Exception ex)
        {
            LogService.Error("立即清理异常", ex);
            SetMessage("清理异常：" + ex.Message, true);
        }
    }
}

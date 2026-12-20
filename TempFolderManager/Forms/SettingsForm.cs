using TempFolderManager.Models;
using TempFolderManager.Services;
using TempFolderManager.UI;

namespace TempFolderManager.Forms;

/// <summary>自动清理、通知与右键菜单的设置界面。</summary>
public sealed class SettingsForm : UserControl
{
    private readonly AppConfig _config;

    private CheckBox _autoCleanup = null!;
    private NumericUpDown _interval = null!;
    private CheckBox _onLogon = null!;
    private CheckBox _notifyCreate = null!;
    private CheckBox _notifyCleanup = null!;
    private CheckBox _darkTheme = null!;
    private Label _taskStatus = null!;
    private Label _menuStatus = null!;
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
            Text = "自动清理与集成设置",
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

        _autoCleanup = MakeCheck("启用自动清理：到期文件夹自动移入回收站");
        _autoCleanup.Checked = _config.AutoCleanupEnabled;
        c1.Controls.Add(_autoCleanup);

        var intervalRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 6, 0, 4)
        };
        intervalRow.Controls.Add(Theme.MakeLabel("检查间隔：每", muted: true));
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
        intervalRow.Controls.Add(Theme.MakeLabel("小时执行一次", muted: true));
        c1.Controls.Add(intervalRow);

        _onLogon = MakeCheck("登录 Windows 后也立即检查一次");
        _onLogon.Checked = _config.RunOnLogon;
        c1.Controls.Add(_onLogon);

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
        runNowBtn.Width = 138;
        runNowBtn.Click += (_, _) => RunNow();
        btnRow1.Controls.Add(runNowBtn);
        c1.Controls.Add(btnRow1);

        _taskStatus = MakeWrapLabel(string.Empty, muted: true);
        _taskStatus.Margin = new Padding(0, 2, 0, 0);
        c1.Controls.Add(_taskStatus);

        c1.Controls.Add(MakeWrapLabel(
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
        root.Controls.Add(card2);

        // ---- 右键菜单 ----
        // 卡片用自增高的 TableLayoutPanel：Panel + Dock=Top 子控件在 AutoSize 下会塌成 0 高
        var c3 = Theme.MakeCardLayout();
        var card3 = c3;

        c3.Controls.Add(Theme.MakeLabel("右键菜单集成", bold: true));
        c3.Controls.Add(MakeWrapLabel(
            "注册位置：桌面空白处、文件夹窗口背景、文件夹本身。全部写入当前用户注册表，不需要管理员权限。",
            muted: true));

        var btnRow3 = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 8, 0, 6)
        };
        var installMenu = Theme.MakeButton("安装右键菜单", primary: true);
        installMenu.Width = 128;
        installMenu.Click += (_, _) =>
        {
            var r = ContextMenuService.Install();
            SetMessage(r.Message, !r.Success);
            RefreshStatus();
        };
        btnRow3.Controls.Add(installMenu);

        var uninstallMenu = Theme.MakeButton("卸载右键菜单", danger: true);
        uninstallMenu.Width = 128;
        uninstallMenu.Click += (_, _) =>
        {
            var r = ContextMenuService.Uninstall();
            SetMessage(r.Message, !r.Success);
            RefreshStatus();
        };
        btnRow3.Controls.Add(uninstallMenu);
        c3.Controls.Add(btnRow3);

        _menuStatus = MakeWrapLabel(string.Empty, muted: true);
        _menuStatus.Margin = new Padding(0, 2, 0, 0);
        c3.Controls.Add(_menuStatus);

        c3.Controls.Add(MakeWrapLabel(
            "说明：Windows 11 的新式右键菜单只显示实现了 IExplorerCommand 的 Shell 扩展，" +
            "传统注册表菜单项会出现在「显示更多选项」中，这是系统行为限制。",
            warning: true));
        root.Controls.Add(card3);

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
    internal CheckBox AutoCleanupCheckBox => _autoCleanup;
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

        ContextMenuService.IsInstalled(out var menuDetail);
        var identity = NotificationService.IdentityRegistered ? "通知身份已注册" : "通知身份未注册";
        _menuStatus.Text = $"右键菜单：{menuDetail}；{identity}";

        StatusChanged?.Invoke();
    }

    internal void SetMessage(string text, bool error)
    {
        _message.Text = text;
        _message.ForeColor = error ? Theme.Danger : Theme.Success;
    }

    private void SaveAndInstallTasks()
    {
        // 这个按钮的语义就是「保存并安装计划任务」：
        // 无论「启用自动清理」之前是否勾选，点击它都应当启用并安装任务，
        // 绝不能因为复选框默认未勾选就反过来把已有任务卸载掉。
        // 需要关闭自动清理时使用旁边的「卸载计划任务」。
        _autoCleanup.Checked = true;
        _config.AutoCleanupEnabled = true;
        _config.CleanupIntervalHours = (int)_interval.Value;
        _config.RunOnLogon = _onLogon.Checked;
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
            r = ScheduledTaskService.Install(_config.CleanupIntervalHours, _config.RunOnLogon);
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

        _config.AutoCleanupEnabled = false;
        _autoCleanup.Checked = false;
        ConfigService.Save(_config);
        SetMessage(r.Message, !r.Success);
        RefreshStatus();
    }

    private void RunNow()
    {
        // 立即执行前先把界面上的选项落盘，避免用到旧的 _config 值
        _config.CleanupIntervalHours = (int)_interval.Value;
        _config.RunOnLogon = _onLogon.Checked;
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

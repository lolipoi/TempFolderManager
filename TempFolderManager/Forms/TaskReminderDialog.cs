using TempFolderManager.Services;
using TempFolderManager.UI;

namespace TempFolderManager.Forms;

/// <summary>创建后提醒对话框的三个选择。</summary>
public enum TaskReminderChoice
{
    /// <summary>取消：本次不处理，下次创建仍会提醒。</summary>
    Cancel,

    /// <summary>确认：立即安装并开启自动清理计划任务。</summary>
    Confirm,

    /// <summary>不再提醒：写入配置，可在自动清理设置页恢复。</summary>
    NeverRemind
}

/// <summary>
/// 创建临时文件夹后，若自动清理计划任务未注册或已被禁用，弹出本对话框。
/// 提供三个选择：不再提醒 / 确认（立即安装并开启计划任务）/ 取消。
/// </summary>
public sealed class TaskReminderDialog : Form
{
    private const int ContentWidth = 452;

    private readonly Button _confirmButton;
    private readonly Button _neverButton;
    private readonly Button _cancelButton;

    public TaskReminderChoice Choice { get; private set; } = TaskReminderChoice.Cancel;

    internal Button ConfirmButton => _confirmButton;
    internal Button NeverRemindButton => _neverButton;
    internal Button CancelChoiceButton => _cancelButton;

    public TaskReminderDialog(string taskStatusDetail)
    {
        Text = "自动清理计划任务未生效";
        Icon = IconService.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(500, 304);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(22, 18, 22, 16),
            ColumnCount = 1,
            RowCount = 5
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (var i = 0; i < 5; i++)
        {
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        Controls.Add(root);

        var title = new Label
        {
            Text = "自动清理计划任务未生效",
            Font = Theme.TitleFont,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10)
        };
        root.Controls.Add(title, 0, 0);

        var body = new Label
        {
            Text = "临时文件夹到期后，需要由自动清理计划任务移入回收站。\r\n" +
                   "检测到计划任务未开启，到期后不会自动移入回收站。",
            ForeColor = Theme.Text,
            Font = Theme.BaseFont,
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            Margin = new Padding(0, 0, 0, 8)
        };
        root.Controls.Add(body, 0, 1);

        var detail = new Label
        {
            Text = taskStatusDetail,
            ForeColor = Theme.Warning,
            Font = Theme.BoldFont,
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            Margin = new Padding(0, 0, 0, 10)
        };
        root.Controls.Add(detail, 0, 2);

        var hint = new Label
        {
            Text = "点击「确认」将立即安装并开启自动清理；点击「不再提醒」后，" +
                   "可在「自动清理设置」页面重新勾选恢复提醒。",
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            Margin = new Padding(0, 0, 0, 12)
        };
        root.Controls.Add(hint, 0, 3);

        var btnRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 4, 0, 0)
        };

        _confirmButton = Theme.MakeButton("确认", primary: true);
        _confirmButton.Width = 92;
        _confirmButton.Click += (_, _) =>
        {
            Choice = TaskReminderChoice.Confirm;
            DialogResult = DialogResult.OK;
            Close();
        };
        btnRow.Controls.Add(_confirmButton);

        _cancelButton = Theme.MakeButton("取消");
        _cancelButton.Width = 92;
        _cancelButton.Click += (_, _) =>
        {
            Choice = TaskReminderChoice.Cancel;
            DialogResult = DialogResult.Cancel;
            Close();
        };
        btnRow.Controls.Add(_cancelButton);

        _neverButton = Theme.MakeButton("不再提醒");
        _neverButton.Width = 104;
        _neverButton.Click += (_, _) =>
        {
            Choice = TaskReminderChoice.NeverRemind;
            DialogResult = DialogResult.Ignore;
            Close();
        };
        btnRow.Controls.Add(_neverButton);

        root.Controls.Add(btnRow, 0, 4);

        Theme.Apply(this);
        AcceptButton = _confirmButton;
        CancelButton = _cancelButton;
    }
}

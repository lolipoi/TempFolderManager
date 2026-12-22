using TempFolderManager.Models;
using TempFolderManager.Services;
using TempFolderManager.UI;

namespace TempFolderManager.Forms;

/// <summary>
/// 创建临时文件夹的小窗口（通过右键菜单调用）。
/// 尺寸紧凑，支持预设名称、快捷有效期与自定义到期时间。
/// </summary>
public sealed class CreateFolderForm : Form
{
    private readonly string _parentDirectory;
    private readonly AppConfig _config;

    private TextBox _parentBox = null!;
    private ComboBox _nameCombo = null!;
    private RadioButton _r1 = null!;
    private RadioButton _r3 = null!;
    private RadioButton _r7 = null!;
    private RadioButton _r15 = null!;
    private RadioButton _r30 = null!;
    private RadioButton _rCustomDays = null!;
    private RadioButton _rCustomDate = null!;
    private NumericUpDown _daysNumeric = null!;
    private DateTimePicker _datePicker = null!;
    private Label _expiryLabel = null!;
    private Label _statusLabel = null!;
    private Button _createButton = null!;

    public TempFolderManager.Models.TempFolder? CreatedFolder { get; private set; }

    /// <summary>仅供布局 / 回归自检读取「自定义日期时间」选择器的当前默认值。</summary>
    internal DateTime CustomExpiryValue => _datePicker.Value;

    public CreateFolderForm(string? parentDirectory)
    {
        _config = ConfigService.Load();
        Theme.Dark = _config.DarkTheme;

        _parentDirectory = string.IsNullOrWhiteSpace(parentDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : parentDirectory!;

        InitializeComponent();
        Theme.Apply(this);
        UpdateExpiryPreview();
    }

    private void InitializeComponent()
    {
        Text = "新建临时文件夹";
        Icon = IconService.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        ClientSize = new Size(460, 500);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20, 16, 20, 16),
            ColumnCount = 1,
            AutoSize = true
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        // 标题
        var title = new Label
        {
            Text = "新建临时文件夹",
            Font = Theme.TitleFont,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 12)
        };
        root.Controls.Add(title);

        // 位置
        root.Controls.Add(Theme.MakeLabel("位置", muted: true));
        _parentBox = Theme.MakeTextBox(400);
        _parentBox.Text = _parentDirectory;
        _parentBox.ReadOnly = true;
        _parentBox.Margin = new Padding(0, 0, 0, 12);
        root.Controls.Add(_parentBox);

        // 名称
        root.Controls.Add(Theme.MakeLabel("文件夹名称", muted: true));
        var nameRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 4)
        };
        _nameCombo = Theme.MakeComboBox(300);
        _nameCombo.Items.AddRange(_config.Presets.Cast<object>().ToArray());
        _nameCombo.Text = _config.Presets.FirstOrDefault() ?? "临时资料";
        _nameCombo.Margin = new Padding(0, 0, 8, 0);
        nameRow.Controls.Add(_nameCombo);

        var managePresetBtn = Theme.MakeButton("管理预设");
        managePresetBtn.Width = 92;
        managePresetBtn.Click += (_, _) => OpenPresetManager();
        nameRow.Controls.Add(managePresetBtn);
        root.Controls.Add(nameRow);

        root.Controls.Add(new Label
        {
            Text = "可直接输入新名称；预设名称可在「管理预设」中增删改。\r\n若同名文件夹已存在，会自动在名称后加日期编号（如 临时资料261220）。",
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            AutoSize = true,
            MaximumSize = new Size(410, 0),
            Margin = new Padding(0, 0, 0, 10)
        });

        // 有效期
        root.Controls.Add(Theme.MakeLabel("有效期", muted: true));
        var daysFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Width = 410,
            Margin = new Padding(0, 0, 0, 4)
        };

        _r1 = MakeRadio("1 天", daysFlow);
        _r3 = MakeRadio("3 天", daysFlow);
        _r7 = MakeRadio("7 天", daysFlow);
        _r15 = MakeRadio("15 天", daysFlow);
        _r30 = MakeRadio("30 天", daysFlow);
        _rCustomDays = MakeRadio("自定义天数", daysFlow);
        _rCustomDate = MakeRadio("自定义日期时间", daysFlow);
        root.Controls.Add(daysFlow);

        var customRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 8)
        };
        _daysNumeric = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 3650,
            Value = 7,
            Width = 90,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.BaseFont,
            Margin = new Padding(0, 0, 8, 0)
        };
        _daysNumeric.ValueChanged += (_, _) => UpdateExpiryPreview();
        customRow.Controls.Add(_daysNumeric);
        customRow.Controls.Add(Theme.MakeLabel("天", muted: true));

        _datePicker = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd HH:mm",
            Width = 180,
            Font = Theme.BaseFont,
            Margin = new Padding(16, 0, 0, 0),
            Value = DefaultCustomDate()
        };
        _datePicker.ValueChanged += (_, _) => UpdateExpiryPreview();
        customRow.Controls.Add(_datePicker);
        root.Controls.Add(customRow);

        // 选中「自定义日期时间」时，若默认值已落在过去（窗口开了很久），重置为约 1 小时后
        _rCustomDate.CheckedChanged += (_, _) =>
        {
            if (_rCustomDate.Checked && _datePicker.Value <= DateTime.Now.AddMinutes(1))
            {
                _datePicker.Value = DefaultCustomDate();
            }
        };

        // 预计到期
        _expiryLabel = new Label
        {
            AutoSize = true,
            ForeColor = Theme.Accent,
            Font = Theme.BoldFont,
            Margin = new Padding(0, 0, 0, 12)
        };
        root.Controls.Add(_expiryLabel);

        // 状态
        _statusLabel = new Label
        {
            AutoSize = true,
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            MaximumSize = new Size(410, 0),
            Margin = new Padding(0, 0, 0, 12)
        };
        root.Controls.Add(_statusLabel);

        // 按钮
        var btnRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Bottom,
            Margin = new Padding(0, 8, 0, 0)
        };
        _createButton = Theme.MakeButton("创建", primary: true);
        _createButton.Width = 96;
        _createButton.Click += (_, _) => DoCreate();
        btnRow.Controls.Add(_createButton);

        var cancelBtn = Theme.MakeButton("取消");
        cancelBtn.Width = 80;
        cancelBtn.Click += (_, _) => Close();
        btnRow.Controls.Add(cancelBtn);

        root.Controls.Add(btnRow);

        // 默认有效期
        SelectDefaultValidity();

        AcceptButton = _createButton;
        CancelButton = cancelBtn;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                Close();
            }
        };
    }

    private RadioButton MakeRadio(string text, FlowLayoutPanel parent)
    {
        var r = new RadioButton
        {
            Text = text,
            AutoSize = true,
            ForeColor = Theme.Text,
            Font = Theme.BaseFont,
            Margin = new Padding(0, 2, 14, 4)
        };
        r.CheckedChanged += (_, _) => UpdateExpiryPreview();
        parent.Controls.Add(r);
        return r;
    }

    private void SelectDefaultValidity()
    {
        switch (_config.DefaultValidDays)
        {
            case 1: _r1.Checked = true; break;
            case 3: _r3.Checked = true; break;
            case 15: _r15.Checked = true; break;
            case 30: _r30.Checked = true; break;
            default:
                if (_config.DefaultValidDays == 7)
                {
                    _r7.Checked = true;
                }
                else
                {
                    _rCustomDays.Checked = true;
                    _daysNumeric.Value = Math.Clamp(_config.DefaultValidDays, 1, 3650);
                }

                break;
        }
    }

    private void OpenPresetManager()
    {
        using var dlg = new PresetManagerForm();
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _config.Presets = dlg.ResultPresets;
            _nameCombo.Items.Clear();
            _nameCombo.Items.AddRange(_config.Presets.Cast<object>().ToArray());
            if (_config.Presets.Count > 0 && string.IsNullOrWhiteSpace(_nameCombo.Text))
            {
                _nameCombo.Text = _config.Presets[0];
            }
        }
    }

    /// <summary>
    /// 「自定义日期时间」的初始值：约 1 小时后（向上取整到 5 分钟）。
    /// 不能沿用「今天 + 7 天」：它与「7 天」预设重复，用户只改时间没改日期时会误得一周后的到期时间。
    /// </summary>
    private static DateTime DefaultCustomDate()
    {
        var t = DateTime.Now.AddHours(1);
        t = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
        return t.AddMinutes((5 - t.Minute % 5) % 5);
    }

    private DateTimeOffset ComputeExpiry()
    {
        var now = DateTimeOffset.Now;
        if (_r1.Checked) return now.AddDays(1);
        if (_r3.Checked) return now.AddDays(3);
        if (_r7.Checked) return now.AddDays(7);
        if (_r15.Checked) return now.AddDays(15);
        if (_r30.Checked) return now.AddDays(30);
        if (_rCustomDays.Checked) return now.AddDays((double)_daysNumeric.Value);
        var local = DateTime.SpecifyKind(_datePicker.Value, DateTimeKind.Local);
        return new DateTimeOffset(local);
    }

    private void UpdateExpiryPreview()
    {
        _daysNumeric.Enabled = _rCustomDays.Checked;
        _datePicker.Enabled = _rCustomDate.Checked;

        var expiry = ComputeExpiry();
        _expiryLabel.Text = expiry > DateTimeOffset.Now
            ? $"预计到期时间：{expiry:yyyy-MM-dd HH:mm}（{DescribeRemaining(expiry)}）"
            : "到期时间必须晚于当前时间";
        _expiryLabel.ForeColor = expiry > DateTimeOffset.Now ? Theme.Accent : Theme.Danger;
    }

    private static string DescribeRemaining(DateTimeOffset expiry)
    {
        var span = expiry - DateTimeOffset.Now;
        if (span.TotalDays >= 1)
        {
            var days = (int)span.TotalDays;
            return span.Hours == 0 ? $"约 {days} 天后" : $"约 {days} 天 {span.Hours} 小时后";
        }

        if (span.TotalHours >= 1)
        {
            return $"约 {(int)span.TotalHours} 小时后";
        }

        return $"约 {Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))} 分钟后";
    }

    private void DoCreate()
    {
        _statusLabel.Text = string.Empty;
        _statusLabel.ForeColor = Theme.TextMuted;

        var name = _nameCombo.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            SetStatus("请输入文件夹名称", true);
            return;
        }

        var expiry = ComputeExpiry();
        if (expiry <= DateTimeOffset.Now.AddMinutes(1))
        {
            SetStatus("到期时间必须晚于当前时间", true);
            return;
        }

        _createButton.Enabled = false;
        try
        {
            var result = FolderService.Create(_parentDirectory, name, expiry);
            if (!result.Success || result.Folder is null)
            {
                SetStatus(result.Message, true);
                return;
            }

            CreatedFolder = result.Folder;

            _config.LastParentDirectory = _parentDirectory;
            ConfigService.Save(_config);

            if (_config.NotifyOnCreate)
            {
                try
                {
                    NotificationService.NotifyCreated(result.Folder);
                }
                catch
                {
                    // 通知失败不影响创建
                }
            }

            // 创建成功后检查自动清理计划任务是否已注册并开启；未生效时弹窗（确认/不再提醒/取消）
            TaskReminderService.PromptAfterCreate(this, _config);

            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            _createButton.Enabled = true;
        }
    }

    private void SetStatus(string message, bool error)
    {
        _statusLabel.Text = message;
        _statusLabel.ForeColor = error ? Theme.Danger : Theme.TextMuted;
    }
}

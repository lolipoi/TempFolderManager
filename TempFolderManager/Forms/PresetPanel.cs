using TempFolderManager.Models;
using TempFolderManager.Services;
using TempFolderManager.UI;

namespace TempFolderManager.Forms;

/// <summary>预设名称管理面板（可嵌入主窗口，也可由对话框承载）。</summary>
public sealed class PresetPanel : UserControl
{
    private ListBox _list = null!;
    private TextBox _input = null!;
    private Label _status = null!;
    private AppConfig _config;

    public List<string> ResultPresets { get; private set; } = new();

    public event Action? Saved;

    public PresetPanel()
    {
        _config = ConfigService.Load();
        ResultPresets = new List<string>(_config.Presets);
        InitializeComponent();
        RefreshList();
    }

    private void InitializeComponent()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        Padding = new Padding(18, 14, 18, 14);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        root.Controls.Add(new Label
        {
            Text = "预设名称管理",
            Font = Theme.TitleFont,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10)
        }, 0, 0);

        var listHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            Padding = new Padding(1),
            Margin = new Padding(0, 0, 0, 10)
        };
        listHost.Paint += (_, e) => Theme.DrawRoundedBorder(e.Graphics,
            new Rectangle(0, 0, listHost.Width - 1, listHost.Height - 1), Theme.Border);

        _list = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = Theme.BaseFont,
            ItemHeight = 26,
            IntegralHeight = false
        };
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_list.SelectedItem is string s)
            {
                _input.Text = s;
            }
        };
        listHost.Controls.Add(_list);
        root.Controls.Add(listHost, 0, 1);

        var inputRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 8)
        };
        _input = Theme.MakeTextBox(240);
        _input.Margin = new Padding(0, 0, 8, 0);
        inputRow.Controls.Add(_input);

        var addBtn = Theme.MakeButton("添加", primary: true);
        addBtn.Width = 70;
        addBtn.Click += (_, _) => AddPreset();
        inputRow.Controls.Add(addBtn);

        var updateBtn = Theme.MakeButton("修改");
        updateBtn.Width = 70;
        updateBtn.Click += (_, _) => UpdatePreset();
        inputRow.Controls.Add(updateBtn);

        var delBtn = Theme.MakeButton("删除", danger: true);
        delBtn.Width = 70;
        delBtn.Click += (_, _) => DeletePreset();
        inputRow.Controls.Add(delBtn);

        var resetBtn = Theme.MakeButton("恢复默认");
        resetBtn.Width = 96;
        resetBtn.Click += (_, _) =>
        {
            ResultPresets = AppConfig.DefaultPresets();
            RefreshList();
            SetStatus("已恢复默认预设，点击「保存」后生效", false);
        };
        inputRow.Controls.Add(resetBtn);
        root.Controls.Add(inputRow, 0, 2);

        _status = new Label
        {
            AutoSize = true,
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            MaximumSize = new Size(720, 0),
            Margin = new Padding(0, 0, 0, 8)
        };
        root.Controls.Add(_status, 0, 3);

        var bottom = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        var saveBtn = Theme.MakeButton("保存", primary: true);
        saveBtn.Width = 88;
        saveBtn.Click += (_, _) => Save();
        bottom.Controls.Add(saveBtn);
        root.Controls.Add(bottom, 0, 4);
    }

    private void RefreshList()
    {
        _list.Items.Clear();
        foreach (var p in ResultPresets)
        {
            _list.Items.Add(p);
        }
    }

    private void SetStatus(string message, bool error)
    {
        _status.Text = message;
        _status.ForeColor = error ? Theme.Danger : Theme.TextMuted;
    }

    private static bool ValidateName(string name, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            error = "请输入名称";
            return false;
        }

        if (name.Length > 80)
        {
            error = "名称过长（最多 80 个字符）";
            return false;
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            error = "名称包含非法字符";
            return false;
        }

        return true;
    }

    private void AddPreset()
    {
        var name = _input.Text.Trim();
        if (!ValidateName(name, out var err))
        {
            SetStatus(err, true);
            return;
        }

        if (ResultPresets.Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus("已存在同名预设", true);
            return;
        }

        ResultPresets.Add(name);
        RefreshList();
        _input.Clear();
        SetStatus($"已添加「{name}」，点击「保存」后生效", false);
    }

    private void UpdatePreset()
    {
        if (_list.SelectedIndex < 0)
        {
            SetStatus("请先选择要修改的预设", true);
            return;
        }

        var name = _input.Text.Trim();
        if (!ValidateName(name, out var err))
        {
            SetStatus(err, true);
            return;
        }

        var idx = _list.SelectedIndex;
        if (ResultPresets.Where((p, i) => i != idx && p.Equals(name, StringComparison.OrdinalIgnoreCase)).Any())
        {
            SetStatus("已存在同名预设", true);
            return;
        }

        ResultPresets[idx] = name;
        RefreshList();
        SetStatus($"已修改为「{name}」，点击「保存」后生效", false);
    }

    private void DeletePreset()
    {
        if (_list.SelectedIndex < 0)
        {
            SetStatus("请先选择要删除的预设", true);
            return;
        }

        var removed = ResultPresets[_list.SelectedIndex];
        ResultPresets.RemoveAt(_list.SelectedIndex);
        RefreshList();
        _input.Clear();
        SetStatus($"已删除「{removed}」，点击「保存」后生效", false);
    }

    public void Save()
    {
        _config = ConfigService.Load();
        _config.Presets = new List<string>(ResultPresets);
        _config.Normalize();
        ConfigService.Save(_config);
        ResultPresets = new List<string>(_config.Presets);
        RefreshList();
        SetStatus("预设名称已保存", false);
        Saved?.Invoke();
    }
}

/// <summary>承载 PresetPanel 的对话框（供创建窗口调用）。</summary>
public sealed class PresetManagerForm : Form
{
    private readonly PresetPanel _panel = new();

    public List<string> ResultPresets => _panel.ResultPresets;

    public PresetManagerForm()
    {
        Text = "预设名称管理";
        Icon = IconService.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(520, 420);
        MinimumSize = new Size(460, 380);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = Theme.BaseFont;

        _panel.Dock = DockStyle.Fill;
        Controls.Add(_panel);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(18, 6, 18, 12),
            BackColor = Theme.Background
        };

        var close = Theme.MakeButton("关闭", primary: true);
        close.Width = 88;
        close.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };
        bottom.Controls.Add(close);
        Controls.Add(bottom);
    }
}

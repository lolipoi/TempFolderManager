using TempFolderManager.Models;
using TempFolderManager.Services;
using TempFolderManager.UI;

namespace TempFolderManager.Forms;

/// <summary>文件夹管理界面：查看、续期、改有效期、提前删除、打开、复制路径、查看日志。</summary>
public sealed class FolderManagerForm : UserControl
{
    private DataGridView _grid = null!;
    private Label _summary = null!;
    private Label _status = null!;
    private List<TempFolder> _items = new();
    private readonly List<Button> _actionButtons = new();
    private bool _busy;

    public FolderManagerForm()
    {
        InitializeComponent();
        Reload();
    }

    private void InitializeComponent()
    {
        Dock = DockStyle.Fill;
        Padding = new Padding(18, 14, 18, 14);
        BackColor = Theme.Background;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        // 标题行
        var head = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 10)
        };
        head.Controls.Add(new Label
        {
            Text = "文件夹管理",
            Font = Theme.TitleFont,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 16, 0)
        });

        var refreshBtn = Theme.MakeButton("刷新");
        refreshBtn.Width = 72;
        refreshBtn.Click += (_, _) =>
        {
            Reload();
            SetStatus("列表已刷新", false);
        };
        head.Controls.Add(refreshBtn);
        _actionButtons.Add(refreshBtn);

        var cleanupBtn = Theme.MakeButton("立即清理到期项");
        cleanupBtn.Width = 138;
        cleanupBtn.Click += (_, _) => RunCleanupNow();
        head.Controls.Add(cleanupBtn);
        _actionButtons.Add(cleanupBtn);

        var logBtn = Theme.MakeButton("查看清理日志");
        logBtn.Width = 118;
        logBtn.Click += (_, _) => ShowLogs();
        head.Controls.Add(logBtn);
        root.Controls.Add(head, 0, 0);

        _summary = new Label
        {
            AutoSize = true,
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            Margin = new Padding(0, 0, 0, 8)
        };
        root.Controls.Add(_summary, 0, 1);

        // 列表
        var gridHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            Padding = new Padding(1),
            Margin = new Padding(0, 0, 0, 10)
        };
        gridHost.Paint += (_, e) => Theme.DrawRoundedBorder(e.Graphics,
            new Rectangle(0, 0, gridHost.Width - 1, gridHost.Height - 1), Theme.Border);

        _grid = new DataGridView { Dock = DockStyle.Fill };
        Theme.StyleGrid(_grid);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "文件夹名称", FillWeight = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Path", HeaderText = "完整路径", FillWeight = 240 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Created", HeaderText = "创建时间", FillWeight = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Expires", HeaderText = "到期时间", FillWeight = 110 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Remaining", HeaderText = "剩余有效时间", FillWeight = 100 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "当前状态", FillWeight = 90 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Reason", HeaderText = "原因 / 说明", FillWeight = 180 });
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0)
            {
                OpenSelected();
            }
        };
        gridHost.Controls.Add(_grid);
        root.Controls.Add(gridHost, 0, 2);

        // 操作行
        var bottom = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0)
        };

        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 6)
        };

        var openBtn = Theme.MakeButton("打开文件夹");
        openBtn.Click += (_, _) => OpenSelected();
        actions.Controls.Add(openBtn);
        _actionButtons.Add(openBtn);

        var copyBtn = Theme.MakeButton("复制路径");
        copyBtn.Click += (_, _) => CopySelectedPath();
        actions.Controls.Add(copyBtn);
        _actionButtons.Add(copyBtn);

        var editBtn = Theme.MakeButton("修改有效期");
        editBtn.Click += (_, _) => EditExpiry();
        actions.Controls.Add(editBtn);
        _actionButtons.Add(editBtn);

        var renewBtn = Theme.MakeButton("立即续期 +7 天");
        renewBtn.Click += (_, _) => RenewSelected(7);
        actions.Controls.Add(renewBtn);
        _actionButtons.Add(renewBtn);

        var deleteBtn = Theme.MakeButton("提前删除（移入回收站）", danger: true);
        deleteBtn.Click += (_, _) => DeleteSelected();
        actions.Controls.Add(deleteBtn);
        _actionButtons.Add(deleteBtn);

        var removeBtn = Theme.MakeButton("仅移除记录");
        removeBtn.Click += (_, _) => RemoveRecordOnly();
        actions.Controls.Add(removeBtn);
        _actionButtons.Add(removeBtn);

        bottom.Controls.Add(actions, 0, 0);

        _status = new Label
        {
            AutoSize = true,
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            MaximumSize = new Size(1000, 0),
            Margin = new Padding(0, 2, 0, 0)
        };
        bottom.Controls.Add(_status, 0, 1);
        root.Controls.Add(bottom, 0, 3);
    }

    /// <summary>重新加载列表。不清空状态栏，由调用方决定提示内容。</summary>
    public void Reload()
    {
        try
        {
            _items = FolderService.Refresh();
        }
        catch (Exception ex)
        {
            LogService.Error("刷新列表失败", ex);
            _items = FolderService.GetAll();
        }

        _grid.Rows.Clear();
        foreach (var f in _items)
        {
            var idx = _grid.Rows.Add(
                f.Name,
                f.FullPath,
                f.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                f.ExpiresAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                f.Status == FolderStatus.Recycled ? "—" : f.RemainingText,
                TempFolder.StatusText(f.Status),
                string.IsNullOrWhiteSpace(f.LastError) ? string.Empty : f.LastError!);

            var row = _grid.Rows[idx];
            row.Tag = f.Id;
            row.DefaultCellStyle.ForeColor = f.Status switch
            {
                FolderStatus.Active => Theme.Text,
                FolderStatus.Expired => Theme.Warning,
                FolderStatus.Recycled => Theme.TextMuted,
                FolderStatus.Missing => Theme.TextMuted,
                FolderStatus.Blocked => Theme.Danger,
                FolderStatus.Failed => Theme.Danger,
                _ => Theme.Text
            };

            if (!string.IsNullOrWhiteSpace(f.LastError))
            {
                row.Cells["Status"].ToolTipText = f.LastError;
                row.Cells["Reason"].ToolTipText = f.LastError;
            }
        }

        var active = _items.Count(i => i.Status == FolderStatus.Active);
        var expired = _items.Count(i => i.Status == FolderStatus.Expired);
        var recycled = _items.Count(i => i.Status == FolderStatus.Recycled);
        var problem = _items.Count(i => i.Status is FolderStatus.Blocked or FolderStatus.Failed or FolderStatus.Missing);
        _summary.Text = $"共 {_items.Count} 条记录 · 有效 {active} · 已到期 {expired} · 已清理 {recycled} · 需关注 {problem}";
    }

    private TempFolder? GetSelected()
    {
        if (_grid.SelectedRows.Count == 0)
        {
            SetStatus("请先选择一条记录", true);
            return null;
        }

        var id = _grid.SelectedRows[0].Tag as Guid?;
        var f = _items.FirstOrDefault(x => x.Id == id);
        if (f is null)
        {
            SetStatus("记录不存在，请刷新", true);
        }

        return f;
    }

    private void SetStatus(string message, bool error)
    {
        _status.Text = message;
        _status.ForeColor = error ? Theme.Danger : Theme.TextMuted;
    }

    /// <summary>操作期间禁用全部按钮并显示进度，避免重复点击与「点了没反应」的错觉。</summary>
    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        foreach (var b in _actionButtons)
        {
            b.Enabled = !busy;
        }

        _grid.Enabled = !busy;
        Cursor = busy ? Cursors.AppStarting : Cursors.Default;
        if (message is not null)
        {
            SetStatus(message, false);
        }
    }

    private void OpenSelected()
    {
        if (_busy) return;
        var f = GetSelected();
        if (f is null) return;

        if (FolderService.OpenInExplorer(f.Id, out var msg))
        {
            SetStatus("已在资源管理器中打开", false);
        }
        else
        {
            SetStatus(msg, true);
        }
    }

    private void CopySelectedPath()
    {
        if (_busy) return;
        var f = GetSelected();
        if (f is null) return;

        try
        {
            Clipboard.SetText(f.FullPath);
            SetStatus("路径已复制到剪贴板", false);
        }
        catch (Exception ex)
        {
            SetStatus("复制失败：" + ex.Message, true);
        }
    }

    private void RenewSelected(int days)
    {
        if (_busy) return;
        var f = GetSelected();
        if (f is null) return;

        var ok = FolderService.Renew(f.Id, days, out var msg);
        Reload();
        SetStatus(msg, !ok);
    }

    private void EditExpiry()
    {
        if (_busy) return;
        var f = GetSelected();
        if (f is null) return;

        using var dlg = new EditExpiryForm(f);
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK)
        {
            SetStatus("已取消修改", false);
            return;
        }

        var ok = FolderService.UpdateExpiry(f.Id, dlg.SelectedExpiry, out var msg);
        Reload();
        SetStatus(msg, !ok);
    }

    private async void DeleteSelected()
    {
        if (_busy) return;
        var f = GetSelected();
        if (f is null) return;

        var confirm = MessageBox.Show(FindForm(),
            $"确定要把「{f.Name}」移入回收站吗？\n\n路径：{f.FullPath}\n\n" +
            "文件夹内容会完整保留在回收站中，可随时恢复。\n" +
            "如果安全校验未通过，程序会拒绝删除并保留原文件夹。",
            "确认移入回收站", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);

        if (confirm != DialogResult.OK)
        {
            SetStatus("已取消操作，未做任何改动", false);
            return;
        }

        SetBusy(true, $"正在把「{f.Name}」移入回收站，请稍候…");
        CleanupItemResult item;
        try
        {
            // 回收站操作涉及 Shell COM，放到后台 STA 线程执行，避免界面假死
            item = await Task.Run(() => CleanupService.DeleteSingle(f.Id));
        }
        catch (Exception ex)
        {
            LogService.Error("手动删除异常", ex);
            SetBusy(false);
            Reload();
            SetStatus("操作异常，原文件夹已保留：" + ex.Message, true);
            MessageBox.Show(FindForm(), "操作过程中出现异常，原文件夹已保留：\n\n" + ex.Message,
                "移入回收站失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        SetBusy(false);
        Reload();

        if (item.Success)
        {
            SetStatus($"「{f.Name}」已移入回收站，可从回收站恢复", false);
            MessageBox.Show(FindForm(),
                $"「{f.Name}」已移入回收站。\n\n内容完整保留，可随时从 Windows 回收站还原。",
                "已移入回收站", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            SetStatus($"操作未完成，原文件夹已保留：{item.Message}", true);
            MessageBox.Show(FindForm(),
                $"未能把「{f.Name}」移入回收站。\n\n原因：{item.Message}\n\n" +
                "原文件夹及其内容完整保留，未做任何改动。",
                "移入回收站失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RemoveRecordOnly()
    {
        if (_busy) return;
        var f = GetSelected();
        if (f is null) return;

        var confirm = MessageBox.Show(FindForm(),
            $"仅从列表中移除「{f.Name}」的记录？\n\n磁盘上的文件夹不会被删除、移动或修改。",
            "确认移除记录", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);

        if (confirm != DialogResult.OK)
        {
            SetStatus("已取消操作", false);
            return;
        }

        var ok = FolderService.RemoveRecord(f.Id, out var msg);
        Reload();
        SetStatus(msg, !ok);
    }

    private async void RunCleanupNow()
    {
        if (_busy) return;
        SetBusy(true, "正在检查并清理到期文件夹，请稍候…");

        CleanupReport report;
        try
        {
            report = await Task.Run(() => CleanupService.Run(sendNotifications: true));
        }
        catch (Exception ex)
        {
            LogService.Error("手动清理异常", ex);
            SetBusy(false);
            Reload();
            SetStatus("清理过程中出现异常：" + ex.Message, true);
            MessageBox.Show(FindForm(), "清理过程中出现异常：\n\n" + ex.Message,
                "清理失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        SetBusy(false);
        Reload();

        if (report.AbortedDueToCorruption)
        {
            SetStatus("配置文件损坏，已中止清理，未删除任何文件", true);
            MessageBox.Show(FindForm(),
                "folders.json 已损坏，为安全起见本次清理已中止，未删除任何文件。\n\n" +
                "请查看 app.log 了解详情。",
                "清理已中止", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var msg = $"检查 {report.Checked} 条，移入回收站 {report.Recycled} 个，失败 {report.Failed} 个，跳过 {report.Skipped} 个";
        SetStatus(msg, report.Failed > 0);

        if (report.Failed > 0)
        {
            var detail = string.Join(Environment.NewLine,
                report.Items.Where(i => !i.Success).Select(i => $"· {i.Folder.Name}：{i.Message}"));
            MessageBox.Show(FindForm(),
                $"{msg}\n\n失败明细（原文件夹均已保留）：\n{detail}",
                "清理完成（有失败项）", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else if (report.Recycled > 0)
        {
            MessageBox.Show(FindForm(), msg + "\n\n已移入回收站的文件夹可随时还原。",
                "清理完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void ShowLogs()
    {
        using var dlg = new LogViewerForm();
        dlg.ShowDialog(FindForm());
    }
}

/// <summary>修改有效期的对话框。</summary>
public sealed class EditExpiryForm : Form
{
    private RadioButton _r1 = null!;
    private RadioButton _r3 = null!;
    private RadioButton _r7 = null!;
    private RadioButton _r15 = null!;
    private RadioButton _r30 = null!;
    private RadioButton _rCustom = null!;
    private NumericUpDown _days = null!;
    private RadioButton _rDate = null!;
    private DateTimePicker _picker = null!;
    private Label _preview = null!;

    public DateTimeOffset SelectedExpiry { get; private set; }

    public EditExpiryForm(TempFolder folder)
    {
        Text = "修改有效期";
        Icon = IconService.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(400, 300);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = Theme.BaseFont;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18, 16, 18, 16),
            ColumnCount = 1,
            AutoSize = true
        };
        Controls.Add(root);

        root.Controls.Add(new Label
        {
            Text = $"「{folder.Name}」\n当前到期：{folder.ExpiresAt.ToLocalTime():yyyy-MM-dd HH:mm}",
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 12)
        });

        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Width = 360,
            Margin = new Padding(0, 0, 0, 8)
        };
        _r1 = MakeRadio("1 天", flow);
        _r3 = MakeRadio("3 天", flow);
        _r7 = MakeRadio("7 天", flow);
        _r15 = MakeRadio("15 天", flow);
        _r30 = MakeRadio("30 天", flow);
        _rCustom = MakeRadio("自定义天数", flow);
        _rDate = MakeRadio("指定日期时间", flow);
        root.Controls.Add(flow);

        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 10)
        };
        _days = new NumericUpDown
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
        _days.ValueChanged += (_, _) => UpdatePreview();
        row.Controls.Add(_days);
        row.Controls.Add(Theme.MakeLabel("天", muted: true));

        _picker = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "yyyy-MM-dd HH:mm",
            Width = 180,
            Font = Theme.BaseFont,
            Margin = new Padding(16, 0, 0, 0),
            Value = folder.ExpiresAt.ToLocalTime().DateTime
        };
        _picker.ValueChanged += (_, _) => UpdatePreview();
        row.Controls.Add(_picker);
        root.Controls.Add(row);

        _preview = new Label
        {
            AutoSize = true,
            Font = Theme.BoldFont,
            ForeColor = Theme.Accent,
            Margin = new Padding(0, 0, 0, 12)
        };
        root.Controls.Add(_preview);

        var bottom = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0, 6, 0, 0)
        };
        var ok = Theme.MakeButton("确定", primary: true);
        ok.Width = 88;
        ok.Click += (_, _) =>
        {
            SelectedExpiry = Compute();
            if (SelectedExpiry <= DateTimeOffset.Now.AddMinutes(1))
            {
                MessageBox.Show(this, "到期时间必须晚于当前时间", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        };
        bottom.Controls.Add(ok);

        var cancel = Theme.MakeButton("取消");
        cancel.Width = 80;
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        bottom.Controls.Add(cancel);
        root.Controls.Add(bottom);

        _r7.Checked = true;
        UpdatePreview();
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
        r.CheckedChanged += (_, _) => UpdatePreview();
        parent.Controls.Add(r);
        return r;
    }

    private DateTimeOffset Compute()
    {
        var now = DateTimeOffset.Now;
        if (_r1.Checked) return now.AddDays(1);
        if (_r3.Checked) return now.AddDays(3);
        if (_r7.Checked) return now.AddDays(7);
        if (_r15.Checked) return now.AddDays(15);
        if (_r30.Checked) return now.AddDays(30);
        if (_rCustom.Checked) return now.AddDays((double)_days.Value);
        return new DateTimeOffset(DateTime.SpecifyKind(_picker.Value, DateTimeKind.Local));
    }

    private void UpdatePreview()
    {
        _days.Enabled = _rCustom.Checked;
        _picker.Enabled = _rDate.Checked;
        var e = Compute();
        _preview.Text = e > DateTimeOffset.Now
            ? $"新的到期时间：{e:yyyy-MM-dd HH:mm}"
            : "到期时间必须晚于当前时间";
        _preview.ForeColor = e > DateTimeOffset.Now ? Theme.Accent : Theme.Danger;
    }
}

/// <summary>清理日志查看器。</summary>
public sealed class LogViewerForm : Form
{
    private TextBox _box = null!;

    public LogViewerForm()
    {
        Text = "清理日志";
        Icon = IconService.AppIcon;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 480);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = Theme.BaseFont;
        MinimizeBox = false;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            RowCount = 2
        };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        _box = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Font = new Font("Consolas", 9F),
            BorderStyle = BorderStyle.FixedSingle
        };
        root.Controls.Add(_box, 0, 0);

        var bottom = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0, 10, 0, 0)
        };
        var close = Theme.MakeButton("关闭", primary: true);
        close.Width = 88;
        close.Click += (_, _) => Close();
        bottom.Controls.Add(close);

        var openDir = Theme.MakeButton("打开日志目录");
        openDir.Width = 120;
        openDir.Click += (_, _) =>
        {
            try
            {
                AppInfo.EnsureDirectories();
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = AppInfo.LogsDirectory,
                    UseShellExecute = true
                });
            }
            catch
            {
                // 忽略
            }
        };
        bottom.Controls.Add(openDir);

        var refresh = Theme.MakeButton("刷新");
        refresh.Width = 72;
        refresh.Click += (_, _) => LoadLogs();
        bottom.Controls.Add(refresh);

        root.Controls.Add(bottom, 0, 1);

        LoadLogs();
    }

    private void LoadLogs()
    {
        _box.Text = LogService.ReadCleanupLogs();
        _box.SelectionStart = _box.TextLength;
        _box.ScrollToCaret();
    }
}

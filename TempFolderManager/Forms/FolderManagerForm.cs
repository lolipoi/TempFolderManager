using System.Drawing.Drawing2D;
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
    private Button _selectAllBtn = null!;
    private List<TempFolder> _items = new();
    private readonly List<Button> _actionButtons = new();
    private string _summaryBase = string.Empty;
    private bool _busy;
    private bool _reloading;
    private bool _togglingChecks;
    private int _hoverPickRow = -1;
    private const int CheckBoxSize = 22;
    private const int CheckBoxRadius = 6;

    /// <summary>供布局自检读取控件状态。</summary>
    internal DataGridView GridView => _grid;

    internal string SummaryText => _summary.Text;

    internal string SelectAllButtonText => _selectAllBtn.Text;

    internal int CheckedCount()
    {
        var count = 0;
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.Cells["Pick"].Value is true)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>切换指定行的勾选状态（自绘复选框的点击 / 空格键入口）。</summary>
    internal void ToggleCheckAt(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _grid.Rows.Count)
        {
            return;
        }

        var cell = _grid.Rows[rowIndex].Cells["Pick"];
        cell.Value = cell.Value is not true;
        _grid.InvalidateCell(cell);
        UpdateSelectionInfo();
    }

    private void InvalidatePickCell(int rowIndex)
    {
        if (rowIndex >= 0 && rowIndex < _grid.Rows.Count)
        {
            _grid.InvalidateCell(_grid.Rows[rowIndex].Cells["Pick"]);
        }
    }

    /// <summary>自绘勾选列：22px 圆角方框，选中为主题色填充 + 白色对勾，悬停有反馈。</summary>
    private void Grid_CellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0)
        {
            return;
        }

        if (!string.Equals(_grid.Columns[e.ColumnIndex].Name, "Pick", StringComparison.Ordinal))
        {
            return;
        }

        e.PaintBackground(e.ClipBounds, true);
        e.Paint(e.ClipBounds, DataGridViewPaintParts.Border);

        var isChecked = e.Value is true;
        var hovered = e.RowIndex == _hoverPickRow && !_busy;
        var x = e.CellBounds.X + (e.CellBounds.Width - CheckBoxSize) / 2;
        var y = e.CellBounds.Y + (e.CellBounds.Height - CheckBoxSize) / 2;
        var rect = new Rectangle(x, y, CheckBoxSize, CheckBoxSize);

        if (e.Graphics is not { } g)
        {
            e.Handled = true;
            return;
        }

        var oldMode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var path = Theme.MakeRoundedRect(rect, CheckBoxRadius))
        {
            if (isChecked)
            {
                using var fill = new SolidBrush(hovered ? ControlPaint.Light(Theme.Accent, 0.12f) : Theme.Accent);
                g.FillPath(fill, path);
                using var border = new Pen(Theme.Accent, hovered ? 2.2f : 1.4f);
                g.DrawPath(border, path);

                using var tick = new Pen(Color.White, 2.4f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                };
                var cy = rect.Y + rect.Height / 2f;
                g.DrawLines(tick, new[]
                {
                    new PointF(rect.X + 5.6f, cy + 0.4f),
                    new PointF(rect.X + 9.3f, cy + 4.1f),
                    new PointF(rect.X + 16.4f, cy - 3.8f)
                });
            }
            else
            {
                using var fill = new SolidBrush(hovered ? Theme.AccentSoft : Theme.Surface);
                g.FillPath(fill, path);
                using var border = new Pen(hovered ? Theme.Accent : Theme.CheckBoxBorder, hovered ? 2f : 1.6f);
                g.DrawPath(border, path);
            }
        }

        g.SmoothingMode = oldMode;
        e.Handled = true;
    }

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

        _selectAllBtn = Theme.MakeButton("全选");
        _selectAllBtn.Width = 88;
        _selectAllBtn.Click += (_, _) => ToggleSelectAll();
        head.Controls.Add(_selectAllBtn);
        _actionButtons.Add(_selectAllBtn);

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

        var pickCol = new DataGridViewCheckBoxColumn
        {
            Name = "Pick",
            HeaderText = string.Empty,
            Width = 54,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            ReadOnly = true,
            ToolTipText = "点击勾选，可批量操作"
        };
        pickCol.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        pickCol.DefaultCellStyle.Padding = new Padding(0);
        _grid.Columns.Add(pickCol);

        DataGridViewTextBoxColumn MakeColumn(string name, string header, float weight) => new()
        {
            Name = name,
            HeaderText = header,
            FillWeight = weight,
            ReadOnly = true
        };

        _grid.Columns.Add(MakeColumn("Name", "文件夹名称", 110));
        _grid.Columns.Add(MakeColumn("Path", "完整路径", 240));
        _grid.Columns.Add(MakeColumn("Created", "创建时间", 110));
        _grid.Columns.Add(MakeColumn("Expires", "到期时间", 110));
        _grid.Columns.Add(MakeColumn("Remaining", "剩余有效时间", 100));
        _grid.Columns.Add(MakeColumn("Status", "当前状态", 90));
        _grid.Columns.Add(MakeColumn("Reason", "原因 / 说明", 180));

        // 勾选列由程序自绘（圆角方框 + 对勾）并自行处理点击，不进入单元格编辑状态
        _grid.ReadOnly = true;

        _grid.CellPainting += Grid_CellPainting;
        _grid.CellClick += (_, e) =>
        {
            if (_busy || e.RowIndex < 0 || e.ColumnIndex < 0)
            {
                return;
            }

            if (string.Equals(_grid.Columns[e.ColumnIndex].Name, "Pick", StringComparison.Ordinal))
            {
                ToggleCheckAt(e.RowIndex);
            }
        };
        _grid.CellMouseMove += (_, e) =>
        {
            var overPick = e.RowIndex >= 0 && e.ColumnIndex >= 0 &&
                           string.Equals(_grid.Columns[e.ColumnIndex].Name, "Pick", StringComparison.Ordinal);
            var newHover = overPick ? e.RowIndex : -1;
            if (newHover != _hoverPickRow)
            {
                InvalidatePickCell(_hoverPickRow);
                _hoverPickRow = newHover;
                InvalidatePickCell(_hoverPickRow);
            }

            _grid.Cursor = overPick ? Cursors.Hand : Cursors.Default;
        };
        _grid.CellMouseLeave += (_, _) =>
        {
            if (_hoverPickRow != -1)
            {
                InvalidatePickCell(_hoverPickRow);
                _hoverPickRow = -1;
            }

            _grid.Cursor = Cursors.Default;
        };
        _grid.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 &&
                string.Equals(_grid.Columns[e.ColumnIndex].Name, "Pick", StringComparison.Ordinal))
            {
                UpdateSelectionInfo();
            }
        };
        _grid.SelectionChanged += (_, _) => UpdateSelectionInfo();
        _grid.CellDoubleClick += (_, e) =>
        {
            // 双击某一行只打开该行对应的文件夹；勾选列双击不触发打开
            if (e.RowIndex >= 0 && _grid.Columns[e.ColumnIndex].Name != "Pick")
            {
                OpenRow(e.RowIndex);
            }
        };
        _grid.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.A)
            {
                SetAllChecks(true);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Space && _grid.CurrentRow is not null)
            {
                ToggleCheckAt(_grid.CurrentRow.Index);
                e.Handled = true;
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

        _reloading = true;
        _hoverPickRow = -1;
        try
        {
            _grid.Rows.Clear();
            foreach (var f in _items)
            {
                var idx = _grid.Rows.Add(
                    false,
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
        }
        finally
        {
            _reloading = false;
        }

        var active = _items.Count(i => i.Status == FolderStatus.Active);
        var expired = _items.Count(i => i.Status == FolderStatus.Expired);
        var recycled = _items.Count(i => i.Status == FolderStatus.Recycled);
        var problem = _items.Count(i => i.Status is FolderStatus.Blocked or FolderStatus.Failed or FolderStatus.Missing);
        _summaryBase = $"共 {_items.Count} 条记录 · 有效 {active} · 已到期 {expired} · 已清理 {recycled} · 需关注 {problem}";
        UpdateSelectionInfo();
    }

    /// <summary>更新汇总行中的已勾选数量，以及「全选 / 取消全选」按钮文字。</summary>
    private void UpdateSelectionInfo()
    {
        if (_reloading || _togglingChecks)
        {
            return;
        }

        var total = _grid.Rows.Count;
        var checkedCount = CheckedCount();
        var selectedCount = 0;
        foreach (DataGridViewRow row in _grid.SelectedRows)
        {
            selectedCount++;
        }

        var extra = checkedCount > 0
            ? $" · 已勾选 {checkedCount} 项"
            : (selectedCount > 1 ? $" · 已选择 {selectedCount} 项" : string.Empty);
        _summary.Text = _summaryBase + extra;

        _selectAllBtn.Enabled = !_busy && total > 0;
        _selectAllBtn.Text = total > 0 && checkedCount == total ? "取消全选" : "全选";
    }

    private bool IsChecked(DataGridViewRow row) => row.Cells["Pick"].Value is true;

    private List<TempFolder> GetTargets()
    {
        var rows = new List<DataGridViewRow>();

        // 优先取勾选项；没有勾选时退回到当前高亮的行（保留单击选中后直接操作的旧习惯）
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (IsChecked(row))
            {
                rows.Add(row);
            }
        }

        if (rows.Count == 0)
        {
            foreach (DataGridViewRow row in _grid.SelectedRows)
            {
                rows.Add(row);
            }
        }

        var targets = new List<TempFolder>();
        foreach (var row in rows.OrderBy(r => r.Index))
        {
            if (row.Tag is Guid id)
            {
                var f = _items.FirstOrDefault(x => x.Id == id);
                if (f is not null && !targets.Contains(f))
                {
                    targets.Add(f);
                }
            }
        }

        if (targets.Count == 0)
        {
            SetStatus("请先勾选或选择至少一条记录", true);
        }

        return targets;
    }

    /// <summary>全选 / 取消全选按钮：全部已勾选则清空，否则全部勾选。</summary>
    internal void ToggleSelectAll()
    {
        var total = _grid.Rows.Count;
        if (total == 0)
        {
            SetStatus("列表为空，没有可选择的记录", false);
            return;
        }

        var allChecked = CheckedCount() == total;
        SetAllChecks(!allChecked);
        SetStatus(allChecked ? "已取消全选" : $"已全选 {total} 项，可执行批量操作", false);
    }

    private void SetAllChecks(bool value)
    {
        if (_grid.Rows.Count == 0)
        {
            SetStatus("列表为空，没有可选择的记录", false);
            return;
        }

        _togglingChecks = true;
        try
        {
            foreach (DataGridViewRow row in _grid.Rows)
            {
                row.Cells["Pick"].Value = value;
            }
        }
        finally
        {
            _togglingChecks = false;
        }

        UpdateSelectionInfo();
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

        UpdateSelectionInfo();
    }

    private void OpenRow(int rowIndex)
    {
        if (_busy) return;
        if (rowIndex < 0 || rowIndex >= _grid.Rows.Count || _grid.Rows[rowIndex].Tag is not Guid id)
        {
            return;
        }

        if (FolderService.OpenInExplorer(id, out var msg))
        {
            SetStatus("已在资源管理器中打开", false);
        }
        else
        {
            SetStatus(msg, true);
        }
    }

    private void OpenSelected()
    {
        if (_busy) return;
        var targets = GetTargets();
        if (targets.Count == 0) return;

        var opened = 0;
        var failed = new List<string>();
        foreach (var f in targets)
        {
            if (FolderService.OpenInExplorer(f.Id, out var msg))
            {
                opened++;
            }
            else
            {
                failed.Add($"· {f.Name}：{msg}");
            }
        }

        if (failed.Count == 0)
        {
            SetStatus(targets.Count == 1 ? "已在资源管理器中打开" : $"已打开 {opened} 个文件夹", false);
            return;
        }

        SetStatus($"已打开 {opened} 个，失败 {failed.Count} 个：{failed[0].TrimStart('·', ' ')}", true);
        MessageBox.Show(FindForm(),
            $"已打开 {opened} 个文件夹，{failed.Count} 个未能打开：\n\n{string.Join(Environment.NewLine, failed)}",
            "打开文件夹", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void CopySelectedPath()
    {
        if (_busy) return;
        var targets = GetTargets();
        if (targets.Count == 0) return;

        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, targets.Select(f => f.FullPath)));
            SetStatus(targets.Count == 1 ? "路径已复制到剪贴板" : $"已复制 {targets.Count} 个路径到剪贴板", false);
        }
        catch (Exception ex)
        {
            SetStatus("复制失败：" + ex.Message, true);
        }
    }

    private void RenewSelected(int days)
    {
        if (_busy) return;
        var targets = GetTargets();
        if (targets.Count == 0) return;

        var renewed = 0;
        var failed = new List<string>();
        string? lastMessage = null;
        foreach (var f in targets)
        {
            if (FolderService.Renew(f.Id, days, out var msg))
            {
                renewed++;
                lastMessage = msg;
            }
            else
            {
                failed.Add($"· {f.Name}：{msg}");
            }
        }

        Reload();
        if (failed.Count == 0)
        {
            SetStatus(targets.Count == 1 ? lastMessage ?? "已续期" : $"已为 {renewed} 个文件夹续期 {days} 天", false);
            return;
        }

        SetStatus($"已续期 {renewed} 个，失败 {failed.Count} 个", true);
        MessageBox.Show(FindForm(),
            $"已续期 {renewed} 个文件夹，{failed.Count} 个失败：\n\n{string.Join(Environment.NewLine, failed)}",
            "续期结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void EditExpiry()
    {
        if (_busy) return;
        var targets = GetTargets();
        if (targets.Count == 0) return;

        using var dlg = targets.Count == 1
            ? new EditExpiryForm(targets[0])
            : new EditExpiryForm(
                $"将统一修改所选 {targets.Count} 个文件夹的到期时间：",
                DateTime.Now.AddHours(1));
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK)
        {
            SetStatus("已取消修改", false);
            return;
        }

        var updated = 0;
        var failed = new List<string>();
        foreach (var f in targets)
        {
            if (FolderService.UpdateExpiry(f.Id, dlg.SelectedExpiry, out var msg))
            {
                updated++;
            }
            else
            {
                failed.Add($"· {f.Name}：{msg}");
            }
        }

        Reload();
        var expiryText = dlg.SelectedExpiry.ToString("yyyy-MM-dd HH:mm");
        if (failed.Count == 0)
        {
            SetStatus(targets.Count == 1 ? "有效期已更新" : $"已更新 {updated} 个文件夹的有效期至 {expiryText}", false);
            return;
        }

        SetStatus($"已更新 {updated} 个，失败 {failed.Count} 个", true);
        MessageBox.Show(FindForm(),
            $"已更新 {updated} 个文件夹的有效期，{failed.Count} 个失败：\n\n{string.Join(Environment.NewLine, failed)}",
            "修改有效期结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private async void DeleteSelected()
    {
        if (_busy) return;
        var targets = GetTargets();
        if (targets.Count == 0) return;

        string confirmText;
        if (targets.Count == 1)
        {
            var f = targets[0];
            confirmText = $"确定要把「{f.Name}」移入回收站吗？\n\n路径：{f.FullPath}\n\n" +
                          "文件夹内容会完整保留在回收站中，可随时恢复。\n" +
                          "如果安全校验未通过，程序会拒绝删除并保留原文件夹。";
        }
        else
        {
            var names = string.Join(Environment.NewLine,
                targets.Take(8).Select(f => $"· {f.Name}"));
            if (targets.Count > 8)
            {
                names += Environment.NewLine + $"…另有 {targets.Count - 8} 项";
            }

            confirmText = $"确定要把所选的 {targets.Count} 个文件夹移入回收站吗？\n\n{names}\n\n" +
                          "文件夹内容会完整保留在回收站中，可随时恢复。\n" +
                          "如果某个文件夹安全校验未通过，程序会拒绝删除并保留原文件夹，其余继续处理。";
        }

        var confirm = MessageBox.Show(FindForm(), confirmText,
            "确认移入回收站", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);

        if (confirm != DialogResult.OK)
        {
            SetStatus("已取消操作，未做任何改动", false);
            return;
        }

        SetBusy(true, targets.Count == 1
            ? $"正在把「{targets[0].Name}」移入回收站，请稍候…"
            : $"正在把 {targets.Count} 个文件夹移入回收站，请稍候…");

        var done = new List<(TempFolder Target, CleanupItemResult Result)>();
        try
        {
            // 回收站操作涉及 Shell COM，放到后台线程逐个执行，避免界面假死；
            // 每个文件夹都独立走完整的安全校验与回收站确认，单项失败不影响其余项，也绝不降级为永久删除。
            await Task.Run(() =>
            {
                foreach (var f in targets)
                {
                    done.Add((f, CleanupService.DeleteSingle(f.Id)));
                }
            });
        }
        catch (Exception ex)
        {
            LogService.Error("手动删除异常", ex);
            SetBusy(false);
            Reload();
            var doneNames = string.Join("、", done.Select(d => d.Target.Name));
            var untouched = targets.Count - done.Count;
            SetStatus("操作异常：" + ex.Message + (untouched > 0 ? $"（还有 {untouched} 项未处理，原样保留）" : string.Empty), true);
            MessageBox.Show(FindForm(),
                "操作过程中出现异常：" + ex.Message + "\n\n" +
                (done.Count > 0 ? $"此前已处理：{doneNames}\n\n" : string.Empty) +
                "尚未处理的文件夹保持原样，不会被永久删除。",
                "移入回收站失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        SetBusy(false);
        Reload();

        var succeeded = done.Where(d => d.Result.Success).Select(d => d.Target).ToList();
        var failedItems = done.Where(d => !d.Result.Success).ToList();

        if (targets.Count == 1)
        {
            var f = targets[0];
            var item = done[0].Result;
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

            return;
        }

        if (failedItems.Count == 0)
        {
            SetStatus($"已将 {succeeded.Count} 个文件夹移入回收站，可从回收站恢复", false);
            MessageBox.Show(FindForm(),
                $"{succeeded.Count} 个文件夹已移入回收站。\n\n内容完整保留，可随时从 Windows 回收站还原。",
                "已移入回收站", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var detail = string.Join(Environment.NewLine,
            failedItems.Select(d => $"· {d.Target.Name}：{d.Result.Message}"));
        SetStatus($"已移入回收站 {succeeded.Count} 个，失败 {failedItems.Count} 个（失败项原文件夹已保留）", true);
        MessageBox.Show(FindForm(),
            $"已移入回收站 {succeeded.Count} 个文件夹，{failedItems.Count} 个未能移动（原文件夹均已保留，未做任何改动）：\n\n{detail}",
            "移入回收站完成（有失败项）", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void RemoveRecordOnly()
    {
        if (_busy) return;
        var targets = GetTargets();
        if (targets.Count == 0) return;

        var confirmText = targets.Count == 1
            ? $"仅从列表中移除「{targets[0].Name}」的记录？\n\n磁盘上的文件夹不会被删除、移动或修改。"
            : $"仅从列表中移除所选 {targets.Count} 条记录？\n\n磁盘上的文件夹不会被删除、移动或修改。";
        var confirm = MessageBox.Show(FindForm(), confirmText,
            "确认移除记录", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);

        if (confirm != DialogResult.OK)
        {
            SetStatus("已取消操作", false);
            return;
        }

        var removed = 0;
        var failed = new List<string>();
        foreach (var f in targets)
        {
            if (FolderService.RemoveRecord(f.Id, out var msg))
            {
                removed++;
            }
            else
            {
                failed.Add($"· {f.Name}：{msg}");
            }
        }

        Reload();
        if (failed.Count == 0)
        {
            SetStatus(targets.Count == 1
                ? "记录已移除，磁盘上的文件夹未做任何改动"
                : $"已移除 {removed} 条记录，磁盘上的文件夹未做任何改动", false);
            return;
        }

        SetStatus($"已移除 {removed} 条，失败 {failed.Count} 条", true);
        MessageBox.Show(FindForm(),
            $"已移除 {removed} 条记录，{failed.Count} 条失败：\n\n{string.Join(Environment.NewLine, failed)}",
            "移除记录结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
        : this($"「{folder.Name}」\n当前到期：{folder.ExpiresAt.ToLocalTime():yyyy-MM-dd HH:mm}",
            folder.ExpiresAt.ToLocalTime().DateTime)
    {
    }

    public EditExpiryForm(string heading, DateTime pickerValue)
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
            Text = heading,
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
            Value = pickerValue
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

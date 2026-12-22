using TempFolderManager.Forms;
using TempFolderManager.Services;

namespace TempFolderManager.Diagnostics;

/// <summary>
/// 布局自检：实际实例化各页面，测量内容高度与可视高度，确认「内容超出时能滚动」且「不出现横向滚动条」。
/// 这是纯测量，不执行任何删除操作。
/// </summary>
internal static class LayoutTest
{
    public static int Run()
    {
        // 布局测量必须在 STA 线程且已初始化 WinForms 的环境下进行
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(UI.Theme.BaseFont);

        var failed = 0;

        // 设置页：内容明显超过默认窗口高度，必须能纵向滚动
        var settings = new SettingsForm { Size = new Size(832, 630) };
        settings.CreateControl();
        ForceLayout(settings);

        var contentH = ContentHeight(settings);
        var viewH = settings.ClientSize.Height - settings.Padding.Vertical;

        // 判定依据：内容区实际分配高度必须接近其所需高度（未被容器压缩到可视区内），
        // 且超出可视区时纵向滚动必须可用。允许少量误差（内边距计入方式差异）。
        var needed = NeededHeight(settings);
        var notCompressed = contentH >= viewH && contentH >= needed * 0.9;
        var canScrollY = settings.AutoScroll && contentH > viewH;
        var canScrollX = settings.HorizontalScroll.Visible;

        Console.WriteLine($"[设置页] 内容实际高度={contentH}，所需高度={needed}，可视高度={viewH}");
        Console.WriteLine($"[设置页] 未被压缩={notCompressed}，纵向可滚动={canScrollY}，横向滚动条={canScrollX}");
        if (!notCompressed)
        {
            Console.WriteLine("  ✗ 内容区被容器压缩，超出部分被裁掉且无法滚动");
            failed++;
        }

        if (!canScrollY)
        {
            Console.WriteLine("  ✗ 内容超出但无法纵向滚动");
            failed++;
        }

        if (canScrollX)
        {
            Console.WriteLine("  ✗ 出现了不必要的横向滚动条");
            failed++;
        }

        // 操作结果提示必须出现在首屏可视区内（页面顶部），
        // 否则点了按钮后提示落在页面底部看不见，用户会以为「没有任何反应」。
        settings.SetMessage("测试提示：已创建每小时清理任务", false);
        ForceLayout(settings);
        var msg = settings.MessageLabel;
        var msgInView = msg.Top >= 0 && msg.Top + msg.Height <= viewH;
        Console.WriteLine($"[设置页] 操作提示 Top={msg.Top}，高度={msg.Height}，可视高度={viewH}，首屏可见={msgInView}");
        if (!msgInView)
        {
            Console.WriteLine("  ✗ 操作结果提示不在首屏可视区内，点击按钮后看不到反馈");
            failed++;
        }

        // 窄窗口下文字必须重新换行（内容高度应变大），且不应出现横向滚动条
        settings.Size = new Size(560, 630);
        ForceLayout(settings);
        var narrowH = ContentHeight(settings);
        Console.WriteLine($"[设置页-窄窗口] 横向滚动条={settings.HorizontalScroll.Visible}，内容高度={narrowH}");
        if (settings.HorizontalScroll.Visible)
        {
            Console.WriteLine("  ✗ 窄窗口下出现横向滚动条");
            failed++;
        }

        // 任何子控件（含卡片内的间隔说明行）都不能伸出窗口右边界
        var overflow = MaxRight(settings, 0) - settings.ClientSize.Width;
        Console.WriteLine($"[设置页-窄窗口] 最右控件超出窗口宽度={overflow}px");
        if (overflow > 1)
        {
            Console.WriteLine("  ✗ 有子控件超出窗口右边界被裁切");
            failed++;
        }

        if (narrowH <= contentH)
        {
            Console.WriteLine("  ✗ 窄窗口下文字未重新换行（内容高度未增加）");
            failed++;
        }

        // 创建窗口：「自定义日期时间」默认值必须是近未来（约 1 小时后），
        // 不能默认成「今天 + 7 天」——否则用户只改时间不改日期会误得 7 天后的到期时间。
        var create = new CreateFolderForm(Path.GetTempPath());
        create.CreateControl();
        ForceLayout(create);
        var now = DateTime.Now;
        var customDefault = create.CustomExpiryValue;
        var defaultOk = customDefault > now.AddMinutes(30) && customDefault < now.AddHours(3);
        Console.WriteLine($"[创建窗口] 自定义日期时间默认={customDefault:yyyy-MM-dd HH:mm}（当前 {now:yyyy-MM-dd HH:mm}），近未来={defaultOk}");
        if (!defaultOk)
        {
            Console.WriteLine("  ✗ 自定义日期时间默认值不是近未来（可能仍为 7 天后）");
            failed++;
        }

        var createOverflowY = MaxBottom(create, 0) - create.ClientSize.Height;
        Console.WriteLine($"[创建窗口] 内容底部超出窗口高度={createOverflowY}px（窗口高 {create.ClientSize.Height}）");
        if (createOverflowY > 1)
        {
            Console.WriteLine("  ✗ 创建窗口内容超出可视区域，底部控件可能被裁切");
            failed++;
        }

        // 创建后提醒对话框：应有「确认 / 不再提醒 / 取消」三个按钮，内容不超出可视区域
        using (var dlg = new TaskReminderDialog("每小时清理任务：未安装；登录检查任务：已被禁用"))
        {
            // 需要真正显示一次，子控件的 Visible 才会为 true，右侧边界测量才有效
            dlg.Show();
            Application.DoEvents();
            ForceLayout(dlg);
            var texts = new[] { dlg.ConfirmButton.Text, dlg.NeverRemindButton.Text, dlg.CancelChoiceButton.Text };
            var hasThree = texts[0] == "确认" && texts[1] == "不再提醒" && texts[2] == "取消";
            var bottomOverflow = MaxBottom(dlg, 0) - dlg.ClientSize.Height;
            var rightOverflow = MaxRight(dlg, 0) - dlg.ClientSize.Width;
            Console.WriteLine($"[提醒对话框] 按钮={string.Join(" / ", texts)}；底部超出={bottomOverflow}px；右侧超出={rightOverflow}px（窗口 {dlg.ClientSize.Width}x{dlg.ClientSize.Height}）");
            if (!hasThree)
            {
                Console.WriteLine("  ✗ 提醒对话框应有「确认 / 不再提醒 / 取消」三个按钮");
                failed++;
            }

            if (bottomOverflow > 1 || rightOverflow > 1)
            {
                Console.WriteLine("  ✗ 提醒对话框内容超出窗口被裁切");
                failed++;
            }

            dlg.Close();
        }

        // 三个按钮分别返回对应选择（真实显示窗口后点击）
        foreach (var (expected, pick) in new (TaskReminderChoice Expected, Func<TaskReminderDialog, Button> Pick)[]
                 {
                     (TaskReminderChoice.Confirm, d => d.ConfirmButton),
                     (TaskReminderChoice.NeverRemind, d => d.NeverRemindButton),
                     (TaskReminderChoice.Cancel, d => d.CancelChoiceButton)
                 })
        {
            using var dlg = new TaskReminderDialog("每小时清理任务：已被禁用；登录检查任务：未安装");
            dlg.Show();
            Application.DoEvents();
            var button = pick(dlg);
            var label = button.Text;
            button.PerformClick();
            Application.DoEvents();
            Console.WriteLine($"[提醒对话框] 点击「{label}」→ Choice={dlg.Choice}");
            if (dlg.Choice != expected)
            {
                Console.WriteLine($"  ✗ 期望 {expected}，实际 {dlg.Choice}");
                failed++;
            }
        }

        // 管理页：列表应随窗口伸缩，不应出现横向滚动条
        var manager = new FolderManagerForm { Size = new Size(832, 630) };
        manager.CreateControl();
        ForceLayout(manager);
        Console.WriteLine($"[管理页] 横向滚动条={manager.HorizontalScroll.Visible}");
        if (manager.HorizontalScroll.Visible)
        {
            Console.WriteLine("  ✗ 管理页出现横向滚动条");
            failed++;
        }

        // 管理页表头选中时不应出现默认的蓝色高亮
        var headerStyle = manager.GridView.ColumnHeadersDefaultCellStyle;
        var headerNoBlue = headerStyle.SelectionBackColor == UI.Theme.SurfaceAlt
                           && headerStyle.SelectionForeColor == UI.Theme.TextMuted;
        Console.WriteLine($"[管理页] 表头选中背景色={headerStyle.SelectionBackColor}，与表头同色={headerNoBlue}");
        if (!headerNoBlue)
        {
            Console.WriteLine("  ✗ 表头选中时仍使用不同的高亮背景（蓝色背景未去除）");
            failed++;
        }

        // 管理页支持多选、自绘勾选列与全选按钮
        var grid = manager.GridView;
        var pickCol = grid.Columns["Pick"];
        var supportMulti = grid.MultiSelect
                           && grid.SelectionMode == DataGridViewSelectionMode.FullRowSelect
                           && pickCol is DataGridViewCheckBoxColumn
                           && pickCol.Width >= 48
                           && grid.RowTemplate.Height >= 36;
        Console.WriteLine($"[管理页] 多选={grid.MultiSelect}，选中模式={grid.SelectionMode}，勾选列宽={pickCol?.Width}，行高={grid.RowTemplate.Height}");
        if (!supportMulti)
        {
            Console.WriteLine("  ✗ 管理页未正确启用多选 / 勾选列，或勾选框尺寸不足");
            failed++;
        }

        // 用两条临时行验证「点击勾选 / 全选 / 取消全选」（只改内存中的行，不写入任何数据）
        grid.Rows.Clear();
        grid.Rows.Add(false, "测试项A", @"C:\temp\a", "2026-12-20 10:00", "2026-12-21 10:00", "约 1 天后", "有效", "");
        grid.Rows.Add(false, "测试项B", @"C:\temp\b", "2026-12-20 10:05", "2026-12-22 10:05", "约 2 天后", "有效", "");
        manager.ToggleCheckAt(0);
        var singleToggleOk = manager.CheckedCount() == 1;
        manager.ToggleCheckAt(0);
        var singleUntoggleOk = manager.CheckedCount() == 0;
        Console.WriteLine($"[管理页] 点击单行勾选={singleToggleOk && singleUntoggleOk}");
        if (!singleToggleOk || !singleUntoggleOk)
        {
            Console.WriteLine("  ✗ 单行勾选 / 取消勾选未生效");
            failed++;
        }

        manager.ToggleSelectAll();
        var checkedAfterSelectAll = manager.CheckedCount();
        var allChecked = checkedAfterSelectAll == 2;
        var summaryChecked = manager.SummaryText.Contains("已勾选 2 项", StringComparison.Ordinal);
        var buttonTextAfterSelectAll = manager.SelectAllButtonText;
        manager.ToggleSelectAll();
        var noneChecked = manager.CheckedCount() == 0;
        var buttonTextAfterClear = manager.SelectAllButtonText;
        Console.WriteLine($"[管理页] 全选后勾选数={checkedAfterSelectAll}，全选按钮文字={buttonTextAfterSelectAll}，取消后勾选数=0，按钮文字={buttonTextAfterClear}");
        if (!allChecked || !summaryChecked || buttonTextAfterSelectAll != "取消全选")
        {
            Console.WriteLine("  ✗ 「全选」未勾选全部记录或汇总未显示已勾选数量");
            failed++;
        }

        if (!noneChecked || buttonTextAfterClear != "全选")
        {
            Console.WriteLine("  ✗ 再次点击「取消全选」未清空勾选");
            failed++;
        }

        Console.WriteLine();
        Console.WriteLine(failed == 0 ? "布局自检：全部通过" : $"布局自检：{failed} 项未通过");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>强制走完布局流程，让 AutoSize 容器算出真实高度。</summary>
    private static void ForceLayout(Control c)
    {
        c.PerformLayout();
        foreach (Control child in c.Controls)
        {
            ForceLayout(child);
        }

        c.PerformLayout();
    }

    /// <summary>递归求所有可见子控件在根坐标系下的最右边界（像素）。</summary>
    private static int MaxRight(Control parent, int originX)
    {
        var max = 0;
        foreach (Control child in parent.Controls)
        {
            if (!child.Visible)
            {
                continue;
            }

            max = Math.Max(max, originX + child.Right);
            max = Math.Max(max, MaxRight(child, originX + child.Left));
        }

        return max;
    }

    /// <summary>递归求所有可见子控件在根坐标系下的最下边界（像素）。</summary>
    private static int MaxBottom(Control parent, int originY)
    {
        var max = 0;
        foreach (Control child in parent.Controls)
        {
            max = Math.Max(max, originY + child.Bottom);
            max = Math.Max(max, MaxBottom(child, originY + child.Top));
        }

        return max;
    }

    /// <summary>内容区实际分配到的高度（不是 PreferredSize）。</summary>
    private static int ContentHeight(Control c)
    {
        var max = 0;
        foreach (Control child in c.Controls)
        {
            max = Math.Max(max, child.Height + child.Top);
        }

        return max;
    }

    /// <summary>内容区按当前宽度完整排布所需的真实高度（递归累加，含内边距与外边距）。</summary>
    private static int NeededHeight(Control c)
    {
        var total = c.Padding.Vertical;
        foreach (Control child in c.Controls)
        {
            var h = child.AutoSize
                ? Math.Max(child.Height, MeasureNeeded(child))
                : child.Height;
            total += h + child.Margin.Vertical;
        }

        return total;
    }

    private static int MeasureNeeded(Control c)
    {
        // 让控件按当前宽度重新计算一次期望尺寸
        var w = c.Width > 0 ? c.Width : c.PreferredSize.Width;
        var size = c.GetPreferredSize(new Size(w, 0));
        return size.Height;
    }
}

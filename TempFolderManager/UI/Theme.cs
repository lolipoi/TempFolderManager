using System.Drawing.Drawing2D;

namespace TempFolderManager.UI;

/// <summary>统一的界面配色与基础控件样式（浅色 / 深色）。</summary>
public static class Theme
{
    public static bool Dark { get; set; }

    public static Color Background => Dark ? Color.FromArgb(24, 24, 27) : Color.FromArgb(246, 247, 249);
    public static Color Surface => Dark ? Color.FromArgb(36, 36, 40) : Color.White;
    public static Color SurfaceAlt => Dark ? Color.FromArgb(45, 45, 50) : Color.FromArgb(250, 250, 251);
    public static Color Border => Dark ? Color.FromArgb(62, 62, 68) : Color.FromArgb(222, 225, 230);
    public static Color Text => Dark ? Color.FromArgb(236, 236, 240) : Color.FromArgb(28, 31, 36);
    public static Color TextMuted => Dark ? Color.FromArgb(160, 160, 170) : Color.FromArgb(108, 114, 124);
    public static Color Accent => Dark ? Color.FromArgb(86, 156, 255) : Color.FromArgb(37, 99, 235);
    public static Color AccentText => Color.White;
    public static Color Danger => Dark ? Color.FromArgb(255, 110, 110) : Color.FromArgb(200, 44, 44);
    public static Color Success => Dark ? Color.FromArgb(80, 200, 120) : Color.FromArgb(22, 138, 74);
    public static Color Warning => Dark ? Color.FromArgb(240, 180, 60) : Color.FromArgb(180, 116, 0);
    /// <summary>自绘复选框未选中时的边框色。</summary>
    public static Color CheckBoxBorder => Dark ? Color.FromArgb(104, 107, 120) : Color.FromArgb(148, 154, 164);
    /// <summary>自绘复选框悬停时的浅色底。</summary>
    public static Color AccentSoft => Dark ? Color.FromArgb(48, 58, 86) : Color.FromArgb(232, 240, 254);

    public static Font BaseFont { get; } = new("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
    public static Font BoldFont { get; } = new("Microsoft YaHei UI", 9F, FontStyle.Bold, GraphicsUnit.Point);
    public static Font TitleFont { get; } = new("Microsoft YaHei UI", 14F, FontStyle.Bold, GraphicsUnit.Point);
    public static Font SmallFont { get; } = new("Microsoft YaHei UI", 8.25F, FontStyle.Regular, GraphicsUnit.Point);

    public static void Apply(Form form)
    {
        form.BackColor = Background;
        form.ForeColor = Text;
        form.Font = BaseFont;
    }

    public static Label MakeLabel(string text, bool muted = false, bool bold = false)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = muted ? TextMuted : Text,
            Font = bold ? BoldFont : BaseFont,
            Margin = new Padding(0, 4, 0, 4)
        };
    }

    public static Button MakeButton(string text, bool primary = false, bool danger = false)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = false,
            Height = 32,
            Width = Math.Max(88, TextRenderer.MeasureText(text, BaseFont).Width + 28),
            FlatStyle = FlatStyle.Flat,
            Font = BaseFont,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 8, 0)
        };

        b.FlatAppearance.BorderSize = 1;
        if (primary)
        {
            b.BackColor = Accent;
            b.ForeColor = AccentText;
            b.FlatAppearance.BorderColor = Accent;
            b.FlatAppearance.MouseOverBackColor = Dark
                ? Color.FromArgb(110, 172, 255)
                : Color.FromArgb(29, 78, 216);
            b.FlatAppearance.MouseDownBackColor = Accent;
        }
        else if (danger)
        {
            b.BackColor = Surface;
            b.ForeColor = Danger;
            b.FlatAppearance.BorderColor = Border;
            b.FlatAppearance.MouseOverBackColor = Dark
                ? Color.FromArgb(60, 34, 34)
                : Color.FromArgb(253, 238, 238);
            b.FlatAppearance.MouseDownBackColor = Surface;
        }
        else
        {
            b.BackColor = Surface;
            b.ForeColor = Text;
            b.FlatAppearance.BorderColor = Border;
            b.FlatAppearance.MouseOverBackColor = SurfaceAlt;
            b.FlatAppearance.MouseDownBackColor = Surface;
        }

        return b;
    }

    public static TextBox MakeTextBox(int width = 260)
    {
        return new TextBox
        {
            Width = width,
            Height = 28,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Surface,
            ForeColor = Text,
            Font = BaseFont
        };
    }

    public static ComboBox MakeComboBox(int width = 260)
    {
        return new ComboBox
        {
            Width = width,
            DropDownStyle = ComboBoxStyle.DropDown,
            FlatStyle = FlatStyle.Flat,
            BackColor = Surface,
            ForeColor = Text,
            Font = BaseFont
        };
    }

    public static Panel MakeCard()
    {
        return new Panel
        {
            BackColor = Surface,
            Padding = new Padding(16),
            Margin = new Padding(0, 0, 0, 12)
        };
    }

    /// <summary>
    /// 卡片式单列布局容器：高度随内容自动增长，可直接放进可滚动的父容器。
    /// 注意不要用「AutoSize 的 Panel + Dock=Top 的子控件」——那样 Panel 会塌成 0 高。
    /// </summary>
    public static TableLayoutPanel MakeCardLayout()
    {
        var t = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Surface,
            Padding = new Padding(16),
            Margin = new Padding(0, 0, 0, 12),
            Dock = DockStyle.Top
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        return t;
    }

    public static void StyleGrid(DataGridView grid)
    {
        grid.BackgroundColor = Surface;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.GridColor = Border;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.ColumnHeadersDefaultCellStyle.BackColor = SurfaceAlt;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = TextMuted;
        // 表头选中态与普通态保持一致：不使用默认的蓝色高亮
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = SurfaceAlt;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = TextMuted;
        grid.ColumnHeadersDefaultCellStyle.Font = BoldFont;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 6, 8, 6);
        grid.ColumnHeadersHeight = 36;
        grid.DefaultCellStyle.BackColor = Surface;
        grid.DefaultCellStyle.ForeColor = Text;
        grid.DefaultCellStyle.SelectionBackColor = Dark
            ? Color.FromArgb(52, 74, 118)
            : Color.FromArgb(219, 234, 254);
        grid.DefaultCellStyle.SelectionForeColor = Text;
        grid.DefaultCellStyle.Font = BaseFont;
        grid.DefaultCellStyle.Padding = new Padding(8, 4, 8, 4);
        grid.RowHeadersVisible = false;
        grid.RowTemplate.Height = 38;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.ReadOnly = true;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = true;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
    }

    /// <summary>生成圆角矩形路径，用于自绘控件（复选框、卡片边框等）。</summary>
    public static GraphicsPath MakeRoundedRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        var d = Math.Max(1, radius * 2);
        if (d > rect.Width)
        {
            d = rect.Width;
        }

        if (d > rect.Height)
        {
            d = rect.Height;
        }

        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>绘制圆角矩形边框，用于卡片区域。</summary>
    public static void DrawRoundedBorder(Graphics g, Rectangle rect, Color color, int radius = 8)
    {
        using var pen = new Pen(color, 1);
        using var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawPath(pen, path);
    }
}

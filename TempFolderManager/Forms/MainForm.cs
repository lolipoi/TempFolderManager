using TempFolderManager.Models;
using TempFolderManager.Services;
using TempFolderManager.UI;

namespace TempFolderManager.Forms;

/// <summary>主窗口：左侧导航 + 右侧内容区。</summary>
public sealed class MainForm : Form
{
    private readonly AppConfig _config;
    private Panel _navHost = null!;
    private Panel _content = null!;
    private Label _footer = null!;

    private UserControl? _current;
    private FolderManagerForm? _manager;
    private SettingsForm? _settings;
    private string _currentKey = "manage";

    private readonly List<(string Title, Button Button)> _navItems = new();

    public MainForm(string? startPage = null)
    {
        _config = ConfigService.Load();
        Theme.Dark = _config.DarkTheme;

        InitializeComponent();
        Theme.Apply(this);

        Navigate(startPage ?? "manage");
    }

    private void InitializeComponent()
    {
        Text = AppInfo.DisplayName;
        Icon = IconService.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1040, 660);
        MinimumSize = new Size(900, 580);
        AutoScaleMode = AutoScaleMode.Dpi;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 208F));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        // ---- 左侧导航 ----
        _navHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Surface,
            Padding = new Padding(12, 18, 12, 12)
        };
        _navHost.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, _navHost.Width - 1, 0, _navHost.Width - 1, _navHost.Height);
        };

        var navLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        navLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        navLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        _navHost.Controls.Add(navLayout);

        var brand = new Label
        {
            Text = AppInfo.DisplayName,
            Font = Theme.BoldFont,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(4, 0, 0, 16)
        };
        navLayout.Controls.Add(brand, 0, 0);

        var navList = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true
        };
        navLayout.Controls.Add(navList, 0, 1);

        AddNav(navList, "create", "创建临时文件夹");
        AddNav(navList, "manage", "文件夹管理");
        AddNav(navList, "presets", "预设名称管理");
        AddNav(navList, "settings", "自动清理设置");
        AddNav(navList, "logs", "清理日志");
        AddNav(navList, "contextmenu", "右键菜单");
        AddNav(navList, "about", "关于");

        root.Controls.Add(_navHost, 0, 0);

        // ---- 右侧内容 ----
        _content = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Background
        };
        root.Controls.Add(_content, 1, 0);

        // ---- 底部状态栏 ----
        _footer = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            Padding = new Padding(14, 6, 14, 6),
            BackColor = Theme.Surface
        };
        root.Controls.Add(_footer, 0, 1);
        root.SetColumnSpan(_footer, 2);
        UpdateFooter();
    }

    private void AddNav(FlowLayoutPanel host, string key, string title)
    {
        var b = new Button
        {
            Text = title,
            Width = 184,
            Height = 38,
            FlatStyle = FlatStyle.Flat,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 0, 0),
            Font = Theme.BaseFont,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 0, 4),
            BackColor = Theme.Surface,
            ForeColor = Theme.Text
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Theme.SurfaceAlt;
        b.Click += (_, _) => Navigate(key);
        host.Controls.Add(b);
        _navItems.Add((key, b));
    }

    private void HighlightNav(string key)
    {
        foreach (var (k, b) in _navItems)
        {
            var selected = k == key;
            b.BackColor = selected ? (Theme.Dark ? Color.FromArgb(48, 60, 84) : Color.FromArgb(226, 236, 254)) : Theme.Surface;
            b.ForeColor = selected ? Theme.Accent : Theme.Text;
            b.Font = selected ? Theme.BoldFont : Theme.BaseFont;
        }
    }

    public void Navigate(string key)
    {
        _currentKey = key;
        HighlightNav(key);

        if (_current is not null)
        {
            _content.Controls.Remove(_current);
            _current = null;
        }

        UserControl page = key switch
        {
            "create" => BuildCreatePage(),
            "manage" => _manager ??= new FolderManagerForm(),
            "presets" => BuildPresetPage(),
            "settings" => EnsureSettingsPage(),
            "logs" => BuildLogsPage(),
            "contextmenu" => BuildContextMenuPage(),
            "about" => new AboutForm(),
            _ => _manager ??= new FolderManagerForm()
        };

        if (key == "manage" && _manager is not null)
        {
            _manager.Reload();
        }

        page.Dock = DockStyle.Fill;
        _content.Controls.Add(page);
        _current = page;
        UpdateFooter();
    }

    /// <summary>设置页只创建一次并只订阅一次事件，避免重复导航后事件处理器叠加。</summary>
    private SettingsForm EnsureSettingsPage()
    {
        if (_settings is null)
        {
            _settings = new SettingsForm();
            _settings.ThemeChanged += () =>
            {
                Theme.Dark = ConfigService.Load().DarkTheme;
                ApplyThemeRecursively();
            };
            // 任务 / 右键菜单状态改变后同步刷新底部状态栏，避免设置页显示「已安装」而底栏仍显示「未安装」
            _settings.StatusChanged += UpdateFooter;
        }

        return _settings;
    }

    private void ApplyThemeRecursively()
    {
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        _navHost.BackColor = Theme.Surface;
        _content.BackColor = Theme.Background;
        _footer.BackColor = Theme.Surface;
        _footer.ForeColor = Theme.TextMuted;

        // 主题切换需要重建页面（各页面在构造时读取主题色）
        var key = _currentKey;
        _manager = null;
        _settings = null;
        Navigate(key);
    }

    private UserControl BuildCreatePage()
    {
        var page = new UserControl { BackColor = Theme.Background, Padding = new Padding(18, 14, 18, 14) };
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoSize = true };
        page.Controls.Add(root);

        root.Controls.Add(new Label
        {
            Text = "创建临时文件夹",
            Font = Theme.TitleFont,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 12)
        });

        var card = Theme.MakeCard();
        card.AutoSize = true;
        card.Dock = DockStyle.Top;
        var c = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true };
        card.Controls.Add(c);

        c.Controls.Add(Theme.MakeLabel("目标位置", bold: true));

        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 6, 0, 10)
        };
        var dirBox = Theme.MakeTextBox(460);
        dirBox.Text = _config.LastParentDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        dirBox.ReadOnly = true;
        dirBox.Margin = new Padding(0, 0, 8, 0);
        row.Controls.Add(dirBox);

        var browse = Theme.MakeButton("浏览…");
        browse.Width = 88;
        browse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "选择临时文件夹的创建位置",
                UseDescriptionForTitle = true,
                SelectedPath = dirBox.Text
            };
            if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
            {
                dirBox.Text = dlg.SelectedPath;
            }
        };
        row.Controls.Add(browse);
        c.Controls.Add(row);

        var btnRow = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        var open = Theme.MakeButton("打开创建窗口", primary: true);
        open.Width = 128;
        open.Click += (_, _) =>
        {
            using var dlg = new CreateFolderForm(dirBox.Text);
            if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
            {
                _manager?.Reload();
                Navigate("manage");
            }
        };
        btnRow.Controls.Add(open);
        c.Controls.Add(btnRow);

        c.Controls.Add(new Label
        {
            Text = "提示：在桌面或文件夹窗口的空白处右键，选择「新建临时文件夹」可以更快创建。",
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            AutoSize = true,
            MaximumSize = new Size(700, 0),
            Margin = new Padding(0, 10, 0, 0)
        });

        root.Controls.Add(card);
        return page;
    }

    private UserControl BuildPresetPage()
    {
        var panel = new PresetPanel();
        panel.Saved += () => _manager?.Reload();
        return panel;
    }

    private UserControl BuildLogsPage()
    {
        var page = new UserControl { BackColor = Theme.Background, Padding = new Padding(18, 14, 18, 14) };
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        page.Controls.Add(root);

        var head = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 10)
        };
        head.Controls.Add(new Label
        {
            Text = "清理日志",
            Font = Theme.TitleFont,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 16, 0)
        });

        var box = new TextBox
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

        var refresh = Theme.MakeButton("刷新");
        refresh.Width = 72;
        refresh.Click += (_, _) =>
        {
            box.Text = LogService.ReadCleanupLogs();
            box.SelectionStart = box.TextLength;
            box.ScrollToCaret();
        };
        head.Controls.Add(refresh);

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
        head.Controls.Add(openDir);

        var clear = Theme.MakeButton("清空显示");
        clear.Width = 96;
        clear.Click += (_, _) => box.Clear();
        head.Controls.Add(clear);

        root.Controls.Add(head, 0, 0);
        root.Controls.Add(box, 0, 1);

        box.Text = LogService.ReadCleanupLogs();
        return page;
    }

    private UserControl BuildContextMenuPage()
    {
        var page = new UserControl { BackColor = Theme.Background, Padding = new Padding(18, 14, 18, 14) };
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoSize = true };
        page.Controls.Add(root);

        root.Controls.Add(new Label
        {
            Text = "右键菜单",
            Font = Theme.TitleFont,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 12)
        });

        var card = Theme.MakeCard();
        card.AutoSize = true;
        card.Dock = DockStyle.Top;
        var c = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true };
        card.Controls.Add(c);

        c.Controls.Add(Theme.MakeLabel("安装 / 卸载", bold: true));
        c.Controls.Add(new Label
        {
            Text = "注册位置共 4 个菜单项：\n" +
                   "· 桌面空白处：新建临时文件夹、管理临时文件夹（2 项）\n" +
                   "· 文件夹窗口背景：新建临时文件夹、管理临时文件夹（2 项）\n" +
                   "全部写入当前用户注册表（HKEY_CURRENT_USER），不需要管理员权限，也不会覆盖其他软件的菜单。",
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            AutoSize = true,
            MaximumSize = new Size(720, 0),
            Margin = new Padding(0, 4, 0, 10)
        });

        var status = new Label
        {
            AutoSize = true,
            ForeColor = Theme.Text,
            Font = Theme.BaseFont,
            Margin = new Padding(0, 0, 0, 10)
        };

        var message = new Label
        {
            AutoSize = true,
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            MaximumSize = new Size(720, 0),
            Margin = new Padding(0, 0, 0, 10)
        };

        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 0, 0, 10)
        };

        var install = Theme.MakeButton("安装右键菜单", primary: true);
        install.Width = 128;
        install.Click += (_, _) =>
        {
            var r = ContextMenuService.Install();
            message.Text = r.Message;
            message.ForeColor = r.Success ? Theme.Success : Theme.Danger;
            RefreshMenuStatus(status);
        };
        row.Controls.Add(install);

        var uninstall = Theme.MakeButton("卸载右键菜单", danger: true);
        uninstall.Width = 128;
        uninstall.Click += (_, _) =>
        {
            var r = ContextMenuService.Uninstall();
            message.Text = r.Message;
            message.ForeColor = r.Success ? Theme.Success : Theme.Danger;
            RefreshMenuStatus(status);
        };
        row.Controls.Add(uninstall);

        c.Controls.Add(row);
        c.Controls.Add(status);
        c.Controls.Add(message);

        c.Controls.Add(Theme.MakeLabel("Windows 11 限制说明", bold: true));
        c.Controls.Add(new Label
        {
            Text = "Windows 11 的新式右键菜单只显示实现了 IExplorerCommand 接口的 Shell 扩展，" +
                   "该接口要求注册进程内 COM 服务器（单独的 DLL）。本程序为保持单文件 EXE 与稳定性，" +
                   "注册的是传统菜单项，因此在 Windows 11 中需要点击右键菜单的「显示更多选项」才能看到。" +
                   "在 Windows 10 中可直接显示。",
            ForeColor = Theme.Warning,
            Font = Theme.SmallFont,
            AutoSize = true,
            MaximumSize = new Size(720, 0),
            Margin = new Padding(0, 4, 0, 0)
        });

        root.Controls.Add(card);
        RefreshMenuStatus(status);
        return page;
    }

    private static void RefreshMenuStatus(Label status)
    {
        ContextMenuService.IsInstalled(out var detail);
        var hasLegacy = ContextMenuService.HasLegacyEntry(out _);
        status.Text = "当前状态：" + detail +
                      (hasLegacy
                          ? "\n检测到旧版遗留在「文件夹本身」右键中的「在此文件夹中新建临时文件夹」：点「安装右键菜单」或「卸载右键菜单」即可清除。"
                          : string.Empty);
        status.ForeColor = detail.StartsWith("已注册", StringComparison.Ordinal) &&
                            detail.Contains("/") &&
                            !detail.Contains(" 0/", StringComparison.Ordinal)
            ? Theme.Success
            : Theme.Text;
    }

    private void UpdateFooter()
    {
        try
        {
            ScheduledTaskService.IsInstalled(out var taskDetail);
            ContextMenuService.IsInstalled(out var menuDetail);
            _footer.Text = $"数据目录：{AppInfo.DataDirectory}　|　{taskDetail}　|　右键菜单：{menuDetail}";
        }
        catch
        {
            _footer.Text = $"数据目录：{AppInfo.DataDirectory}";
        }
    }
}

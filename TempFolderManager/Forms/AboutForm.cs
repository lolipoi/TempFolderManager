using TempFolderManager.Services;
using TempFolderManager.UI;

namespace TempFolderManager.Forms;

/// <summary>关于界面：版本、安全设计说明、数据目录。</summary>
public sealed class AboutForm : UserControl
{
    public AboutForm()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        Padding = new Padding(18, 14, 18, 14);
        AutoScroll = true;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            AutoSize = true
        };
        Controls.Add(root);

        root.Controls.Add(new Label
        {
            Text = "关于",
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

        c.Controls.Add(new Label
        {
            Text = $"{AppInfo.DisplayName}  v{AppInfo.Version}",
            Font = Theme.BoldFont,
            ForeColor = Theme.Text,
            AutoSize = true
        });
        c.Controls.Add(new Label
        {
            Text = "轻量的 Windows 临时文件夹管理工具。到期文件夹自动移入回收站，随时可以恢复。",
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            AutoSize = true,
            MaximumSize = new Size(720, 0),
            Margin = new Padding(0, 4, 0, 10)
        });

        c.Controls.Add(Theme.MakeLabel("安全设计", bold: true));
        foreach (var line in new[]
                 {
                     "• 只处理本程序创建并登记的文件夹，文件夹内部带有唯一标识文件。",
                     "• 拒绝磁盘根目录、用户目录、系统目录、网络路径与层级过浅的路径。",
                     "• 删除前重新解析真实路径，防止符号链接 / 目录联接导致删除目标逃逸。",
                     "• 先探测回收站是否真正可用，不可用时保留原文件夹，绝不改为永久删除。",
                     "• 配置文件损坏时中止清理，不猜测任何删除目标。",
                     "• 日志只记录路径与状态，不记录用户文件内容。"
                 })
        {
            c.Controls.Add(new Label
            {
                Text = line,
                ForeColor = Theme.Text,
                Font = Theme.SmallFont,
                AutoSize = true,
                MaximumSize = new Size(720, 0),
                Margin = new Padding(0, 2, 0, 2)
            });
        }

        c.Controls.Add(Theme.MakeLabel("数据位置", bold: true));
        c.Controls.Add(new Label
        {
            Text = AppInfo.DataDirectory,
            ForeColor = Theme.TextMuted,
            Font = Theme.SmallFont,
            AutoSize = true,
            MaximumSize = new Size(720, 0),
            Margin = new Padding(0, 2, 0, 8)
        });

        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        var openData = Theme.MakeButton("打开数据目录");
        openData.Width = 120;
        openData.Click += (_, _) =>
        {
            try
            {
                AppInfo.EnsureDirectories();
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = AppInfo.DataDirectory,
                    UseShellExecute = true
                });
            }
            catch
            {
                // 忽略
            }
        };
        row.Controls.Add(openData);

        var openLog = Theme.MakeButton("打开运行日志");
        openLog.Width = 120;
        openLog.Click += (_, _) =>
        {
            try
            {
                AppInfo.EnsureDirectories();
                if (!File.Exists(AppInfo.AppLogPath))
                {
                    File.WriteAllText(AppInfo.AppLogPath, string.Empty);
                }

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = AppInfo.AppLogPath,
                    UseShellExecute = true
                });
            }
            catch
            {
                // 忽略
            }
        };
        row.Controls.Add(openLog);
        c.Controls.Add(row);

        root.Controls.Add(card);
    }
}

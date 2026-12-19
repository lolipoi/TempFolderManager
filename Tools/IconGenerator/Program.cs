using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;

namespace IconGenerator;

/// <summary>
/// 图标绘制与 ICO 打包。
///
/// 设计原则：扁平、简约、一眼能看懂。
///   - 主体永远是一个「文件夹」（Windows 用户对文件夹的既有认知）
///   - 右下角一个圆形徽章表达语义：时钟=临时/到期，加号=新建，列表=管理
///   - 小尺寸（16/20/24px）单独调整比例与笔画粗细，而不是把大图缩小，
///     否则细节会糊成一团
/// </summary>
internal static class Program
{
    // 设计稿基准画布（所有坐标都按 256 单位书写，再乘以缩放系数）
    private const float Base = 256f;

    private enum Badge
    {
        Clock,
        Plus,
        List
    }

    private static int Main(string[] args)
    {
        // 截图模式：用于验证窗口标题栏 / 任务栏实际显示的图标
        if (args.Length > 0 && args[0] == "--shot")
        {
            return Screenshot(args.Length > 1 ? args[1] : "shot.png");
        }

        // 右键菜单实测：显示桌面 → 呼出传统菜单 → 截图
        if (args.Length > 1 && args[0] == "--menu-shot")
        {
            return MenuScreenshot(args[1]);
        }

        // 裁剪放大：--crop <源图> <输出> <x> <y> <w> <h> [倍数]
        if (args.Length >= 7 && args[0] == "--crop")
        {
            return Crop(args[1], args[2],
                int.Parse(args[3]), int.Parse(args[4]), int.Parse(args[5]), int.Parse(args[6]),
                args.Length > 7 ? int.Parse(args[7]) : 4);
        }

        var outDir = args.Length > 0 ? args[0] : "out";
        Directory.CreateDirectory(outDir);

        var appSizes = new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        var menuSizes = new[] { 16, 20, 24, 32, 40, 48, 64 };

        WriteIco(Path.Combine(outDir, "app.ico"), appSizes, Badge.Clock, Color.FromArgb(37, 99, 235));
        WriteIco(Path.Combine(outDir, "menu-new.ico"), menuSizes, Badge.Plus, Color.FromArgb(22, 138, 74));
        WriteIco(Path.Combine(outDir, "menu-manage.ico"), menuSizes, Badge.List, Color.FromArgb(37, 99, 235));

        // 预览图（仅用于人工检查，不进入交付物）
        Render(256, Badge.Clock, Color.FromArgb(37, 99, 235)).Save(Path.Combine(outDir, "preview-app-256.png"), ImageFormat.Png);
        Render(256, Badge.Plus, Color.FromArgb(22, 138, 74)).Save(Path.Combine(outDir, "preview-new-256.png"), ImageFormat.Png);
        Render(256, Badge.List, Color.FromArgb(37, 99, 235)).Save(Path.Combine(outDir, "preview-manage-256.png"), ImageFormat.Png);

        BuildContactSheet(Path.Combine(outDir, "preview-sheet.png"));

        Console.WriteLine("图标已生成到：" + Path.GetFullPath(outDir));
        return 0;
    }

    /// <summary>全屏截图（仅供开发期人工核对界面与图标，不属于交付功能）。</summary>
    private static int Screenshot(string path)
    {
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        using var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
        }

        bmp.Save(path, ImageFormat.Png);
        Console.WriteLine($"截图已保存：{path}  {bounds.Width}x{bounds.Height}");
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, IntPtr dwExtraInfo);

    private const byte VK_LWIN = 0x5B;
    private const byte VK_D = 0x44;
    private const byte VK_F10 = 0x79;
    private const byte VK_SHIFT = 0x10;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private static void Tap(byte vk, params byte[] mods)
    {
        foreach (var m in mods)
        {
            keybd_event(m, 0, 0, IntPtr.Zero);
        }

        keybd_event(vk, 0, 0, IntPtr.Zero);
        keybd_event(vk, 0, KEYEVENTF_KEYUP, IntPtr.Zero);

        foreach (var m in mods.Reverse())
        {
            keybd_event(m, 0, KEYEVENTF_KEYUP, IntPtr.Zero);
        }
    }

    /// <summary>
    /// 呼出桌面传统右键菜单后截图，用于确认菜单项图标真实显示。
    /// Win+D 显示桌面并取得焦点，Shift+F10 呼出传统菜单（Win11 的「显示更多选项」）。
    /// </summary>
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, IntPtr dwExtraInfo);

    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;

    private static int MenuScreenshot(string path)
    {
        // 用 Shell.Application 最小化所有窗口，确保右键落在真正的桌面上
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is not null)
            {
                var shell = Activator.CreateInstance(shellType);
                shellType.InvokeMember("MinimizeAll", System.Reflection.BindingFlags.InvokeMethod,
                    null, shell, null);
            }
        }
        catch
        {
            // 失败则退回 Win+D
            Tap(VK_D, VK_LWIN);
        }

        Thread.Sleep(1500);

        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        // 桌面空白处：取屏幕中偏右下的位置，避开图标区与任务栏
        var cx = bounds.Width / 2 + 200;
        var cy = bounds.Height / 2 + 100;

        SetCursorPos(cx, cy);
        Thread.Sleep(300);
        mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, IntPtr.Zero);
        mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(1800);

        using var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
        }

        bmp.Save(path, ImageFormat.Png);
        Console.WriteLine($"菜单截图已保存：{path}");
        return 0;
    }

    /// <summary>裁剪并用最近邻放大，供人工核对小图标在屏幕上的真实像素。</summary>
    private static int Crop(string src, string dst, int x, int y, int w, int h, int zoom)
    {
        using var bmp = new Bitmap(src);
        var rect = Rectangle.Intersect(new Rectangle(x, y, w, h), new Rectangle(0, 0, bmp.Width, bmp.Height));
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            Console.WriteLine("裁剪区域超出图片范围");
            return 1;
        }

        using var part = bmp.Clone(rect, PixelFormat.Format32bppArgb);
        using var outBmp = new Bitmap(rect.Width * zoom, rect.Height * zoom, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(part, new Rectangle(0, 0, outBmp.Width, outBmp.Height));
        }

        outBmp.Save(dst, ImageFormat.Png);
        Console.WriteLine($"裁剪已保存：{dst}  {outBmp.Width}x{outBmp.Height}");
        return 0;
    }

    // ------------------------------------------------------------------
    // 绘制
    // ------------------------------------------------------------------

    private static Bitmap Render(int size, Badge badge, Color accent)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        var s = size / Base;
        // 极小尺寸（16/20px）下，徽章内部的符号已经无法分辨：
        // 去掉白色描边环、放大实心圆，只保留「文件夹 + 彩色圆点」这一层语义，
        // 符号细节交给 24px 及以上尺寸表达。
        var tiny = size <= 20;
        var small = size <= 24;

        DrawFolder(g, s, size);

        var (cx, cy, rOuter) = tiny
            ? (190f * s, 180f * s, 56f * s)
            : small
                ? (184f * s, 176f * s, 66f * s)
                : (182f * s, 172f * s, 64f * s);

        var ringWidth = tiny ? 0f : small ? Math.Max(1.4f, 8f * s) : Math.Max(2f, 10f * s);
        var rInner = rOuter - ringWidth;

        // 白色描边把徽章与文件夹分开，避免颜色糊在一起
        if (ringWidth > 0f)
        {
            using var white = new SolidBrush(Color.White);
            g.FillEllipse(white, cx - rOuter, cy - rOuter, rOuter * 2, rOuter * 2);
        }

        using (var fill = new SolidBrush(accent))
        {
            g.FillEllipse(fill, cx - rInner, cy - rInner, rInner * 2, rInner * 2);
        }

        // 16/20px：圆内只剩 2~3 像素，任何符号都会变成噪点，直接留纯色圆点
        if (!tiny)
        {
            switch (badge)
            {
                case Badge.Clock:
                    DrawClock(g, cx, cy, rInner, s, small);
                    break;
                case Badge.Plus:
                    DrawPlus(g, cx, cy, rInner, s, small);
                    break;
                case Badge.List:
                    DrawList(g, cx, cy, rInner, s, small);
                    break;
            }
        }

        return bmp;
    }

    /// <summary>文件夹主体：后层（深）+ 标签页 + 前层（浅，带轻微渐变）。</summary>
    private static void DrawFolder(Graphics g, float s, int size)
    {
        var dark = Color.FromArgb(214, 138, 0);
        var lightTop = Color.FromArgb(255, 214, 102);
        var lightBottom = Color.FromArgb(255, 184, 40);

        var radius = Math.Max(1f, 20f * s);

        // 后层文件夹背板（含左上角标签页）
        using (var back = new SolidBrush(dark))
        {
            using var tab = RoundedRect(18f * s, 40f * s, 112f * s, 76f * s, Math.Max(1f, 14f * s));
            g.FillPath(back, tab);

            using var body = RoundedRect(18f * s, 70f * s, 220f * s, 144f * s, radius);
            g.FillPath(back, body);
        }

        // 前层文件夹面板
        var frontRect = new RectangleF(18f * s, 104f * s, 220f * s, 110f * s);
        using (var path = RoundedRect(frontRect.X, frontRect.Y, frontRect.Width, frontRect.Height, radius))
        using (var brush = new LinearGradientBrush(frontRect, lightTop, lightBottom, LinearGradientMode.Vertical))
        {
            g.FillPath(brush, path);
        }

        // 小尺寸下加一条顶部分界线，让前后两层不至于混成一块
        if (size <= 32)
        {
            using var pen = new Pen(dark, Math.Max(1f, 3f * s));
            g.DrawLine(pen, 18f * s + radius * 0.6f, 104f * s, 238f * s - radius * 0.6f, 104f * s);
        }
    }

    /// <summary>时钟指针：竖直向上 + 指向右下，一眼能认出是「时间」。</summary>
    private static void DrawClock(Graphics g, float cx, float cy, float r, float s, bool small)
    {
        var width = Math.Max(small ? 1.9f : 1.8f, (small ? 17f : 9f) * s);
        using var pen = new Pen(Color.White, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        var len = r * 0.62f;
        g.DrawLine(pen, cx, cy, cx, cy - len);                       // 分针
        g.DrawLine(pen, cx, cy, cx + len * 0.62f, cy + len * 0.45f); // 时针
    }

    private static void DrawPlus(Graphics g, float cx, float cy, float r, float s, bool small)
    {
        var width = Math.Max(small ? 2.1f : 2f, (small ? 19f : 11f) * s);
        using var pen = new Pen(Color.White, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        var len = r * 0.58f;
        g.DrawLine(pen, cx - len, cy, cx + len, cy);
        g.DrawLine(pen, cx, cy - len, cx, cy + len);
    }

    private static void DrawList(Graphics g, float cx, float cy, float r, float s, bool small)
    {
        var width = Math.Max(small ? 1.7f : 1.6f, (small ? 14f : 8f) * s);
        using var pen = new Pen(Color.White, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        var half = r * 0.56f;
        var gap = r * 0.42f;
        g.DrawLine(pen, cx - half, cy - gap, cx + half, cy - gap);
        g.DrawLine(pen, cx - half, cy, cx + half, cy);
        g.DrawLine(pen, cx - half, cy + gap, cx + half, cy + gap);
    }

    private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        r = Math.Min(r, Math.Min(w, h) / 2f);
        var path = new GraphicsPath();
        var d = r * 2f;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // ------------------------------------------------------------------
    // ICO 打包（手写容器：小尺寸用 DIB 保证兼容性，大尺寸用 PNG）
    // ------------------------------------------------------------------

    private static void WriteIco(string path, int[] sizes, Badge badge, Color accent)
    {
        var entries = new List<(int Size, byte[] Data)>();

        foreach (var size in sizes)
        {
            using var bmp = Render(size, badge, accent);
            // 256 及以上用 PNG；其余用 DIB，兼容所有图标加载路径（包括传统右键菜单）
            entries.Add((size, size >= 128 ? EncodePng(bmp) : EncodeDib(bmp)));
        }

        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);

        bw.Write((ushort)0);                  // 保留
        bw.Write((ushort)1);                  // 类型：图标
        bw.Write((ushort)entries.Count);

        var offset = 6 + entries.Count * 16;
        foreach (var (size, data) in entries)
        {
            bw.Write((byte)(size >= 256 ? 0 : size)); // 宽度（256 记为 0）
            bw.Write((byte)(size >= 256 ? 0 : size)); // 高度
            bw.Write((byte)0);                        // 调色板数
            bw.Write((byte)0);                        // 保留
            bw.Write((ushort)1);                      // 颜色平面
            bw.Write((ushort)32);                     // 位深
            bw.Write(data.Length);
            bw.Write(offset);
            offset += data.Length;
        }

        foreach (var (_, data) in entries)
        {
            bw.Write(data);
        }
    }

    private static byte[] EncodePng(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    /// <summary>编码为 ICO 内的 DIB（BITMAPINFOHEADER + 自下而上 BGRA + AND 掩码）。</summary>
    private static byte[] EncodeDib(Bitmap bmp)
    {
        var w = bmp.Width;
        var h = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var pixels = new byte[w * h * 4];
        try
        {
            for (var y = 0; y < h; y++)
            {
                var src = IntPtr.Add(data.Scan0, y * data.Stride);
                System.Runtime.InteropServices.Marshal.Copy(src, pixels, y * w * 4, w * 4);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        // BITMAPINFOHEADER
        bw.Write(40);              // biSize
        bw.Write(w);               // biWidth
        bw.Write(h * 2);           // biHeight（图像 + 掩码）
        bw.Write((ushort)1);       // biPlanes
        bw.Write((ushort)32);      // biBitCount
        bw.Write(0);               // biCompression = BI_RGB
        bw.Write(w * h * 4);       // biSizeImage
        bw.Write(0);               // biXPelsPerMeter
        bw.Write(0);               // biYPelsPerMeter
        bw.Write(0);               // biClrUsed
        bw.Write(0);               // biClrImportant

        // 像素：自下而上，BGRA 顺序（Bitmap 内存本身即 BGRA）
        for (var y = h - 1; y >= 0; y--)
        {
            bw.Write(pixels, y * w * 4, w * 4);
        }

        // AND 掩码：全 0（透明度由 alpha 通道表达），每行按 4 字节对齐
        var maskRow = (w + 31) / 32 * 4;
        bw.Write(new byte[maskRow * h]);

        return ms.ToArray();
    }

    // ------------------------------------------------------------------
    // 预览拼图：按真实像素绘制后用「最近邻」整数倍放大，
    // 这样看到的是图标在小尺寸下的真实像素，而不是插值出来的假象。
    // 同时给出浅色 / 深色两种背景，因为右键菜单两者都会出现。
    // ------------------------------------------------------------------

    private static void BuildContactSheet(string path)
    {
        var items = new (string Title, Badge Badge, Color Accent, int[] Sizes)[]
        {
            ("app.ico", Badge.Clock, Color.FromArgb(37, 99, 235), new[] { 16, 20, 24, 32, 48, 64, 128, 256 }),
            ("menu-new.ico", Badge.Plus, Color.FromArgb(22, 138, 74), new[] { 16, 20, 24, 32, 48, 64 }),
            ("menu-manage.ico", Badge.List, Color.FromArgb(37, 99, 235), new[] { 16, 20, 24, 32, 48, 64 })
        };

        const int zoom = 4;          // 统一放大倍数
        const int pad = 16;
        const int labelH = 20;

        // 每行：标题 + 浅色条 + 深色条
        var rowH = labelH + 2 * (64 * zoom + pad);
        var width = pad + items.Max(i => i.Sizes.Length) * (64 * zoom + pad) + pad;
        var height = pad + items.Length * (rowH + pad);

        using var sheet = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.FromArgb(246, 247, 249));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        using var font = new Font("Consolas", 9F);
        using var textBrush = new SolidBrush(Color.FromArgb(60, 66, 74));
        using var lightBg = new SolidBrush(Color.White);
        using var darkBg = new SolidBrush(Color.FromArgb(32, 32, 36));

        var row = 0;
        foreach (var (title, badge, accent, sizes) in items)
        {
            var y0 = pad + row * (rowH + pad);
            g.DrawString(title + "（上：浅色背景　下：深色背景，放大 " + zoom + " 倍，最近邻）", font, textBrush, pad, y0);

            var x = pad;
            foreach (var size in sizes)
            {
                using var bmp = Render(size, badge, accent);

                // 小于 64px 的按 zoom 倍最近邻放大；更大的直接按比例缩到 64*zoom 观察
                var box = 64 * zoom;
                var scale = size <= 64 ? zoom : (double)box / size;

                foreach (var (bg, stripIndex) in new[] { (lightBg, 0), (darkBg, 1) })
                {
                    var sy = y0 + labelH + stripIndex * (box + pad);
                    g.FillRectangle(bg, x, sy, box, box);

                    var dw = (int)Math.Round(size * scale);
                    var dh = dw;
                    g.InterpolationMode = size <= 64 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(bmp, new Rectangle(x + (box - dw) / 2, sy + (box - dh) / 2, dw, dh));
                }

                g.DrawString(size + "px", font, textBrush, x + 4, y0 + labelH + box + pad + 2);
                x += box + pad;
            }

            row++;
        }

        sheet.Save(path, ImageFormat.Png);
    }
}

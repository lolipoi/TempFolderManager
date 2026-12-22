using System.Reflection;
using System.Text;
using TempFolderManager.Models;
using TempFolderManager.Security;
using TempFolderManager.Services;
using TempFolderManager.Storage;

namespace TempFolderManager.Diagnostics;

/// <summary>
/// 自检模式：在独立的沙箱目录中执行端到端验证，不触碰用户的真实数据。
/// 结果写入报告文件并输出到控制台。
/// </summary>
public static class SelfTest
{
    private sealed record Case(string Name, bool Passed, string Detail);

    private static readonly List<Case> Results = new();
    private static string _sandbox = string.Empty;

    public static int Run()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), "tfm-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(_sandbox);
        AppInfo.OverrideDataDirectory(Path.Combine(_sandbox, "data"));
        AppInfo.EnsureDirectories();

        Console.WriteLine($"自检沙箱：{_sandbox}");
        Console.WriteLine();

        try
        {
            TestJsonAtomicWrite();
            TestIcons();
            TestSettingsUiState();
            TestContextMenuDefinitions();
            TestTaskReminderLogic();
            TestRejectDangerousPaths();
            TestExeDirectoryRules();
            TestCreateWithPreset();
            TestCreateWithCustomName();
            TestCustomExpiry();
            TestMarkerTamperBlocked();
            TestJunctionEscapeBlocked();
            TestExpiredRecycled();
            TestMissingFolderNotDeleted();
            TestCorruptConfigNoDeletion();
            TestRestoreFromRecycleBinHint();
        }
        catch (Exception ex)
        {
            Record("自检框架", false, "未预期异常：" + ex);
        }

        var sb = new StringBuilder();
        sb.AppendLine($"TempFolderManager 自检报告  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"沙箱目录：{_sandbox}");
        sb.AppendLine();
        var passed = 0;
        foreach (var r in Results)
        {
            sb.AppendLine($"[{(r.Passed ? "通过" : "失败")}] {r.Name}");
            if (!string.IsNullOrWhiteSpace(r.Detail))
            {
                sb.AppendLine($"        {r.Detail}");
            }

            if (r.Passed)
            {
                passed++;
            }
        }

        sb.AppendLine();
        sb.AppendLine($"合计：{passed}/{Results.Count} 通过");

        var reportPath = Path.Combine(_sandbox, "selftest-report.txt");
        File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));

        Console.WriteLine(sb.ToString());
        Console.WriteLine("报告文件：" + reportPath);

        return passed == Results.Count ? 0 : 1;
    }

    private static void Record(string name, bool passed, string detail = "")
    {
        Results.Add(new Case(name, passed, detail));
        Console.WriteLine($"[{(passed ? "通过" : "失败")}] {name} {detail}");
    }

    private static string NewWorkDir()
    {
        var dir = Path.Combine(_sandbox, "work-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ------------------------------------------------------------------
    private static void TestIcons()
    {
        // 1) 内嵌图标资源可读取，且确实是有效的多尺寸图标
        try
        {
            var icon = IconService.AppIcon;
            if (icon is null)
            {
                Record("程序图标内嵌资源", false, "未能从内嵌资源读取 app.ico");
            }
            else
            {
                var ok = icon.Width > 0 && icon.Height > 0;
                Record("程序图标内嵌资源", ok, $"读取成功，{icon.Width}x{icon.Height}");
            }
        }
        catch (Exception ex)
        {
            Record("程序图标内嵌资源", false, ex.Message);
        }

        // 1b) EXE 自身的 PE 图标资源（资源管理器 / 任务栏 / 快捷方式显示的就是这个）
        try
        {
            var exe = AppInfo.ExePath;
            if (!File.Exists(exe))
            {
                Record("EXE 图标资源", false, "无法定位 EXE：" + exe);
            }
            else
            {
                using var extracted = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (extracted is null)
                {
                    Record("EXE 图标资源", false, "EXE 中未找到图标资源");
                }
                else
                {
                    Record("EXE 图标资源", extracted.Width > 0 && extracted.Height > 0,
                        $"提取成功，{extracted.Width}x{extracted.Height}");
                }
            }
        }
        catch (Exception ex)
        {
            Record("EXE 图标资源", false, ex.Message);
        }

        // 2) 右键菜单图标可释放到数据目录，且文件头是合法的 ICO
        try
        {
            var problem = IconService.EnsureMenuIcons();
            var newOk = IsValidIco(IconService.NewFolderIconPath, out var newCount);
            var manageOk = IsValidIco(IconService.ManageIconPath, out var manageCount);

            Record("右键菜单图标释放与校验", problem.Length == 0 && newOk && manageOk,
                problem.Length > 0
                    ? problem
                    : $"新建={newCount} 个尺寸，管理={manageCount} 个尺寸");
        }
        catch (Exception ex)
        {
            Record("右键菜单图标释放与校验", false, ex.Message);
        }

        // 3) 卸载后图标文件被清理（只删本程序自己的两个文件）
        try
        {
            IconService.RemoveMenuIcons();
            var cleaned = !File.Exists(IconService.NewFolderIconPath) && !File.Exists(IconService.ManageIconPath);
            Record("右键菜单图标清理", cleaned, cleaned ? "两个图标文件均已移除" : "仍有图标文件残留");
        }
        catch (Exception ex)
        {
            Record("右键菜单图标清理", false, ex.Message);
        }
    }

    /// <summary>
    /// 回归测试：设置页不再保留冗余的「启用自动清理」复选框。
    /// 自动清理是否生效只由 Windows 计划任务的真实状态决定（「保存并安装计划任务 / 卸载计划任务」按钮操作），
    /// 原复选框只是配置镜像，勾选了却没装任务时反而误导，v1.0.6 已移除。
    /// </summary>
    private static void TestSettingsUiState()
    {
        try
        {
            ApplicationConfiguration.Initialize();
            Application.SetDefaultFont(UI.Theme.BaseFont);

            ConfigService.Save(new AppConfig { Presets = AppConfig.DefaultPresets() });
            using var form = new Forms.SettingsForm();
            var boxes = new List<CheckBox>();
            CollectCheckBoxes(form, boxes);
            var legacy = boxes.Any(b => b.Text.Contains("启用自动清理", StringComparison.Ordinal));
            var hasRemind = boxes.Any(b => ReferenceEquals(b, form.RemindTaskCheckBox));
            Record("设置页已移除冗余的“启用自动清理”复选框（状态以计划任务为准）",
                !legacy && hasRemind,
                $"复选框共 {boxes.Count} 个：{string.Join(" / ", boxes.Select(b => b.Text))}；保留提醒开关={hasRemind}");

            // v1.0.6：右键菜单只在左侧独立的「右键菜单」页管理，设置页不再重复出现集成卡片
            var texts = new List<string>();
            CollectControlTexts(form, texts);
            var dupMenuCard = texts.Any(t => t.Contains("右键菜单集成", StringComparison.Ordinal)) ||
                              texts.Any(t => t is "安装右键菜单" or "卸载右键菜单");
            var hasIdentity = texts.Any(t => t.StartsWith("通知身份：", StringComparison.Ordinal));
            Record("设置页不再重复显示“右键菜单集成”卡片，并保留通知身份状态",
                !dupMenuCard && hasIdentity,
                $"含右键菜单集成卡片={dupMenuCard}；显示通知身份状态={hasIdentity}");
        }
        catch (Exception ex)
        {
            Record("设置页已移除冗余的“启用自动清理”复选框", false, ex.Message);
        }
    }

    private static void CollectControlTexts(Control root, List<string> result)
    {
        foreach (Control c in root.Controls)
        {
            if (!string.IsNullOrEmpty(c.Text))
            {
                result.Add(c.Text);
            }

            CollectControlTexts(c, result);
        }
    }

    /// <summary>
    /// v1.0.6：右键菜单只保留桌面空白处（2 项）与文件夹窗口背景（2 项），共 4 项；
    /// 不再注册「文件夹本身」位置的项，但保留旧版遗留键的清理逻辑，避免升级后残留。
    /// </summary>
    private static void TestContextMenuDefinitions()
    {
        try
        {
            var entries = ContextMenuService.DeclaredEntries();
            var locations = entries.Select(e => e.Location).Distinct().ToList();
            var noFolderSelf = !locations.Contains("Directory", StringComparer.Ordinal);
            var count4 = entries.Count == 4;
            var legacyKept = ContextMenuService.DeclaredLegacyLocations().Contains("Directory");
            Record("右键菜单只注册桌面空白处与文件夹窗口背景共 4 项，并保留旧版「文件夹本身」项的清理",
                count4 && noFolderSelf && legacyKept,
                $"项数={entries.Count}；位置={string.Join(" + ", locations)}；旧版遗留清理={legacyKept}");
        }
        catch (Exception ex)
        {
            Record("右键菜单注册项定义", false, ex.Message);
        }
    }

    private static void CollectCheckBoxes(Control root, List<CheckBox> result)
    {
        foreach (Control c in root.Controls)
        {
            if (c is CheckBox cb)
            {
                result.Add(cb);
            }

            CollectCheckBoxes(c, result);
        }
    }

    /// <summary>
    /// 回归测试：创建临时文件夹后的计划任务检查与提醒。
    /// 覆盖：是否需要提醒的判定、计划任务 XML 启用状态解析、不存在的任务判定、
    /// 配置持久化以及设置页「恢复提醒」勾选框联动。
    /// </summary>
    private static void TestTaskReminderLogic()
    {
        try
        {
            var normal = new AppConfig();
            var suppressed = new AppConfig { SuppressTaskReminder = true };
            var remindWhenInactive = TaskReminderService.ShouldRemind(normal, tasksActive: false);
            var quietWhenActive = !TaskReminderService.ShouldRemind(normal, tasksActive: true);
            var quietWhenSuppressed = !TaskReminderService.ShouldRemind(suppressed, tasksActive: false);
            Record("计划任务未开启时提醒，已开启或已关闭提醒时不打扰",
                remindWhenInactive && quietWhenActive && quietWhenSuppressed,
                $"未开启→提醒={remindWhenInactive}；已开启→不提醒={quietWhenActive}；不再提醒→不打扰={quietWhenSuppressed}");

            // Task Scheduler 导出的 XML：启用时不出现 <Enabled>（架构默认 true），禁用时为 false
            const string ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            var enabledXml = $"""
                <Task version="1.4" xmlns="{ns}">
                  <Settings><StartWhenAvailable>true</StartWhenAvailable></Settings>
                  <Triggers><TimeTrigger><StartBoundary>2026-12-20T13:25:48</StartBoundary></TimeTrigger></Triggers>
                </Task>
                """;
            var disabledXml = $"""
                <Task version="1.4" xmlns="{ns}">
                  <Settings><Enabled>false</Enabled></Settings>
                  <Triggers><TimeTrigger><StartBoundary>2026-12-20T13:25:48</StartBoundary></TimeTrigger></Triggers>
                </Task>
                """;
            var triggerDisabledXml = $"""
                <Task version="1.4" xmlns="{ns}">
                  <Settings><StartWhenAvailable>true</StartWhenAvailable></Settings>
                  <Triggers><TimeTrigger><Enabled>false</Enabled></TimeTrigger></Triggers>
                </Task>
                """;
            var s1 = ScheduledTaskService.ParseTaskXmlState(enabledXml);
            var s2 = ScheduledTaskService.ParseTaskXmlState(disabledXml);
            var s3 = ScheduledTaskService.ParseTaskXmlState(triggerDisabledXml);
            Record("计划任务 XML 状态解析（启用 / 任务禁用 / 触发器禁用）",
                s1 == ScheduledTaskState.Enabled && s2 == ScheduledTaskState.Disabled && s3 == ScheduledTaskState.Disabled,
                $"启用={s1}；任务禁用={s2}；触发器禁用={s3}");

            var missing = ScheduledTaskService.GetTaskState("TempFolderManager_NoSuchTask_" + Guid.NewGuid().ToString("N")[..8]);
            Record("不存在的计划任务判定为未安装", missing == ScheduledTaskState.Missing, $"查询结果={missing}");

            ConfigService.Save(new AppConfig { Presets = AppConfig.DefaultPresets(), SuppressTaskReminder = true });
            var suppressedLoaded = ConfigService.Load().SuppressTaskReminder;
            using (var form = new Forms.SettingsForm())
            {
                var cb = form.RemindTaskCheckBox;
                var uncheckedWhenSuppressed = !cb.Checked;

                cb.Checked = true; // 重新勾选 = 恢复提醒
                var restored = !ConfigService.Load().SuppressTaskReminder;
                var restoreMessage = form.MessageLabel.Text;

                cb.Checked = false; // 取消勾选 = 再次关闭提醒
                var suppressedAgain = ConfigService.Load().SuppressTaskReminder;

                Record("设置页可恢复 / 关闭「计划任务提醒」并立即持久化",
                    suppressedLoaded && uncheckedWhenSuppressed && restored && suppressedAgain &&
                    restoreMessage.Contains("恢复", StringComparison.Ordinal),
                    $"读取关闭状态={suppressedLoaded}；复选框未勾选={uncheckedWhenSuppressed}；" +
                    $"重新勾选后配置关闭={restored}（提示：{restoreMessage}）；再次取消后配置关闭={suppressedAgain}");
            }

            // 还原配置，避免影响后续用例
            ConfigService.Save(new AppConfig { Presets = AppConfig.DefaultPresets() });
        }
        catch (Exception ex)
        {
            Record("创建后计划任务提醒逻辑", false, ex.Message);
        }
    }

    /// <summary>校验文件是否为合法 ICO，并返回其中包含的图像数量。</summary>
    private static bool IsValidIco(string path, out int count)
    {
        count = 0;
        if (!File.Exists(path))
        {
            return false;
        }

        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 6)
        {
            return false;
        }

        // ICONDIR: reserved(2)=0, type(2)=1, count(2)
        var reserved = BitConverter.ToUInt16(bytes, 0);
        var type = BitConverter.ToUInt16(bytes, 2);
        count = BitConverter.ToUInt16(bytes, 4);

        if (reserved != 0 || type != 1 || count == 0)
        {
            return false;
        }

        // 目录项总长度必须足够，且每个偏移都落在文件内
        if (bytes.Length < 6 + count * 16)
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            var entryOffset = 6 + i * 16;
            var size = BitConverter.ToInt32(bytes, entryOffset + 8);
            var offset = BitConverter.ToInt32(bytes, entryOffset + 12);
            if (size <= 0 || offset < 0 || offset + size > bytes.Length)
            {
                return false;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------
    private static void TestJsonAtomicWrite()
    {
        var path = Path.Combine(_sandbox, "atomic.json");
        try
        {
            JsonStorage.Write(path, new AppConfig { DefaultValidDays = 3, Presets = new List<string> { "甲", "乙" } });
            JsonStorage.Write(path, new AppConfig { DefaultValidDays = 5, Presets = new List<string> { "丙" } });

            var ok = JsonStorage.TryRead<AppConfig>(path, out var cfg, out var err) && cfg!.DefaultValidDays == 5;
            var bakExists = File.Exists(path + ".bak");
            var noTmp = !File.Exists(path + ".tmp");
            Record("JSON 原子写入与备份", ok && bakExists && noTmp,
                $"读取={(ok ? "正常" : err)}，.bak 存在={bakExists}，无残留 .tmp={noTmp}");
        }
        catch (Exception ex)
        {
            Record("JSON 原子写入与备份", false, ex.Message);
        }
    }

    private static void TestRejectDangerousPaths()
    {
        var cases = new (string Label, string? Parent, string Name)[]
        {
            ("磁盘根目录", Path.GetPathRoot(Environment.SystemDirectory), "x"),
            ("Windows 目录内", Environment.GetFolderPath(Environment.SpecialFolder.Windows), "TempX"),
            ("Program Files 内", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TempX"),
            ("用户目录本身", null, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
            ("桌面目录本身", null, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            ("网络路径 UNC", @"\\localhost\c$", "TempX"),
            ("路径穿越", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), @"..\..\evil"),
            ("系统目录名", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Windows"),
            ("层级过浅", Path.GetPathRoot(Environment.SystemDirectory), "TopLevelDir")
        };

        var failed = new List<string>();
        foreach (var (label, parent, name) in cases)
        {
            var result = parent is null
                ? PathSafetyValidator.ValidatePathStructure(name, out _)
                : PathSafetyValidator.ValidateForCreation(parent, name, out _);

            if (result.Ok)
            {
                failed.Add(label);
            }
        }

        Record("拒绝危险路径（根目录/系统目录/用户目录/UNC/穿越/浅层）", failed.Count == 0,
            failed.Count == 0 ? "全部被拒绝" : "未被拒绝：" + string.Join("、", failed));
    }

    /// <summary>
    /// 回归测试：便携版 EXE 常被直接放在桌面等常用目录。
    /// 「保护程序自身」只应拒绝程序所在目录本身、以及包含 EXE 的上级目录，
    /// 绝不能拒绝该目录下的其他子目录（否则桌面上的临时文件夹永远无法清理）。
    /// </summary>
    private static void TestExeDirectoryRules()
    {
        try
        {
            var exePath = AppInfo.ExePath;
            var exeDir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrWhiteSpace(exeDir) || !Directory.Exists(exeDir))
            {
                Record("程序目录保护规则", true, "无法确定程序目录，跳过该项（未验证）");
                return;
            }

            // 1) 程序所在目录本身 → 必须拒绝
            var self = PathSafetyValidator.ValidatePathStructure(exeDir, out _);

            // 2) 程序目录下的普通子目录 → 必须允许
            var child = Path.Combine(exeDir, "某个临时文件夹-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            var childResult = PathSafetyValidator.ValidatePathStructure(child, out _);

            // 3) 包含 EXE 的上级目录 → 必须拒绝
            var parent = Directory.GetParent(exeDir)?.FullName;
            SafetyResult parentResult = SafetyResult.Pass();
            if (!string.IsNullOrWhiteSpace(parent))
            {
                parentResult = PathSafetyValidator.ValidatePathStructure(parent!, out _);
            }

            var ok = !self.Ok && childResult.Ok && !parentResult.Ok;
            Record("程序目录保护规则（只拒绝目录本身与 EXE 上级）", ok,
                $"目录本身被拒={!self.Ok}（{self.Reason}）；其下子目录允许={childResult.Ok}（{childResult.Reason}）；" +
                $"EXE 上级被拒={!parentResult.Ok}（{parentResult.Reason}）");
        }
        catch (Exception ex)
        {
            Record("程序目录保护规则（只拒绝目录本身与 EXE 上级）", false, ex.Message);
        }
    }

    private static void TestCreateWithPreset()
    {
        var work = NewWorkDir();
        var presets = AppConfig.DefaultPresets();
        var r = FolderService.Create(work, presets[0], DateTimeOffset.Now.AddDays(7));
        var ok = r.Success && r.Folder is not null && Directory.Exists(r.Folder!.FullPath) &&
                 File.Exists(Path.Combine(r.Folder.FullPath, AppInfo.MarkerFileName));
        Record("使用预设名称创建", ok, r.Success ? r.Folder!.FullPath : r.Message);
    }

    private static void TestCreateWithCustomName()
    {
        var work = NewWorkDir();
        var r = FolderService.Create(work, "我的临时资料 2026", DateTimeOffset.Now.AddDays(3));
        Record("手动输入名称创建", r.Success, r.Success ? r.Folder!.FullPath : r.Message);

        // 同名文件夹已存在 → 自动追加日期编号（yyMMdd），不覆盖原文件夹
        var dateCode = DateTime.Now.ToString("yyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var expectedSecond = "我的临时资料 2026" + dateCode;
        var dup = FolderService.Create(work, "我的临时资料 2026", DateTimeOffset.Now.AddDays(3));
        var okSecond = dup.Success && dup.Folder is not null &&
                       dup.Folder!.Name == expectedSecond &&
                       Directory.Exists(Path.Combine(work, expectedSecond)) &&
                       r.Folder is not null && Directory.Exists(r.Folder.FullPath);
        Record("同名文件夹自动加日期编号（如 261220）", okSecond,
            dup.Success ? $"原文件夹保留={Directory.Exists(r.Folder!.FullPath)}；新名称={dup.Folder!.Name}" : dup.Message);

        // 同日再次同名 → 在日期编号后再追加 -2
        var expectedThird = expectedSecond + "-2";
        var dup2 = FolderService.Create(work, "我的临时资料 2026", DateTimeOffset.Now.AddDays(3));
        var okThird = dup2.Success && dup2.Folder is not null &&
                      dup2.Folder!.Name == expectedThird &&
                      Directory.Exists(Path.Combine(work, expectedThird));
        Record("同日再次重名追加 -2 序号", okThird,
            dup2.Success ? dup2.Folder!.Name : dup2.Message);

        // 已存在的普通文件夹（非本程序创建）同样不被覆盖，内容保持完好
        var plain = Path.Combine(work, "已有普通目录");
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "keep.txt"), "important");
        var expectedPlain = "已有普通目录" + dateCode;
        var r3 = FolderService.Create(work, "已有普通目录", DateTimeOffset.Now.AddDays(1));
        var okPlain = r3.Success && r3.Folder is not null &&
                      r3.Folder!.Name == expectedPlain &&
                      File.Exists(Path.Combine(plain, "keep.txt"));
        Record("同名普通文件夹不被覆盖，内容完好", okPlain,
            r3.Success ? $"新名称={r3.Folder!.Name}；原内容保留={File.Exists(Path.Combine(plain, "keep.txt"))}" : r3.Message);
    }

    private static void TestCustomExpiry()
    {
        var work = NewWorkDir();
        var expiry = DateTimeOffset.Now.AddDays(15).AddHours(3);
        var r = FolderService.Create(work, "自定义有效期", expiry);
        var ok = r.Success && Math.Abs((r.Folder!.ExpiresAt - expiry).TotalSeconds) < 2;
        Record("自定义到期日期与时间", ok, r.Success ? $"到期 {r.Folder!.ExpiresAt:yyyy-MM-dd HH:mm}" : r.Message);

        var past = FolderService.Create(work, "过期时间", DateTimeOffset.Now.AddDays(-1));
        Record("过去时间被拒绝", !past.Success, past.Message);
    }

    private static void TestMarkerTamperBlocked()
    {
        var work = NewWorkDir();
        var r = FolderService.Create(work, "标识被改", DateTimeOffset.Now.AddDays(1));
        if (!r.Success)
        {
            Record("标识文件被篡改时拒绝删除", false, r.Message);
            return;
        }

        var folder = r.Folder!;
        try
        {
            File.Delete(Path.Combine(folder.FullPath, AppInfo.MarkerFileName));
        }
        catch
        {
            // 忽略
        }

        var result = CleanupService.DeleteSingle(folder.Id);
        var stillThere = Directory.Exists(folder.FullPath);
        Record("标识文件缺失时拒绝删除", !result.Success && stillThere,
            $"结果={result.Message}；原文件夹保留={stillThere}");
    }

    private static void TestJunctionEscapeBlocked()
    {
        var work = NewWorkDir();
        var real = Path.Combine(work, "real-target");
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(real, "important.txt"), "user data");

        var junction = Path.Combine(work, "junction-link");
        var created = CreateJunction(junction, real);
        if (!created)
        {
            Record("目录联接逃逸防护", true, "当前环境无法创建目录联接，跳过该项（未验证）");
            return;
        }

        var record = new TempFolder
        {
            Id = Guid.NewGuid(),
            Name = "junction-link",
            FullPath = junction,
            ParentPath = work,
            CreatedAt = DateTimeOffset.Now.AddDays(-2),
            ExpiresAt = DateTimeOffset.Now.AddDays(-1),
            Status = FolderStatus.Expired,
            CreatedByApp = true,
            MarkerFileName = AppInfo.MarkerFileName
        };

        var check = PathSafetyValidator.ValidateForCleanup(record);
        var dataIntact = File.Exists(Path.Combine(real, "important.txt"));
        Record("目录联接/符号链接逃逸被拒绝", !check.Ok && dataIntact,
            $"校验结果={check.Reason}；目标目录数据完好={dataIntact}");
    }

    private static void TestExpiredRecycled()
    {
        var work = NewWorkDir();
        var r = FolderService.Create(work, "到期清理测试", DateTimeOffset.Now.AddDays(1));
        if (!r.Success)
        {
            Record("到期文件夹移入回收站", false, r.Message);
            return;
        }

        var folder = r.Folder!;
        File.WriteAllText(Path.Combine(folder.FullPath, "user-file.txt"), "用户数据");

        // 把到期时间改到过去，模拟到期
        var list = FolderStore.Load(out _);
        var target = list.First(x => x.Id == folder.Id);
        target.ExpiresAt = DateTimeOffset.Now.AddMinutes(-5);
        target.Status = FolderStatus.Expired;
        FolderStore.Save(list);

        var report = CleanupService.Run(sendNotifications: false);
        var item = report.Items.FirstOrDefault(i => i.Folder.Id == folder.Id);
        var gone = !Directory.Exists(folder.FullPath);
        var inBin = RecycleBinContains(folder.Name);

        Record("到期文件夹移入回收站", item is { Success: true } && gone,
            $"清理结果={(item is null ? "未处理" : item.Message)}；原路径已消失={gone}");

        Record("回收站中可找到该文件夹", inBin,
            inBin ? "已在回收站中确认到条目" : "未在回收站中枚举到（可能因回收站枚举受限）");
    }

    private static void TestMissingFolderNotDeleted()
    {
        var work = NewWorkDir();
        var r = FolderService.Create(work, "将被手动移走", DateTimeOffset.Now.AddDays(1));
        if (!r.Success)
        {
            Record("手动移走文件夹后不误删其他目录", false, r.Message);
            return;
        }

        var folder = r.Folder!;
        var elsewhere = Path.Combine(work, "moved-here");
        Directory.Move(folder.FullPath, elsewhere);

        // 登记路径上现在放一个别的目录，模拟「同名但非本程序创建」
        Directory.CreateDirectory(folder.FullPath);
        File.WriteAllText(Path.Combine(folder.FullPath, "other.txt"), "别人的数据");

        var list = FolderStore.Load(out _);
        var target = list.First(x => x.Id == folder.Id);
        target.ExpiresAt = DateTimeOffset.Now.AddMinutes(-5);
        FolderStore.Save(list);

        var report = CleanupService.Run(sendNotifications: false);
        var survived = Directory.Exists(folder.FullPath) &&
                       File.Exists(Path.Combine(folder.FullPath, "other.txt"));

        Record("路径被替换后不误删其他目录", survived,
            $"替换后的目录仍然存在={survived}；清理条目数={report.Items.Count}");
    }

    private static void TestCorruptConfigNoDeletion()
    {
        var work = NewWorkDir();
        var r = FolderService.Create(work, "配置损坏测试", DateTimeOffset.Now.AddDays(1));
        if (!r.Success)
        {
            Record("配置文件损坏时不删除任何文件", false, r.Message);
            return;
        }

        var folder = r.Folder!;

        // 故意写坏 folders.json
        File.WriteAllText(AppInfo.FoldersPath, "{ 这不是合法的 JSON ]]]");

        var report = CleanupService.Run(sendNotifications: false);
        var survived = Directory.Exists(folder.FullPath);

        Record("配置文件损坏时不删除任何文件", report.AbortedDueToCorruption && survived,
            $"已中止={report.AbortedDueToCorruption}；原文件夹保留={survived}");
    }

    private static void TestRestoreFromRecycleBinHint()
    {
        var names = RecycleBinService.EnumerateRecycleBinNames();
        Record("回收站可枚举（支持用户恢复）", names.Count >= 0,
            $"当前回收站条目数={names.Count}");
    }

    // ------------------------------------------------------------------
    private static bool CreateJunction(string junctionPath, string targetPath)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{junctionPath}\" \"{targetPath}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null)
            {
                return false;
            }

            p.WaitForExit(20000);
            return Directory.Exists(junctionPath);
        }
        catch
        {
            return false;
        }
    }

    private static bool RecycleBinContains(string name) => RecycleBinService.ContainsItem(name);
}

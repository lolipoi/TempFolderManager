# TempFolderManager（临时文件夹管理器）

轻量的 Windows 临时文件夹管理工具：给「用完就删」的文件夹设一个有效期，到期后自动**移入回收站**（可随时还原），**永不永久删除**用户文件。

- 目标系统：Windows 10 / Windows 11（x64）
- 技术栈：C# + .NET 10 + WinForms，**零第三方 NuGet 依赖**
- 发布形式：Self-contained 单文件 EXE（约 53 MB），无需安装运行时，无需管理员权限
- 开源协议：[MIT](LICENSE)

---

## 功能特性

- **新建临时文件夹**：手动输入或点选预设名称，有效期可选 1 / 3 / 7 / 15 / 30 天、自定义天数或指定到期时间（默认 7 天），创建前即显示预计到期时间。若同名文件夹已存在，不覆盖也不报错，自动在名称后加日期编号（如 `临时资料261220`，同日再重复追加 `-2`、`-3`）。
- **文件夹管理**：列出名称、完整路径、创建时间、到期时间、剩余时间、状态和说明；支持提前删除（移入回收站）、编辑到期时间、续期、打开文件夹、复制路径、查看清理日志。列表支持 22px 自绘圆角勾选框、Ctrl / Shift 多选与「全选」，打开、复制路径、续期、修改有效期、提前删除、仅移除记录均可批量作用于所有勾选项。
- **自动清理**：设置页只有一个开关——启用后，登录 Windows 时立即检查一次，之后按间隔（默认 1 小时）循环执行；通过 Windows 任务计划程序运行，不常驻后台，注销 / 重启后依然生效。
- **原生 Toast 通知**：创建成功、自动清理成功 / 失败都有 Windows 系统通知，主程序未运行时也能弹出。
- **资源管理器右键菜单**：桌面和文件夹背景右键即可「新建临时文件夹」「管理临时文件夹」，一键安装 / 卸载，只写本程序自己的注册表键。
- **安全优先**：所有删除都经过严格校验（见[安全设计](#安全设计)），默认且唯一的删除方式是移入回收站。
- **界面**：简体中文，支持浅色 / 深色主题与 Per-Monitor V2 高 DPI。

---

## 下载与使用

从 [Releases](../../releases/latest) 下载 `TempFolderManager.exe`，放到任意目录双击运行即可（便携单文件）。

### 基本流程

1. **新建**：主窗口点「新建临时文件夹」（或桌面右键 →「显示更多选项」→「新建临时文件夹」），填写名称、选择有效期后确定，窗口关闭并弹出通知。
2. **管理**：主窗口进入「文件夹管理」，或右键「管理临时文件夹」。到期前可以续期、修改到期时间，也可以随时「提前删除」。多选可通过左侧勾选列、按住 Ctrl / Shift 点击行，或点顶部「全选」（也可在列表中按 Ctrl+A）；批量操作优先作用于已勾选项，未勾选时作用于高亮选中的行。
3. **集成**：
   - 「右键菜单」页 →「安装右键菜单」/「卸载右键菜单」
   - 「自动清理设置」页 → 设置清理间隔 →「保存并安装计划任务」/「卸载计划任务」

### 数据存放位置

全部位于 `%LocalAppData%\TempFolderManager\`：

| 文件 | 说明 |
| --- | --- |
| `config.json` | 用户设置、预设名称 |
| `folders.json` | 临时文件夹记录（原子写入 + `.bak` 备份） |
| `logs\cleanup-yyyyMMdd.log` | 自动清理日志 |
| `logs\app.log` | 程序运行日志 |
| `icons\` | 安装右键菜单时释放的菜单图标 |

---

## 图标

图标全部由仓库内的 `Tools/IconGenerator` 用 System.Drawing 矢量绘制生成，不依赖任何外部图片素材。

![图标预览（浅色 / 深色背景，按尺寸放大 4 倍）](docs/images/icon-preview.png)

| 文件 | 用途 | 造型 |
| --- | --- | --- |
| `TempFolderManager/Assets/app.ico` | 程序图标（EXE、窗口标题栏、任务栏、快捷方式） | 黄色文件夹 + 蓝色时钟徽章 |
| `TempFolderManager/Assets/menu-new.ico` | 右键菜单「新建临时文件夹」 | 黄色文件夹 + 绿色加号徽章 |
| `TempFolderManager/Assets/menu-manage.ico` | 右键菜单「管理临时文件夹」 | 黄色文件夹 + 蓝色列表徽章 |

设计要点：

- 主体始终是文件夹，符合 Windows 用户既有认知；语义全部由右下角徽章表达。
- **小尺寸单独绘制，不是把大图缩小**：16 / 20px 下徽章内部只剩 2~3 像素，因此去掉白色描边环与内部符号，只保留「文件夹 + 彩色圆点」；24px 起才绘制符号。
- ICO 内 128px 以下用 DIB、128px 及以上用 PNG，兼容传统右键菜单等所有图标加载路径。
- 每个尺寸都在浅色 / 深色背景下做过像素级检查。

重新生成图标：

```bash
dotnet run --project Tools/IconGenerator -c Release -- TempFolderManager/Assets
```

配色等参数在 `Tools/IconGenerator/Program.cs` 顶部常量中调整。

---

## 右键菜单集成

注册位置全部在 `HKEY_CURRENT_USER`，**不需要管理员权限**，只写入本程序自己的键，不覆盖其他软件的菜单。

| 位置 | 注册表路径 | 菜单项 |
| --- | --- | --- |
| 桌面空白处 | `Software\Classes\DesktopBackground\Shell` | 新建临时文件夹、管理临时文件夹 |
| 文件夹窗口背景 | `Software\Classes\Directory\Background\shell` | 新建临时文件夹、管理临时文件夹 |
| 文件夹本身 | `Software\Classes\Directory\shell` | 在此文件夹中新建临时文件夹 |

**Windows 11 限制（重要）**：Windows 11 的新式右键菜单只显示实现了 `IExplorerCommand` 的 Shell 扩展，该接口要求注册**进程内 COM 服务器（单独的 DLL）**，无法用单文件 EXE 承载。
因此本程序注册的是传统菜单项，在 Windows 11 中需要点击右键菜单的「**显示更多选项**」才能看到；在 Windows 10 中可直接显示。这是系统行为限制，不是实现缺陷。

**菜单图标**：安装时会自动把两个菜单图标释放到 `%LocalAppData%\TempFolderManager\icons\`，注册表的 `Icon` 值直接指向 `.ico` 文件（单文件 EXE 无法按索引引用多个内嵌图标）。释放失败时回退到 EXE 自带图标，卸载菜单时一并清理。

---

## 自动清理机制

- 通过 **Windows 任务计划程序** 实现，主程序不常驻后台。
- 设置页只有一个「启用自动清理」开关：启用即同时安装下面两个任务（登录后检查是自动清理的固定组成部分，不再单列开关）：
  - `TempFolderManager_AutoCleanup` — 每 N 小时（默认 1 小时）执行一次
  - `TempFolderManager_LogonCleanup` — 登录 Windows 后 1 分钟执行一次
- 两个任务均在当前用户下、以交互令牌（`InteractiveToken`）运行、`LeastPrivilege`，无需管理员权限。
- 任务动作：`TempFolderManager.exe --cleanup`，执行完毕自动退出。
- 主程序关闭、注销、重启均不影响清理。
- 优先通过任务 XML 注册（`StartWhenAvailable`、`MultipleInstancesPolicy=IgnoreNew`、不因电池停止），XML 方式失败时回退到 `schtasks` 命令行。

---

## 安全设计

所有删除操作都必须通过 `Security/PathSafetyValidator`，任何一项无法确认即判定为不安全、**保留文件**：

1. **只处理本程序登记过的记录**（`CreatedByApp` + 唯一 GUID）。
2. **标识文件校验**：创建时在文件夹内写入隐藏的 `.tfm-id.txt`（内容为记录 GUID）。清理前必须读取并匹配，缺失或不匹配一律拒绝删除（防止目录被替换）。
3. **拒绝危险路径**：磁盘根目录、各盘 `Users` 根、用户目录本身、桌面 / 文档 / 下载等本身、`Windows`、`Program Files`、`ProgramData`、`$Recycle.Bin`、`System Volume Information` 等；拒绝 UNC 网络路径、含 `..` 的穿越路径、层级过浅（盘符下一级）的路径；拒绝程序所在目录本身及其上级目录（其子目录允许，方便把 EXE 放在桌面使用）。
4. **符号链接 / 目录联接防护**：逐级检查 `ReparsePoint` 属性，并用 `GetFinalPathNameByHandle` 解析真实路径，要求与登记路径完全一致。
5. **回收站可用性预检**：卷类型必须是本地固定磁盘；`SHQueryRecycleBin` 必须成功；检查组策略 `NoRecycleFiles` 与卷级 `NukeOnDelete`；并先创建一个探测文件试回收，确认能进入回收站后才处理真实文件夹。
6. **删除前重新检查**路径存在性；记录不存在的路径不执行任何删除。
7. **配置损坏保护**：`folders.json` 解析失败时隔离为 `.corrupt-时间戳` 并**中止本次清理**，绝不猜测删除目标。
8. **回收站操作使用 Windows 原生 `IFileOperation`**（`FOF_ALLOWUNDO`），失败时保留原文件夹，**绝不降级为 `Directory.Delete` 永久删除**。删除后通过「原路径消失 + 回收站条目计数增加 / 回收站枚举命中」确认确实可恢复。
9. **日志不记录用户文件内容**，只记录路径、状态与错误原因。

> 说明：每次清理会在目标文件夹内写入一个极小的探测文件并送入回收站，因此回收站中会多出一条空文件记录，这是为保证「可恢复」而做的必要校验。

---

## 从源码构建

需要 .NET 10 SDK（Windows x64）。

```bash
# 构建
dotnet build TempFolderManager/TempFolderManager.csproj -c Release

# 发布独立单文件 EXE 到 dist/
dotnet publish TempFolderManager/TempFolderManager.csproj -c Release -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -o dist
```

产物：`dist/TempFolderManager.exe`（单文件，自带运行时）。也可以直接用 Visual Studio 打开 `TempFolderManager/TempFolderManager.sln`。

### 命令行参数

| 参数 | 作用 |
| --- | --- |
| （无） | 打开主窗口 |
| `--manage` | 打开主窗口并定位到「文件夹管理」 |
| `--create <目录>` | 在指定目录打开「新建临时文件夹」小窗口 |
| `--cleanup` | 执行一次清理检查后退出（计划任务调用） |
| `--delete <记录ID>` | 把指定记录移入回收站（与界面「提前删除」完全同一流程） |
| `--install-menu` / `--uninstall-menu` | 安装 / 卸载右键菜单 |
| `--install-task` / `--uninstall-task` | 安装 / 卸载自动清理计划任务 |
| `--test-notify` | 注册通知身份并发送一条测试 Toast |
| `--selftest` | 在沙箱目录中运行自检，不触碰真实数据 |
| `--e2e` | 端到端实测：在桌面创建并删除一个临时文件夹 |
| `--layouttest` | 布局自检：测量各页面内容高度，验证可滚动且无横向滚动条 |
| `--help` | 显示帮助 |

### 发布新版本

推送形如 `v1.0.0` 的标签会触发 [Release 工作流](.github/workflows/release.yml)，在 GitHub 托管的 Windows 运行器上自动构建并创建 Release（附带 `TempFolderManager.exe` 与 SHA256 校验文件）：

```bash
git tag v1.0.0
git push origin v1.0.0
```

---

## 仓库结构

```
.
├── TempFolderManager/              # 主程序（.NET 10 WinForms）
│   ├── TempFolderManager.sln       # Visual Studio 解决方案
│   ├── TempFolderManager.csproj    # 项目文件
│   ├── app.manifest                # asInvoker（不请求管理员）+ 长路径支持
│   ├── Program.cs                  # 入口与命令行模式分发
│   ├── AppInfo.cs                  # 常量与数据路径
│   ├── Models/
│   │   ├── TempFolder.cs           # 临时文件夹记录
│   │   └── AppConfig.cs            # 用户配置与预设名称
│   ├── Storage/
│   │   └── JsonStorage.cs          # 原子写入 + .bak 备份 + 损坏隔离
│   ├── Security/
│   │   └── PathSafetyValidator.cs  # 安全验证模块（所有删除必须经过）
│   ├── Native/
│   │   ├── PathNative.cs           # 真实路径解析、回收站查询
│   │   └── ShellInterop.cs         # IFileOperation / IShellItem / 快捷方式
│   ├── Services/
│   │   ├── FolderService.cs        # 创建、刷新、续期、改有效期
│   │   ├── ConfigService.cs        # config.json / folders.json 读写
│   │   ├── CleanupService.cs       # 自动清理与手动删除
│   │   ├── RecycleBinService.cs    # 回收站操作（IFileOperation）
│   │   ├── NotificationService.cs  # Windows Toast 通知
│   │   ├── ScheduledTaskService.cs # 任务计划程序
│   │   ├── ContextMenuService.cs   # 右键菜单注册表集成
│   │   ├── IconService.cs          # 图标资源读取与右键菜单图标释放
│   │   └── LogService.cs           # 运行日志与清理日志
│   ├── Assets/                     # 图标（由 Tools/IconGenerator 生成）
│   │   ├── app.ico
│   │   ├── menu-new.ico
│   │   └── menu-manage.ico
│   ├── UI/Theme.cs                 # 浅色 / 深色主题与控件样式
│   ├── Forms/                      # 主窗口、创建窗口、管理、设置、预设、关于
│   ├── Diagnostics/
│   │   ├── SelfTest.cs             # 沙箱自检（21 项）
│   │   └── LayoutTest.cs           # 页面布局 / 滚动自检
│   └── E2ETest.cs                  # 桌面端到端实测
├── Tools/IconGenerator/            # 图标生成器（矢量绘制 → ICO）
├── docs/images/                    # README 引用的图标预览图
├── .github/workflows/              # build.yml（构建）与 release.yml（发版）
├── LICENSE
└── README.md
```

---

## 测试记录

以下为 Windows 11 x64 实机记录（`--selftest` 沙箱 23/23 通过，另有 `--e2e`、`--layouttest` 与界面自动化点击验证）：

| # | 项目 | 结果 |
| --- | --- | --- |
| 1 | 创建临时文件夹 | 通过 |
| 2 | 使用预设名称创建 | 通过 |
| 3 | 手动输入名称创建 | 通过 |
| 4 | 自定义有效期（天数 / 指定日期时间） | 通过 |
| 5 | 同名文件夹自动追加日期编号（`名称261220`，再次重名 `-2`），不覆盖已有普通文件夹 | 通过 |
| 6 | 过期时间被拒绝 | 通过 |
| 7 | 危险路径全部被拒绝（根目录 / 系统目录 / 用户目录 / UNC / 穿越 / 浅层） | 通过 |
| 8 | 标识文件缺失时拒绝删除且原文件夹保留 | 通过 |
| 9 | 目录联接逃逸被拒绝，目标目录数据完好 | 通过 |
| 10 | 到期文件夹成功移入回收站 | 通过 |
| 11 | 回收站中可枚举到该文件夹（可恢复） | 通过 |
| 12 | 路径被替换 / 手动移走后不误删其他目录 | 通过 |
| 13 | 配置文件损坏时不删除任何文件 | 通过 |
| 14 | JSON 原子写入 + `.bak` 备份 + 无残留 `.tmp` | 通过 |
| 15 | 程序目录保护规则（只拒绝目录本身与上级，允许其下子目录） | 通过 |
| 16 | 右键菜单安装（5 项）与卸载（注册表验证） | 通过 |
| 17 | 计划任务安装（交互令牌、每小时）、手动触发执行、卸载 | 通过 |
| 18 | 关闭主程序后由计划任务完成清理（日志确认） | 通过 |
| 19 | Toast 通知身份注册 + 发送测试通知（API 调用成功） | 通过 |
| 20 | 主窗口与「新建临时文件夹」窗口可正常启动且响应 | 通过 |
| 21 | 发布的单文件 EXE 独立运行（自检 23/23 + `--cleanup` 退出码 0） | 通过 |
| 22 | EXE 放在桌面时，桌面上的临时文件夹可正常提前删除（`--e2e`） | 通过 |
| 23 | 设置页可纵向滚动、窄窗口下文字自动换行、无横向滚动条，且操作结果提示位于首屏可视区内（`--layouttest`） | 通过 |
| 24 | 程序图标内嵌资源可读取 | 通过 |
| 25 | EXE 图标资源（资源管理器 / 任务栏显示）可提取 | 通过 |
| 26 | 右键菜单图标释放到数据目录，且为合法多尺寸 ICO（各 7 个尺寸） | 通过 |
| 27 | 卸载右键菜单后图标文件被清理 | 通过 |
| 28 | 右键菜单中两个菜单项的图标实际显示（桌面右键截图确认） | 通过 |
| 29 | 窗口标题栏图标实际显示（启动截图确认） | 通过 |
| 30 | 设置页「启用自动清理」复选框状态与已保存配置一致（开启 / 关闭两种状态，`--selftest`） | 通过 |
| 31 | 在设置页点击「保存并安装计划任务」：任务真正安装（每小时 + 登录后），提示文字首屏可见，状态标签与底栏同步刷新 | 通过 |
| 32 | 在设置页点击「卸载计划任务」：任务被移除，状态标签与底栏同步为「未安装」 | 通过 |
| 33 | 创建窗口选中「自定义日期时间」时，默认到期值为约 1 小时后而非 7 天后（`--layouttest`） | 通过 |
| 34 | 设置页只有一个自动清理开关（登录后检查已并入），卡片内间隔说明行在窄窗口下不超出右边界（`--layouttest`） | 通过 |
| 35 | 创建窗口内容（含同名改名说明）完整落在可视区域内，不被裁切（`--layouttest`） | 通过 |
| 36 | 管理页表头选中态与普通态同色，不再出现蓝色高亮背景（`--layouttest`） | 通过 |
| 37 | 管理页支持多选与勾选列，「全选 / 取消全选」按钮切换全部勾选状态并更新汇总计数（`--layouttest`） | 通过 |
| 38 | 管理页勾选框为 22px 自绘圆角方框（选中主题色 + 白色对勾，悬停有反馈），单行点击勾选 / 取消勾选正常，行高 38px（`--layouttest`） | 通过 |

另在开发过程中复现并修复过以下问题，均已有对应回归用例：回收站操作进度回调返回值不可靠导致误报失败（已移除回调，改用「路径消失 + 回收站计数 / 枚举」确认）、`Reload()` 清空状态栏导致错误信息一闪而过、程序目录保护规则过严导致放在桌面的 EXE 无法删除桌面文件夹、设置页 `Dock=Fill` 导致内容不溢出而无法滚动、设置页「启用自动清理」复选框未按配置初始化导致点「保存并安装计划任务」反而走入卸载分支且提示落在页面底部看不见（v1.0.1 修复）、「自定义日期时间」默认值为「此刻 + 7 天」导致只改时间不改日期时误得一周后到期时间（v1.0.2 修复，默认改为约 1 小时后）、设置页「登录后检查」与「启用自动清理」两个复选框语义冗余（v1.0.3 合并为单一开关）、管理页选中行时表头出现默认蓝色高亮且列表仅能单选（v1.0.4 移除表头高亮、增加勾选列 / 多选 / 全选）、默认复选框过小且样式简陋（v1.0.5 改为 22px 自绘圆角方框 + 主题色对勾）。

### 尚未自动化、建议自行确认的场景

- **Toast 是否真正弹窗显示**：运行 `TempFolderManager.exe --test-notify` 观察右下角；若未出现，检查「设置 → 系统 → 通知」是否允许该应用及勿扰模式。
- **从回收站还原文件夹**：清理后打开回收站右键「还原」，确认内容完整。
- **重启后记录仍在**：创建若干文件夹 → 重启 → 打开管理窗口核对。
- **登录触发器实际触发**：重新登录 Windows 后查看 `logs\cleanup-*.log`。
- **深色主题、125% / 150% / 200% DPI 缩放下的逐页效果**。

---

## 已知限制

- 仅支持**本地固定磁盘**；网络路径、可移动磁盘不支持（无法保证回收站可用）。
- 目标文件夹内若有被其他程序占用的文件，回收站操作可能失败，此时保留原文件夹并记录原因。
- 单文件 EXE 约 53 MB（自带 .NET 运行时）；体积敏感可自行以框架依赖方式发布。
- Windows 11 右键菜单需在「显示更多选项」中看到（原因见上文）。

---

## 参与贡献

欢迎提交 Issue 和 Pull Request。改动安全相关逻辑（`Security/PathSafetyValidator.cs`、`Services/RecycleBinService.cs`、`Services/CleanupService.cs`）时，请确保 `--selftest` 全部通过并补充对应测试用例。

## 开源协议

[MIT](LICENSE) © 2026 TempFolderManager contributors

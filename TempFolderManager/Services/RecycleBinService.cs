using System.Reflection;
using System.Runtime.InteropServices;
using TempFolderManager.Native;
using TempFolderManager.Security;

namespace TempFolderManager.Services;

public sealed class RecycleResult
{
    public bool Success { get; init; }

    /// <summary>是否确认进入了回收站（而非被永久删除）。</summary>
    public bool ConfirmedRecycled { get; init; }

    public string Message { get; init; } = string.Empty;
}

/// <summary>
/// 回收站服务。唯一职责：把指定文件夹安全地移入 Windows 回收站。
/// 任何失败都保留原文件夹，绝不降级为永久删除。
/// </summary>
public static class RecycleBinService
{
    private sealed class Outcome
    {
        public int Hr = int.MinValue;
        public int PrimaryHr = int.MinValue;
        public bool Aborted;
        public bool UsedFallback;
        public string? Exception;
        public bool TimedOut;
    }

    /// <summary>
    /// 把文件夹移入回收站。必须在调用前通过 PathSafetyValidator.ValidateForCleanup。
    /// </summary>
    public static RecycleResult SendToRecycleBin(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || !Directory.Exists(fullPath))
        {
            return new RecycleResult { Success = false, Message = "文件夹不存在" };
        }

        var name = Path.GetFileName(fullPath);
        var root = Path.GetPathRoot(fullPath) ?? "C:\\";
        var before = QueryCount(root);

        var outcome = Execute(fullPath);
        if (outcome.TimedOut)
        {
            return new RecycleResult { Success = false, Message = "回收站操作超时，已保留原文件夹" };
        }

        if (outcome.Exception is not null)
        {
            return new RecycleResult { Success = false, Message = "回收站操作异常：" + outcome.Exception };
        }

        if (Directory.Exists(fullPath))
        {
            var extra = outcome.Aborted ? "（操作被中止）" : string.Empty;
            return new RecycleResult
            {
                Success = false,
                Message = $"移入回收站失败，原文件夹已保留：{DescribeHr(outcome.Hr)}{extra}"
            };
        }

        var after = QueryCount(root);
        var confirmed = after > before || ContainsItem(name);

        if (!confirmed)
        {
            return new RecycleResult
            {
                Success = false,
                ConfirmedRecycled = false,
                Message = "操作已完成但未能确认进入回收站，请检查回收站；无法保证可恢复"
            };
        }

        return new RecycleResult
        {
            Success = true,
            ConfirmedRecycled = true,
            Message = outcome.UsedFallback ? "已通过 SHFileOperation 移入回收站" : "已移入回收站"
        };
    }

    /// <summary>
    /// 探测某个目录下回收站是否真正可用：创建一个空的探测文件并尝试移入回收站。
    /// 探测文件由本程序创建，即使失败也可安全清除。
    /// </summary>
    public static bool Probe(string directory, out string reason)
    {
        reason = string.Empty;
        string? probePath = null;
        try
        {
            if (!Directory.Exists(directory))
            {
                reason = "目录不存在";
                return false;
            }

            var root = Path.GetPathRoot(directory) ?? "C:\\";
            var before = QueryCount(root);

            var probeName = ".tfm-probe-" + Guid.NewGuid().ToString("N") + ".tmp";
            probePath = Path.Combine(directory, probeName);
            File.WriteAllText(probePath, string.Empty);

            var outcome = Execute(probePath);
            if (outcome.TimedOut)
            {
                reason = "回收站探测超时";
                return false;
            }

            if (outcome.Exception is not null)
            {
                reason = "回收站探测异常：" + outcome.Exception;
                return false;
            }

            if (File.Exists(probePath))
            {
                reason = $"回收站不可用（{DescribeHr(outcome.Hr)}）";
                return false;
            }

            var after = QueryCount(root);
            var confirmed = after > before || ContainsItem(probeName);
            if (!confirmed)
            {
                reason = "回收站探测未确认可恢复";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            reason = "回收站探测失败：" + ex.Message;
            return false;
        }
        finally
        {
            if (probePath is not null && File.Exists(probePath))
            {
                try
                {
                    // 探测文件由本程序创建且内容为空，可安全清除
                    File.Delete(probePath);
                }
                catch
                {
                    // 忽略
                }
            }
        }
    }

    private static Outcome Execute(string path)
    {
        var outcome = new Outcome();
        var thread = new Thread(() =>
        {
            try
            {
                outcome.PrimaryHr = TryFileOperation(path, out outcome.Aborted);
                outcome.Hr = outcome.PrimaryHr;
                if (outcome.Hr != 0 || outcome.Aborted)
                {
                    // 主方案失败时尝试 SHFileOperation 备用方案（同样走回收站）
                    outcome.UsedFallback = true;
                    outcome.Hr = TryShFileOperation(path, out outcome.Aborted);
                    LogService.Info($"IFileOperation 主方案失败（0x{outcome.PrimaryHr:X8}），已改用 SHFileOperation");
                }
            }
            catch (Exception ex)
            {
                outcome.Exception = ex.GetType().Name + ": " + ex.Message;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromMinutes(10)))
        {
            outcome.TimedOut = true;
        }

        return outcome;
    }

    private static long QueryCount(string root)
    {
        try
        {
            return RecycleBinNative.Query(root, out var count, out _) ? count : -1;
        }
        catch
        {
            return -1;
        }
    }

    private static int TryFileOperation(string fullPath, out bool aborted)
    {
        aborted = false;
        IFileOperation? op = null;
        IShellItem? item = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ShellNative.CLSID_FileOperation);
            if (type is null)
            {
                return unchecked((int)0x80040154); // REGDB_E_CLASSNOTREG
            }

            op = (IFileOperation)Activator.CreateInstance(type)!;

            var flags = ShellNative.FOF_ALLOWUNDO | ShellNative.FOF_NOCONFIRMATION |
                        ShellNative.FOF_NOERRORUI | ShellNative.FOF_SILENT;
            var hr = op.SetOperationFlags(flags);
            if (hr != 0)
            {
                return hr;
            }

            op.SetProgressMessage("正在将临时文件夹移入回收站…");

            var iid = ShellNative.IID_IShellItem;
            hr = ShellNative.SHCreateItemFromParsingName(fullPath, IntPtr.Zero, ref iid, out item);
            if (hr != 0 || item is null)
            {
                return hr != 0 ? hr : unchecked((int)0x80004005);
            }

            // 不传入进度回调：确认逻辑完全基于「原路径消失 + 回收站计数/枚举」，
            // 避免手工 COM 声明的回调虚表带来的风险。
            hr = op.DeleteItem(item, null);
            if (hr != 0)
            {
                return hr;
            }

            hr = op.PerformOperations();
            if (hr != 0)
            {
                return hr;
            }

            op.GetAnyOperationsAborted(out aborted);
            return 0;
        }
        finally
        {
            if (item is not null && Marshal.IsComObject(item))
            {
                Marshal.FinalReleaseComObject(item);
            }

            if (op is not null && Marshal.IsComObject(op))
            {
                Marshal.FinalReleaseComObject(op);
            }
        }
    }

    private static int TryShFileOperation(string fullPath, out bool aborted)
    {
        aborted = false;
        var opStruct = new ShellNative.SHFILEOPSTRUCTW
        {
            hwnd = IntPtr.Zero,
            wFunc = ShellNative.FO_DELETE,
            pFrom = fullPath + "\0\0", // 需要以双 NUL 结尾
            pTo = null,
            fFlags = (ushort)(ShellNative.FOF_ALLOWUNDO | ShellNative.FOF_NOCONFIRMATION |
                              ShellNative.FOF_NOERRORUI | ShellNative.FOF_SILENT),
            fAnyOperationsAborted = false,
            hNameMappings = IntPtr.Zero,
            lpszProgressTitle = null
        };

        var result = ShellNative.SHFileOperationW(ref opStruct);
        aborted = opStruct.fAnyOperationsAborted;
        return result;
    }

    private static string DescribeHr(int hr)
    {
        if (hr == 0 || hr == int.MinValue)
        {
            return "未知原因";
        }

        return hr switch
        {
            unchecked((int)0x80070005) => "权限不足 (ACCESS_DENIED)",
            unchecked((int)0x80070020) => "文件或文件夹被占用 (SHARING_VIOLATION)",
            unchecked((int)0x80070003) => "路径不存在 (PATH_NOT_FOUND)",
            unchecked((int)0x80070011) => "目标位置为只读 (CANNOT_MAKE)",
            unchecked((int)0x80040154) => "系统不支持 IFileOperation 接口",
            unchecked((int)0x800700AA) => "资源不足 (ERROR_BUSY)",
            _ => $"错误码 0x{hr:X8}"
        };
    }

    /// <summary>回收站条目枚举（用于确认可恢复性）。</summary>
    public static bool ContainsItem(string name)
    {
        try
        {
            return EnumerateRecycleBinNames()
                .Any(n => n.Contains(name, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>通过 Shell.Application 枚举回收站（CSIDL_BITBUCKET = 0x0A）。</summary>
    public static List<string> EnumerateRecycleBinNames()
    {
        var names = new List<string>();
        var shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType is null)
        {
            return names;
        }

        object? shell = null;
        object? ns = null;
        object? items = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return names;
            }

            ns = shellType.InvokeMember("Namespace", BindingFlags.InvokeMethod, null, shell, new object[] { 0x0A });
            if (ns is null)
            {
                return names;
            }

            items = ns.GetType().InvokeMember("Items", BindingFlags.InvokeMethod, null, ns, null);
            if (items is null)
            {
                return names;
            }

            var itemsType = items.GetType();
            var countObj = itemsType.InvokeMember("Count", BindingFlags.GetProperty, null, items, null);
            var count = countObj is int i ? i : 0;
            for (var idx = 0; idx < count; idx++)
            {
                var item = itemsType.InvokeMember("Item", BindingFlags.InvokeMethod, null, items, new object[] { idx });
                if (item is null)
                {
                    continue;
                }

                var nm = item.GetType().InvokeMember("Name", BindingFlags.GetProperty, null, item, null) as string;
                if (!string.IsNullOrEmpty(nm))
                {
                    names.Add(nm!);
                }
            }
        }
        catch
        {
            // 枚举失败不影响主流程
        }
        finally
        {
            foreach (var o in new[] { items, ns, shell })
            {
                if (o is not null && Marshal.IsComObject(o))
                {
                    Marshal.FinalReleaseComObject(o);
                }
            }
        }

        return names;
    }
}

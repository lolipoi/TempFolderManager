using System.Runtime.InteropServices;
using System.Text;

namespace TempFolderManager.Native;

// ============================================================================
// IFileOperation / IShellItem / IFileOperationProgressSink 的手工 COM 声明。
// 优先使用 Windows 原生 IFileOperation 把文件夹移入回收站，绝不使用 Directory.Delete。
// ============================================================================

[ComImport]
[Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    [PreserveSig]
    int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);

    [PreserveSig]
    int GetParent(out IShellItem? ppsi);

    [PreserveSig]
    int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);

    [PreserveSig]
    int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);

    [PreserveSig]
    int Compare(IShellItem psi, uint hint, out int piOrder);
}

[ComImport]
[Guid("04B0F1A7-9490-44BC-8E1F-429FF4135525")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileOperationProgressSink
{
    [PreserveSig]
    int StartOperations();

    [PreserveSig]
    int FinishOperations(int hrResult);

    [PreserveSig]
    int PreRenameItem(uint dwFlags, IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);

    [PreserveSig]
    int PostRenameItem(uint dwFlags, IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName,
        int hrRename, IShellItem? psiNewlyCreated);

    [PreserveSig]
    int PreMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder,
        [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);

    [PreserveSig]
    int PostMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder,
        [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, int hrMove, IShellItem? psiNewlyCreated);

    [PreserveSig]
    int PreCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder,
        [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);

    [PreserveSig]
    int PostCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder,
        [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, int hrCopy, IShellItem? psiNewlyCreated);

    [PreserveSig]
    int PreDeleteItem(uint dwFlags, IShellItem psiItem);

    [PreserveSig]
    int PostDeleteItem(uint dwFlags, IShellItem psiItem, int hrDelete, IShellItem? psiNewlyCreated);

    [PreserveSig]
    int PreNewItem(uint dwFlags, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);

    [PreserveSig]
    int PostNewItem(uint dwFlags, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName,
        [MarshalAs(UnmanagedType.LPWStr)] string pszTemplateName, uint dwFileAttributes, int hrNew,
        IShellItem? psiNewItem);

    [PreserveSig]
    int UpdateProgress(uint iWorkTotal, uint iWorkSoFar);

    [PreserveSig]
    int ResetTimer();

    [PreserveSig]
    int PauseTimer();

    [PreserveSig]
    int ResumeTimer();
}

[ComImport]
[Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileOperation
{
    [PreserveSig]
    int Advise(IFileOperationProgressSink? pfops, out uint pdwCookie);

    [PreserveSig]
    int Unadvise(uint dwCookie);

    [PreserveSig]
    int SetOperationFlags(uint dwOperationFlags);

    [PreserveSig]
    int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);

    [PreserveSig]
    int SetProgressDialog(IntPtr popd);

    [PreserveSig]
    int SetProperties(IntPtr pproparray);

    [PreserveSig]
    int SetOwnerWindow(IntPtr hwndOwner);

    [PreserveSig]
    int ApplyPropertiesToItem(IShellItem psiItem);

    [PreserveSig]
    int ApplyPropertiesToItems(IntPtr punkItems);

    [PreserveSig]
    int RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName,
        IFileOperationProgressSink? pfopsItem);

    [PreserveSig]
    int RenameItems(IntPtr punkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);

    [PreserveSig]
    int MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder,
        [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IFileOperationProgressSink? pfopsItem);

    [PreserveSig]
    int MoveItems(IntPtr punkItems, IShellItem psiDestinationFolder);

    [PreserveSig]
    int CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder,
        [MarshalAs(UnmanagedType.LPWStr)] string pszCopyName, IFileOperationProgressSink? pfopsItem);

    [PreserveSig]
    int CopyItems(IntPtr punkItems, IShellItem psiDestinationFolder);

    [PreserveSig]
    int DeleteItem(IShellItem psiItem, IFileOperationProgressSink? pfopsItem);

    [PreserveSig]
    int DeleteItems(IntPtr punkItems);

    [PreserveSig]
    int NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes,
        [MarshalAs(UnmanagedType.LPWStr)] string pszName, [MarshalAs(UnmanagedType.LPWStr)] string pszTemplateName,
        IFileOperationProgressSink? pfopsItem);

    [PreserveSig]
    int PerformOperations();

    [PreserveSig]
    int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool pfAnyOperationsAborted);
}

internal static class ShellNative
{
    internal static readonly Guid CLSID_FileOperation = new("3AD05575-8857-4850-9277-11B85BDB8E09");
    internal static readonly Guid IID_IShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    // FILEOPERATION_FLAGS
    internal const uint FOF_SILENT = 0x0004;
    internal const uint FOF_NOCONFIRMATION = 0x0010;
    internal const uint FOF_ALLOWUNDO = 0x0040;
    internal const uint FOF_NOERRORUI = 0x0400;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    internal static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        out IShellItem? ppv);

    // ---- SHFileOperation（备用方案）----
    internal const int FO_DELETE = 0x0003;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern int SHFileOperationW(ref SHFILEOPSTRUCTW lpFileOp);
}

// ---------------------------------------------------------------------------
// 快捷方式（用于 Toast 通知的应用身份注册）
// ---------------------------------------------------------------------------

[ComImport]
[Guid("000214F9-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellLinkW
{
    [PreserveSig]
    int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);

    [PreserveSig]
    int GetIDList(out IntPtr ppidl);

    [PreserveSig]
    int SetIDList(IntPtr pidl);

    [PreserveSig]
    int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);

    [PreserveSig]
    int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

    [PreserveSig]
    int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);

    [PreserveSig]
    int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

    [PreserveSig]
    int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);

    [PreserveSig]
    int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

    [PreserveSig]
    int GetHotkey(out short pwHotkey);

    [PreserveSig]
    int SetHotkey(short wHotkey);

    [PreserveSig]
    int GetShowCmd(out int piShowCmd);

    [PreserveSig]
    int SetShowCmd(int iShowCmd);

    [PreserveSig]
    int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);

    [PreserveSig]
    int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);

    [PreserveSig]
    int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);

    [PreserveSig]
    int Resolve(IntPtr hwnd, uint fFlags);

    [PreserveSig]
    int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
}

[ComImport]
[Guid("0000010B-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPersistFile
{
    [PreserveSig]
    int GetClassID(out Guid pClassID);

    [PreserveSig]
    int IsDirty();

    [PreserveSig]
    int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);

    [PreserveSig]
    int Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);

    [PreserveSig]
    int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);

    [PreserveSig]
    int GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PROPERTYKEY
{
    public Guid fmtid;
    public uint pid;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PROPVARIANT
{
    public ushort vt;
    public ushort wReserved1;
    public ushort wReserved2;
    public ushort wReserved3;
    public IntPtr pwszVal;
    public IntPtr pUnused1;
    public IntPtr pUnused2;
}

[ComImport]
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    [PreserveSig]
    int GetCount(out uint cProps);

    [PreserveSig]
    int GetAt(uint iProp, out PROPERTYKEY pkey);

    [PreserveSig]
    int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);

    [PreserveSig]
    int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);

    [PreserveSig]
    int Commit();
}

internal static class ShellLinkFactory
{
    private static readonly Guid PKEY_AppUserModelID_fmtid = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    private const uint PKEY_AppUserModelID_pid = 5;
    private const ushort VT_LPWSTR = 31;

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCom
    {
    }

    /// <summary>创建带 AppUserModelID 的开始菜单快捷方式。</summary>
    public static bool CreateShortcut(string shortcutPath, string targetPath, string arguments, string description,
        string appUserModelId, out string error)
    {
        error = string.Empty;
        try
        {
            var dir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (File.Exists(shortcutPath))
            {
                File.Delete(shortcutPath);
            }

            var link = (IShellLinkW)Activator.CreateInstance(typeof(ShellLinkCom))!;
            try
            {
                link.SetPath(targetPath);
                link.SetArguments(arguments);
                link.SetDescription(description);
                link.SetWorkingDirectory(Path.GetDirectoryName(targetPath) ?? string.Empty);
                link.SetIconLocation(targetPath, 0);
                link.SetShowCmd(1); // SW_SHOWNORMAL

                if (!string.IsNullOrWhiteSpace(appUserModelId))
                {
                    var store = (IPropertyStore)link;
                    var key = new PROPERTYKEY { fmtid = PKEY_AppUserModelID_fmtid, pid = PKEY_AppUserModelID_pid };
                    var strPtr = Marshal.StringToCoTaskMemUni(appUserModelId);
                    try
                    {
                        var pv = new PROPVARIANT { vt = VT_LPWSTR, pwszVal = strPtr };
                        var hr = store.SetValue(ref key, ref pv);
                        if (hr != 0)
                        {
                            error = $"写入 AppUserModelID 失败 (0x{hr:X8})";
                        }

                        store.Commit();
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(strPtr);
                    }
                }

                var persist = (IPersistFile)link;
                var hrSave = persist.Save(shortcutPath, true);
                if (hrSave != 0)
                {
                    error = string.IsNullOrEmpty(error)
                        ? $"保存快捷方式失败 (0x{hrSave:X8})"
                        : error + $"；保存快捷方式失败 (0x{hrSave:X8})";
                    return false;
                }

                return true;
            }
            finally
            {
                Marshal.FinalReleaseComObject(link);
            }
        }
        catch (Exception ex)
        {
            error = "创建快捷方式异常：" + ex.Message;
            return false;
        }
    }
}

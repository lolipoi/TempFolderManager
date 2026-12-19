using System.Runtime.InteropServices;
using System.Text;

namespace TempFolderManager.Native;

/// <summary>路径解析与回收站查询所需的原生 API。</summary>
internal static class PathNative
{
    private const uint FILE_READ_ATTRIBUTES = 0x0080;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint FILE_SHARE_DELETE = 0x00000004;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FILE_NAME_NORMALIZED = 0x0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern IntPtr CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(
        IntPtr hFile,
        StringBuilder lpszFilePath,
        uint cchFilePath,
        uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// 解析目录的真实（最终）路径，用于识别符号链接 / 目录联接导致的删除目标逃逸。
    /// 失败返回 null（调用方应按「不安全」处理）。
    /// </summary>
    public static string? TryGetFinalPath(string path)
    {
        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = CreateFile(
                path,
                FILE_READ_ATTRIBUTES,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_BACKUP_SEMANTICS,
                IntPtr.Zero);

            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                return null;
            }

            var sb = new StringBuilder(1024);
            var len = GetFinalPathNameByHandle(handle, sb, (uint)sb.Capacity, FILE_NAME_NORMALIZED);
            if (len == 0 || len >= sb.Capacity)
            {
                return null;
            }

            var result = sb.ToString();
            if (result.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            {
                return @"\\" + result[8..];
            }

            if (result.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                return result[4..];
            }

            return result;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handle != IntPtr.Zero && handle != new IntPtr(-1))
            {
                CloseHandle(handle);
            }
        }
    }
}

/// <summary>SHQueryRecycleBin，用于确认目标卷确实具备回收站能力。</summary>
internal static class RecycleBinNative
{
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHQueryRecycleBinW(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    /// <summary>查询指定卷根目录的回收站信息。成功返回 true。</summary>
    public static bool Query(string rootPath, out long itemCount, out long size)
    {
        itemCount = 0;
        size = 0;
        try
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            var hr = SHQueryRecycleBinW(rootPath, ref info);
            if (hr != 0)
            {
                return false;
            }

            itemCount = info.i64NumItems;
            size = info.i64Size;
            return true;
        }
        catch
        {
            return false;
        }
    }
}

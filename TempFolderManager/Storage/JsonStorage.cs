using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TempFolderManager.Storage;

/// <summary>
/// JSON 持久化。所有写入均采用「临时文件 + 原子替换」，并保留 .bak 备份，
/// 程序异常退出或断电不会导致配置文件损坏。
/// </summary>
public static class JsonStorage
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly object FileLock = new();

    public static T? Read<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch
        {
            // 读取失败一律当作「无有效数据」，由调用方决定后续策略
            return null;
        }
    }

    /// <summary>
    /// 读取 JSON。返回是否成功读取到有效数据；失败时不会抛异常。
    /// </summary>
    public static bool TryRead<T>(string path, out T? value, out string error) where T : class
    {
        value = null;
        error = string.Empty;
        try
        {
            if (!File.Exists(path))
            {
                error = "文件不存在";
                return false;
            }

            var json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "文件内容为空";
                return false;
            }

            value = JsonSerializer.Deserialize<T>(json, Options);
            if (value is null)
            {
                error = "反序列化结果为空";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static void Write<T>(string path, T value)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(value, Options);
        var tmp = path + ".tmp";
        var bak = path + ".bak";

        lock (FileLock)
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var sw = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                sw.Write(json);
                sw.Flush();
                fs.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
            {
                try
                {
                    // File.Replace 为原子操作，同时生成 .bak 备份
                    File.Replace(tmp, path, bak, ignoreMetadataErrors: true);
                    return;
                }
                catch (Exception)
                {
                    // 部分文件系统不支持 Replace，退化为覆盖移动（仍然是单次原子重命名）
                    File.Move(tmp, path, overwrite: true);
                    return;
                }
            }

            File.Move(tmp, path, overwrite: true);
        }
    }

    /// <summary>
    /// 把损坏的文件改名为 .corrupt-时间戳，保留现场，避免下次覆盖。
    /// </summary>
    public static string? Quarantine(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var target = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            File.Move(path, target, overwrite: true);
            return target;
        }
        catch
        {
            return null;
        }
    }
}

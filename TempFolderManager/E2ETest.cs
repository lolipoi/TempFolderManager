using TempFolderManager.Services;

namespace TempFolderManager;

/// <summary>端到端实测：模拟「EXE 放在桌面、在桌面创建临时文件夹、然后提前删除」的真实场景。</summary>
internal static class E2ETest
{
    public static int Run()
    {
var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
Console.WriteLine("桌面目录：" + desktop);
Console.WriteLine("EXE 路径：" + AppInfo.ExePath);
Console.WriteLine();

var name = "TFM实测文件夹";
var target = Path.Combine(desktop, name);

if (Directory.Exists(target))
{
    Directory.Delete(target, true);
}

var created = FolderService.Create(desktop, name, DateTimeOffset.Now.AddDays(7));
Console.WriteLine($"[创建] {(created.Success ? "成功" : "失败")} {created.Message}");
if (!created.Success)
{
    return 1;
}

Console.WriteLine($"[创建] 路径={created.Folder!.FullPath}");
Console.WriteLine($"[创建] 标识文件存在={File.Exists(Path.Combine(target, AppInfo.MarkerFileName))}");

// 放入用户数据，确认回收后内容保留
File.WriteAllText(Path.Combine(target, "重要文件.txt"), "用户数据-必须保留");

Console.WriteLine();
Console.WriteLine("=== 执行提前删除（DeleteSingle，与界面同一流程）===");
var item = CleanupService.DeleteSingle(created.Folder.Id);
Console.WriteLine($"[删除] Success={item.Success}");
Console.WriteLine($"[删除] Message={item.Message}");
Console.WriteLine($"[删除] 原路径是否已消失={!Directory.Exists(target)}");
Console.WriteLine($"[删除] 回收站中能否找到={RecycleBinService.ContainsItem(name)}");

Console.WriteLine();
Console.WriteLine("=== 记录状态 ===");
var after = FolderService.GetAll().FirstOrDefault(f => f.Id == created.Folder.Id);
Console.WriteLine($"状态={after?.Status}，RecycledAt={after?.RecycledAt}");

return item.Success ? 0 : 1;
    }
}

using System.ServiceProcess;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

public sealed partial class CleanupItem : ObservableObject
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string Glyph { get; init; }
    public bool DefaultChecked { get; init; } = true;

    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private long _size = -1;
    [ObservableProperty] private int _fileCount;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _result = "";

    public string SizeText => Size < 0 ? "未扫描" : SystemInfoService.FormatBytes(Size);
    partial void OnSizeChanged(long value) => OnPropertyChanged(nameof(SizeText));
}

/// <summary>
/// 磁盘清理：先扫描显示可释放空间，再清理勾选的项目。被占用的文件会自动跳过；
/// 临时文件夹中 1 小时内修改过的文件不会删除，避免影响正在运行的安装程序。
/// </summary>
public static class CleanupService
{
    private static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    public static List<CleanupItem> CreateItems() => new()
    {
        new() { Id = "user_temp", Title = "用户临时文件", Description = "%TEMP% 中程序遗留的临时文件", Glyph = Glyphs.Delete },
        new() { Id = "sys_temp", Title = "系统临时文件", Description = @"C:\Windows\Temp 中的临时文件", Glyph = Glyphs.Delete },
        new() { Id = "wu_cache", Title = "Windows 更新缓存", Description = "已安装更新的下载包（SoftwareDistribution\\Download），清理时会暂时停止更新服务", Glyph = Glyphs.Sync },
        new() { Id = "recycle", Title = "回收站", Description = "清空所有磁盘的回收站，删除后无法找回", Glyph = Glyphs.Delete },
        new() { Id = "thumbs", Title = "缩略图缓存", Description = "图片 / 视频缩略图数据库，会在浏览时自动重建", Glyph = Glyphs.Library },
        new() { Id = "do_cache", Title = "传递优化缓存", Description = "Windows 更新与商店应用的 P2P 分发缓存", Glyph = Glyphs.Network },
        new() { Id = "wer", Title = "错误报告", Description = "Windows 错误报告（WER）存档与队列", Glyph = Glyphs.Warning },
        new() { Id = "dumps", Title = "系统内存转储", Description = "蓝屏时生成的 MEMORY.DMP 与 Minidump，排查蓝屏需要时请勿清理", Glyph = Glyphs.Error, DefaultChecked = false },
        new() { Id = "browser", Title = "Edge / Chrome 网页缓存", Description = "浏览器磁盘缓存（不含密码、Cookie 与历史记录），浏览器运行中的文件会跳过", Glyph = Glyphs.Globe, DefaultChecked = false },
    };

    private static IEnumerable<string> Paths(string id)
    {
        switch (id)
        {
            case "user_temp": yield return Path.GetTempPath(); break;
            case "sys_temp": yield return Path.Combine(Win, "Temp"); break;
            case "wu_cache": yield return Path.Combine(Win, "SoftwareDistribution", "Download"); break;
            case "do_cache": yield return Path.Combine(Win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"); break;
            case "wer":
                yield return Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportArchive");
                yield return Path.Combine(ProgramData, @"Microsoft\Windows\WER\ReportQueue");
                yield return Path.Combine(Local, @"Microsoft\Windows\WER\ReportArchive");
                yield return Path.Combine(Local, @"Microsoft\Windows\WER\ReportQueue");
                break;
            case "dumps":
                yield return Path.Combine(Win, "Minidump");
                break;
            case "browser":
                foreach (var root in new[] { Path.Combine(Local, @"Microsoft\Edge\User Data"), Path.Combine(Local, @"Google\Chrome\User Data") })
                {
                    if (!Directory.Exists(root)) continue;
                    foreach (var profile in SafeDirs(root).Where(d =>
                                 Path.GetFileName(d) is "Default" || Path.GetFileName(d).StartsWith("Profile ")))
                    {
                        yield return Path.Combine(profile, "Cache");
                        yield return Path.Combine(profile, "Code Cache");
                        yield return Path.Combine(profile, "GPUCache");
                    }
                }
                break;
        }
    }

    private static IEnumerable<string> Files(string id)
    {
        switch (id)
        {
            case "thumbs":
                var dir = Path.Combine(Local, @"Microsoft\Windows\Explorer");
                if (Directory.Exists(dir))
                    foreach (var f in SafeFiles(dir, "thumbcache_*.db", false)) yield return f;
                break;
            case "dumps":
                var dmp = Path.Combine(Win, "MEMORY.DMP");
                if (File.Exists(dmp)) yield return dmp;
                break;
        }
    }

    private static readonly System.IO.EnumerationOptions Recursive = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
    };

    private static readonly System.IO.EnumerationOptions TopOnly = new()
    {
        RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
    };

    private static IEnumerable<string> SafeFiles(string dir, string pattern = "*", bool recursive = true)
    {
        try { return Directory.EnumerateFiles(dir, pattern, recursive ? Recursive : TopOnly).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir, "*", TopOnly).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    private static bool SkipRecent(string id) => id is "user_temp" or "sys_temp";

    private static IEnumerable<string> AllFiles(string id)
    {
        foreach (var p in Paths(id).Where(Directory.Exists))
            foreach (var f in SafeFiles(p)) yield return f;
        foreach (var f in Files(id)) yield return f;
    }

    public static async Task ScanAsync(CleanupItem item, CancellationToken ct = default)
    {
        item.IsScanning = true;
        try
        {
            if (item.Id == "recycle")
            {
                var info = new Native.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.SHQUERYRBINFO>() };
                Native.SHQueryRecycleBin(null, ref info);
                item.Size = info.i64Size;
                item.FileCount = (int)info.i64NumItems;
                return;
            }
            var (size, count) = await Task.Run(() =>
            {
                long s = 0;
                var c = 0;
                var cutoff = DateTime.Now.AddHours(-1);
                foreach (var f in AllFiles(item.Id))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var fi = new FileInfo(f);
                        if (SkipRecent(item.Id) && fi.LastWriteTime > cutoff) continue;
                        s += fi.Length;
                        c++;
                    }
                    catch { }
                }
                return (s, c);
            }, ct);
            item.Size = size;
            item.FileCount = count;
        }
        finally
        {
            item.IsScanning = false;
        }
    }

    public static async Task<long> CleanAsync(CleanupItem item)
    {
        item.IsScanning = true;
        try
        {
            long freed;
            switch (item.Id)
            {
                case "recycle":
                    var before = item.Size < 0 ? 0 : item.Size;
                    Native.SHEmptyRecycleBin(IntPtr.Zero, null,
                        Native.SHERB_NOCONFIRMATION | Native.SHERB_NOPROGRESSUI | Native.SHERB_NOSOUND);
                    freed = before;
                    break;
                case "wu_cache":
                    freed = await WithServicesStoppedAsync(new[] { "wuauserv", "bits", "UsoSvc" }, () => DeleteFilesAsync(item.Id));
                    break;
                case "do_cache":
                    var r = await ProcessRunner.PowerShellAsync("try { Delete-DeliveryOptimizationCache -Force -ErrorAction Stop; 'OK' } catch { 'ERR' }", 120_000);
                    freed = r.StdOut.Contains("OK") ? Math.Max(item.Size, 0) : await DeleteFilesAsync(item.Id);
                    break;
                default:
                    freed = await DeleteFilesAsync(item.Id);
                    break;
            }
            item.Result = $"已释放 {SystemInfoService.FormatBytes(freed)}";
            Logger.Success($"磁盘清理 - {item.Title}：释放 {SystemInfoService.FormatBytes(freed)}");
            await ScanAsync(item);
            return freed;
        }
        finally
        {
            item.IsScanning = false;
        }
    }

    private static Task<long> DeleteFilesAsync(string id) => Task.Run(() =>
    {
        long freed = 0;
        var cutoff = DateTime.Now.AddHours(-1);
        foreach (var f in AllFiles(id).ToList())
        {
            try
            {
                var fi = new FileInfo(f);
                if (SkipRecent(id) && fi.LastWriteTime > cutoff) continue;
                var len = fi.Length;
                if (fi.IsReadOnly) fi.IsReadOnly = false;
                fi.Delete();
                freed += len;
            }
            catch
            {
                // 正在使用的文件跳过
            }
        }
        // 清理空目录（保留根目录本身）
        foreach (var root in Paths(id).Where(Directory.Exists))
        {
            try
            {
                foreach (var d in Directory.EnumerateDirectories(root, "*", Recursive).OrderByDescending(d => d.Length).ToList())
                {
                    try
                    {
                        if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
                    }
                    catch { }
                }
            }
            catch { }
        }
        return freed;
    });

    private static async Task<long> WithServicesStoppedAsync(string[] names, Func<Task<long>> action)
    {
        var stopped = new List<string>();
        await Task.Run(() =>
        {
        foreach (var n in names)
        {
            try
            {
                using var sc = new ServiceController(n);
                if (sc.Status == ServiceControllerStatus.Running)
                {
                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                    stopped.Add(n);
                }
            }
            catch (Exception e)
            {
                Logger.Warn($"停止服务 {n} 失败：{e.Message}");
            }
        }
        });
        try
        {
            return await action();
        }
        finally
        {
            foreach (var n in stopped)
            {
                try
                {
                    using var sc = new ServiceController(n);
                    sc.Start();
                }
                catch { }
            }
        }
    }
}

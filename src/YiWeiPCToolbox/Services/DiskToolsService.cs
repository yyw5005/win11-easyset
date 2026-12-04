using System.Security.Cryptography;
using System.Text.Json;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

public sealed class PhysicalDiskInfo
{
    public string DeviceId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Media { get; set; } = "";
    public string Bus { get; set; } = "";
    public long Size { get; set; }
    public string Health { get; set; } = "";
    public string Op { get; set; } = "";
    public string? Serial { get; set; }
    public string? Firmware { get; set; }
    public double? Temp { get; set; }
    public double? TempMax { get; set; }
    public double? Wear { get; set; }
    public double? PowerOnHours { get; set; }
    public double? ReadErrors { get; set; }
    public double? WriteErrors { get; set; }
    public double? StartStop { get; set; }

    public string MediaText => Media switch { "SSD" => "固态硬盘", "HDD" => "机械硬盘", "SCM" => "存储级内存", _ => "未知类型" };
    public string HealthText => Health switch { "Healthy" => "健康", "Warning" => "警告", "Unhealthy" => "不健康", _ => "无法读取" };
    public string TempText => Temp is > 0 ? $"{Temp:0} °C" : "无法读取";
}

public sealed class DiskInfoDto
{
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public string Style { get; set; } = "";
    public long Size { get; set; }
    public bool Boot { get; set; }
    public bool System { get; set; }
}

public sealed class PartitionDto
{
    public int Disk { get; set; }
    public int Num { get; set; }
    public string? Letter { get; set; }
    public long Size { get; set; }
    public string? Type { get; set; }
    public string? Label { get; set; }
    public string? Fs { get; set; }
    public long? Free { get; set; }
    public bool Boot { get; set; }
    public bool System { get; set; }

    public string LetterText => string.IsNullOrWhiteSpace(Letter?.Trim('\0')) ? "" : Letter!.Trim('\0') + ":";
    public string TypeText => Type switch
    {
        "System" => "EFI 系统分区",
        "Reserved" => "保留分区（MSR）",
        "Recovery" => "恢复分区",
        "Basic" => "基本数据分区",
        "IFS" => "基本数据分区",
        "FAT32" => "FAT32 分区",
        _ => Type ?? "未知",
    };
}

public sealed record DiskSnapshot(List<PhysicalDiskInfo> Physical, List<DiskInfoDto> Disks, List<PartitionDto> Partitions);

public sealed record FileEntry(string Path, long Size, DateTime Modified)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}

public sealed record FolderSize(string Path, string Name, long Size, int Files, bool IsFilesBucket);

public sealed class DuplicateGroup
{
    public required string Hash { get; init; }
    public required long Size { get; init; }
    public required List<FileEntry> Files { get; init; }
    public long Wasted => Size * (Files.Count - 1);
}

/// <summary>
/// 磁盘工具（只读 + 安全操作）：磁盘与分区信息、健康状态与可靠性计数器、大文件查找、文件夹占用分析、重复文件查找、文件粉碎。
/// 不对分区表做任何写入。
/// </summary>
public static class DiskToolsService
{
    private static readonly EnumerationOptions Enum = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, ReturnSpecialDirectories = false,
    };

    public static async Task<DiskSnapshot> LoadDisksAsync()
    {
        const string script = """
            $pd = @(Get-PhysicalDisk -ErrorAction SilentlyContinue | ForEach-Object { $r = $null; try { $r = $_ | Get-StorageReliabilityCounter -ErrorAction Stop } catch {}
              [pscustomobject]@{ DeviceId=[string]$_.DeviceId; Name=$_.FriendlyName; Media=[string]$_.MediaType; Bus=[string]$_.BusType; Size=[int64]$_.Size;
                Health=[string]$_.HealthStatus; Op=(($_.OperationalStatus | ForEach-Object { [string]$_ }) -join ','); Serial=$_.SerialNumber; Firmware=$_.FirmwareVersion;
                Temp=$(if($r){$r.Temperature}); TempMax=$(if($r){$r.TemperatureMax}); Wear=$(if($r){$r.Wear}); PowerOnHours=$(if($r){$r.PowerOnHours});
                ReadErrors=$(if($r){$r.ReadErrorsTotal}); WriteErrors=$(if($r){$r.WriteErrorsTotal}); StartStop=$(if($r){$r.StartStopCycleCount}) } })
            $dk = @(Get-Disk -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{ Number=[int]$_.Number; Name=$_.FriendlyName; Style=[string]$_.PartitionStyle; Size=[int64]$_.Size; Boot=[bool]$_.IsBoot; System=[bool]$_.IsSystem } })
            $pt = @(Get-Partition -ErrorAction SilentlyContinue | ForEach-Object { $v = $null; try { $v = $_ | Get-Volume -ErrorAction Stop } catch {}
              [pscustomobject]@{ Disk=[int]$_.DiskNumber; Num=[int]$_.PartitionNumber; Letter=[string]$_.DriveLetter; Size=[int64]$_.Size; Type=[string]$_.Type;
                Label=$(if($v){$v.FileSystemLabel}); Fs=$(if($v){$v.FileSystem}); Free=$(if($v){[int64]$v.SizeRemaining}); Boot=[bool]$_.IsBoot; System=[bool]$_.IsSystem } })
            [pscustomobject]@{ Physical=$pd; Disks=$dk; Partitions=$pt } | ConvertTo-Json -Depth 4 -Compress
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 120_000);
        var json = r.StdOut.Trim();
        if (!json.StartsWith("{")) throw new FriendlyException("读取磁盘信息失败：" + ProcessRunner.Shorten(r.StdErr.Length > 0 ? r.StdErr : json));
        using var doc = JsonDocument.Parse(json);
        var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString };
        List<T> Read<T>(string name) => doc.RootElement.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Array ? e.Deserialize<List<T>>(opt) ?? new() : new();
        return new DiskSnapshot(Read<PhysicalDiskInfo>("Physical"), Read<DiskInfoDto>("Disks"), Read<PartitionDto>("Partitions"));
    }

    /// <summary>找出最大的 N 个文件。</summary>
    public static Task<List<FileEntry>> FindLargestAsync(string root, int top, long minSize, IProgress<(int Count, string Current)>? progress, CancellationToken ct) => Task.Run(() =>
    {
        var heap = new PriorityQueue<FileEntry, long>();
        var count = 0;
        foreach (var fi in new DirectoryInfo(root).EnumerateFiles("*", Enum))
        {
            ct.ThrowIfCancellationRequested();
            count++;
            long len;
            try { len = fi.Length; } catch { continue; }
            if (len < minSize) continue;
            if (heap.Count < top) heap.Enqueue(new FileEntry(fi.FullName, len, SafeTime(fi)), len);
            else if (heap.TryPeek(out _, out var smallest) && len > smallest)
            {
                heap.Dequeue();
                heap.Enqueue(new FileEntry(fi.FullName, len, SafeTime(fi)), len);
            }
            if (count % 2000 == 0) progress?.Report((count, fi.DirectoryName ?? ""));
        }
        progress?.Report((count, ""));
        var list = new List<FileEntry>();
        while (heap.Count > 0) list.Add(heap.Dequeue());
        list.Reverse();
        return list;
    }, ct);

    private static DateTime SafeTime(FileInfo fi)
    {
        try { return fi.LastWriteTime; } catch { return DateTime.MinValue; }
    }

    /// <summary>统计某个文件夹下每个子文件夹的总大小（递归），以及直属文件合计。</summary>
    public static Task<List<FolderSize>> FolderSizesAsync(string folder, IProgress<string>? progress, CancellationToken ct) => Task.Run(() =>
    {
        var result = new List<FolderSize>();
        var di = new DirectoryInfo(folder);
        IEnumerable<DirectoryInfo> subs;
        try { subs = di.EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).ToList(); }
        catch (Exception e) { throw new FriendlyException("无法读取该文件夹：" + e.Message); }
        foreach (var sub in subs)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(sub.FullName);
            long size = 0;
            var files = 0;
            try
            {
                foreach (var f in sub.EnumerateFiles("*", Enum))
                {
                    ct.ThrowIfCancellationRequested();
                    try { size += f.Length; files++; } catch { }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            result.Add(new FolderSize(sub.FullName, sub.Name, size, files, false));
        }
        long direct = 0;
        var directCount = 0;
        try
        {
            foreach (var f in di.EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true }))
            {
                try { direct += f.Length; directCount++; } catch { }
            }
        }
        catch { }
        if (directCount > 0) result.Add(new FolderSize(folder, "（此文件夹中的文件）", direct, directCount, true));
        return result.OrderByDescending(r => r.Size).ToList();
    }, ct);

    /// <summary>重复文件：先按大小分组，再比较前 64KB 的哈希，最后比较完整 SHA-256。</summary>
    public static Task<List<DuplicateGroup>> FindDuplicatesAsync(string root, long minSize, IProgress<string>? progress, CancellationToken ct) => Task.Run(() =>
    {
        var bySize = new Dictionary<long, List<FileEntry>>();
        var n = 0;
        foreach (var fi in new DirectoryInfo(root).EnumerateFiles("*", Enum))
        {
            ct.ThrowIfCancellationRequested();
            long len;
            try { len = fi.Length; } catch { continue; }
            if (len < minSize) continue;
            if (!bySize.TryGetValue(len, out var l)) bySize[len] = l = new List<FileEntry>();
            l.Add(new FileEntry(fi.FullName, len, SafeTime(fi)));
            if (++n % 2000 == 0) progress?.Report($"已扫描 {n} 个文件…");
        }
        var candidates = bySize.Values.Where(l => l.Count > 1).ToList();
        progress?.Report($"按大小找到 {candidates.Sum(c => c.Count)} 个候选文件，正在比较内容…");
        var groups = new List<DuplicateGroup>();
        var done = 0;
        foreach (var sameSize in candidates)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var partial in sameSize.GroupBy(f => HashFile(f.Path, 64 * 1024)).Where(g => g.Key != null && g.Count() > 1))
            {
                var fullGroups = sameSize.Count <= 1 ? Enumerable.Empty<IGrouping<string?, FileEntry>>()
                    : partial.GroupBy(f => f.Size <= 64 * 1024 ? partial.Key : HashFile(f.Path, long.MaxValue));
                foreach (var g in fullGroups.Where(g => g.Key != null && g.Count() > 1))
                    groups.Add(new DuplicateGroup { Hash = g.Key!, Size = g.First().Size, Files = g.OrderBy(f => f.Modified).ToList() });
            }
            if (++done % 20 == 0) progress?.Report($"正在比较内容… {done}/{candidates.Count}");
        }
        return groups.OrderByDescending(g => g.Wasted).ToList();
    }, ct);

    private static string? HashFile(string path, long maxBytes)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            using var sha = SHA256.Create();
            if (maxBytes == long.MaxValue) return Convert.ToHexString(sha.ComputeHash(fs));
            var buf = new byte[(int)Math.Min(maxBytes, fs.Length)];
            var read = 0;
            while (read < buf.Length)
            {
                var r = fs.Read(buf, read, buf.Length - read);
                if (r <= 0) break;
                read += r;
            }
            return Convert.ToHexString(sha.ComputeHash(buf, 0, read));
        }
        catch
        {
            return null;
        }
    }

    public static int Recycle(IEnumerable<string> paths) => NativeEx.MoveToRecycleBin(paths);

    /// <summary>
    /// 文件粉碎：用随机数据覆盖文件内容（passes 次）→ 截断 → 改为随机文件名 → 删除。
    /// 注意：固态硬盘的磨损均衡、文件系统日志、卷影副本等可能仍保留旧数据，无法保证 100% 不可恢复。
    /// </summary>
    public static Task<(int Ok, List<string> Errors)> ShredAsync(IReadOnlyList<string> paths, int passes, IProgress<string>? progress, CancellationToken ct) => Task.Run(() =>
    {
        var errors = new List<string>();
        var ok = 0;
        var files = new List<string>();
        var dirs = new List<string>();
        foreach (var p in paths)
        {
            if (File.Exists(p)) files.Add(p);
            else if (Directory.Exists(p))
            {
                dirs.Add(p);
                try { files.AddRange(Directory.EnumerateFiles(p, "*", Enum)); } catch (Exception e) { errors.Add($"{p}：{e.Message}"); }
            }
        }
        var buffer = new byte[1 << 20];
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"正在粉碎：{f}");
            try
            {
                File.SetAttributes(f, FileAttributes.Normal);
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough))
                {
                    var len = fs.Length;
                    for (var pass = 0; pass < passes; pass++)
                    {
                        fs.Position = 0;
                        long left = len;
                        while (left > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            var n = (int)Math.Min(buffer.Length, left);
                            RandomNumberGenerator.Fill(buffer.AsSpan(0, n));
                            fs.Write(buffer, 0, n);
                            left -= n;
                        }
                        fs.Flush(true);
                    }
                    fs.SetLength(0);
                    fs.Flush(true);
                }
                var renamed = Path.Combine(Path.GetDirectoryName(f)!, Path.GetRandomFileName());
                File.Move(f, renamed);
                File.Delete(renamed);
                ok++;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                errors.Add($"{f}：{e.Message}");
            }
        }
        foreach (var d in dirs.OrderByDescending(d => d.Length))
        {
            try { Directory.Delete(d, true); }
            catch (Exception e) { errors.Add($"{d}：{e.Message}"); }
        }
        Logger.Write(errors.Count == 0 ? LogLevel.Success : LogLevel.Warning, $"文件粉碎：成功 {ok} 个文件，失败 {errors.Count} 项");
        return (ok, errors);
    }, ct);
}

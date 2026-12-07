using System.Diagnostics;
using System.Net.NetworkInformation;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

public sealed class StaticSystemInfo
{
    public string OsName { get; init; } = "";
    public string DisplayVersion { get; init; } = "";
    public string Build { get; init; } = "";
    public string Edition { get; init; } = "";
    public string Activation { get; set; } = "正在查询…";
    public bool? Activated { get; set; }
    public string CpuName { get; init; } = "";
    public string CpuCores { get; init; } = "";
    public List<string> Gpus { get; init; } = new();
    public ulong TotalMemory { get; init; }
    public string ComputerName { get; init; } = Environment.MachineName;
    public string UserName { get; init; } = Environment.UserName;
    public string Board { get; init; } = "";
    public string InstallDate { get; init; } = "";
}

public sealed record DiskUsage(string Name, string Label, string Format, long Total, long Free)
{
    public long Used => Total - Free;
    public double Percent => Total == 0 ? 0 : Used * 100.0 / Total;
}

public sealed record LiveSample(double Cpu, double Memory, ulong MemUsed, ulong MemTotal, double? Gpu,
    TimeSpan Uptime, double NetDownBps, double NetUpBps);

/// <summary>系统概览数据：静态信息（一次性读取）与实时采样（CPU / 内存 / GPU / 网络）。</summary>
public sealed class SystemInfoService : IDisposable
{
    private const string Cv = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private ulong _lastIdle, _lastKernel, _lastUser;
    private List<PerformanceCounter>? _gpuCounters;
    private DateTime _gpuCountersAt;
    private volatile bool _gpuUnavailable;
    private double? _lastGpu;
    private long _lastRx, _lastTx;
    private DateTime _lastNetAt;

    public static StaticSystemInfo ReadStatic()
    {
        var build = RegistryHelper.GetString(Cv, "CurrentBuildNumber") ?? Environment.OSVersion.Version.Build.ToString();
        var ubr = RegistryHelper.GetDword(Cv, "UBR");
        var product = RegistryHelper.GetString(Cv, "ProductName") ?? "Windows";
        // Windows 11 的注册表 ProductName 仍写着 Windows 10，按内部版本号修正
        if (int.TryParse(build, out var b) && b >= 22000) product = product.Replace("Windows 10", "Windows 11");

        var gpus = Wmi.Query(@"root\CIMV2", "SELECT Name, DriverVersion FROM Win32_VideoController")
            .Select(d => Convert.ToString(d.GetValueOrDefault("Name"))?.Trim() ?? "")
            .Where(s => s.Length > 0 && !s.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)
                        && !s.Contains("Remote Display", StringComparison.OrdinalIgnoreCase))
            .Distinct().ToList();

        var cpuRows = Wmi.Query(@"root\CIMV2", "SELECT NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
        var cores = cpuRows.Sum(r => Convert.ToInt32(r.GetValueOrDefault("NumberOfCores") ?? 0));
        var board = Wmi.Query(@"root\CIMV2", "SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();

        var mem = new Native.MEMORYSTATUSEX();
        Native.GlobalMemoryStatusEx(mem);

        var installUnix = RegistryHelper.GetDword(Cv, "InstallDate");
        return new StaticSystemInfo
        {
            OsName = product,
            DisplayVersion = RegistryHelper.GetString(Cv, "DisplayVersion") ?? "",
            Build = ubr != null ? $"{build}.{ubr}" : build,
            Edition = RegistryHelper.GetString(Cv, "EditionID") ?? "",
            CpuName = (RegistryHelper.GetString(@"HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") ?? "无法读取").Trim(),
            CpuCores = cores > 0 ? $"{cores} 核 {Environment.ProcessorCount} 线程" : $"{Environment.ProcessorCount} 线程",
            Gpus = gpus.Count > 0 ? gpus : new List<string> { "无法读取" },
            TotalMemory = mem.ullTotalPhys,
            Board = board == null ? "" : $"{board.GetValueOrDefault("Manufacturer")} {board.GetValueOrDefault("Product")}".Trim(),
            InstallDate = installUnix is { } u and > 0 ? DateTimeOffset.FromUnixTimeSeconds((uint)u).LocalDateTime.ToString("yyyy-MM-dd") : "",
        };
    }

    /// <summary>查询激活状态（WMI 较慢，单独异步调用）。</summary>
    public static (bool? Activated, string Text) ReadActivation()
    {
        var rows = Wmi.Query(@"root\CIMV2",
            "SELECT LicenseStatus, Name FROM SoftwareLicensingProduct WHERE ApplicationID='55c92734-d682-4d71-983e-d6ec3f16059f' AND PartialProductKey IS NOT NULL",
            20000);
        if (rows.Count == 0) return (null, "无法查询");
        var status = rows.Select(r => Convert.ToInt32(r.GetValueOrDefault("LicenseStatus") ?? 0)).Max();
        return status switch
        {
            1 => (true, "已激活"),
            2 or 3 => (false, "宽限期"),
            5 => (false, "通知模式（未激活）"),
            6 => (false, "扩展宽限期"),
            _ => (false, "未激活"),
        };
    }

    public static List<DiskUsage> ReadDisks() =>
        DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d =>
            {
                try { return new DiskUsage(d.Name.TrimEnd('\\'), d.VolumeLabel, d.DriveFormat, d.TotalSize, d.TotalFreeSpace); }
                catch { return null; }
            })
            .Where(d => d != null).Cast<DiskUsage>().ToList();

    public LiveSample Sample()
    {
        // CPU：两次 GetSystemTimes 的差值
        double cpu = 0;
        if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var di = idle.Value - _lastIdle;
            var dk = kernel.Value - _lastKernel;
            var du = user.Value - _lastUser;
            var total = dk + du;
            if (_lastKernel != 0 && total > 0) cpu = Math.Clamp((total - di) * 100.0 / total, 0, 100);
            _lastIdle = idle.Value; _lastKernel = kernel.Value; _lastUser = user.Value;
        }

        var mem = new Native.MEMORYSTATUSEX();
        Native.GlobalMemoryStatusEx(mem);
        var used = mem.ullTotalPhys - mem.ullAvailPhys;

        var sample = new LiveSample(cpu, mem.dwMemoryLoad, used, mem.ullTotalPhys, SampleGpu(),
            TimeSpan.FromMilliseconds(Environment.TickCount64), 0, 0);
        return SampleNet(sample);
    }

    private LiveSample SampleNet(LiveSample s)
    {
        try
        {
            long rx = 0, tx = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var st = ni.GetIPStatistics();
                rx += st.BytesReceived;
                tx += st.BytesSent;
            }
            var now = DateTime.UtcNow;
            double down = 0, up = 0;
            if (_lastNetAt != default)
            {
                var sec = (now - _lastNetAt).TotalSeconds;
                if (sec > 0)
                {
                    down = Math.Max(0, (rx - _lastRx) / sec);
                    up = Math.Max(0, (tx - _lastTx) / sec);
                }
            }
            _lastRx = rx; _lastTx = tx; _lastNetAt = now;
            return s with { NetDownBps = down, NetUpBps = up };
        }
        catch
        {
            return s;
        }
    }

    private volatile List<PerformanceCounter>? _gpuPending;
    private volatile bool _gpuBuilding;

    /// <summary>
    /// GPU 占用：汇总「GPU Engine」性能计数器中 3D 引擎的利用率（与任务管理器口径一致）。
    /// v1.8.0 修复：枚举计数器实例（进程多时上百个）以前在界面线程上每 10 秒做一次，首页和悬浮监控会周期性卡顿；
    /// 现在放到后台线程重建，重建期间沿用上一次读数。
    /// </summary>
    private double? SampleGpu()
    {
        if (_gpuUnavailable) return null;
        try
        {
            // 后台已建好新的计数器：换上，旧的释放
            if (_gpuPending is { } fresh)
            {
                _gpuPending = null;
                _gpuCounters?.ForEach(c => c.Dispose());
                _gpuCounters = fresh;
                _gpuCountersAt = DateTime.UtcNow;
                return _lastGpu; // 新计数器第一次 NextValue 没有意义，下一秒再读
            }
            if (!_gpuBuilding && (_gpuCounters == null || (DateTime.UtcNow - _gpuCountersAt).TotalSeconds > 10))
            {
                _gpuBuilding = true;
                _gpuCountersAt = DateTime.UtcNow;
                _ = Task.Run(() =>
                {
                    try
                    {
                        var cat = new PerformanceCounterCategory("GPU Engine");
                        var list = cat.GetInstanceNames()
                            .Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase))
                            .Select(n => new PerformanceCounter("GPU Engine", "Utilization Percentage", n, true))
                            .ToList();
                        foreach (var c in list) { try { c.NextValue(); } catch { } }
                        _gpuPending = list;
                    }
                    catch
                    {
                        _gpuUnavailable = true;
                    }
                    finally { _gpuBuilding = false; }
                });
            }
            if (_gpuCounters == null) return _lastGpu;
            double sum = 0;
            foreach (var c in _gpuCounters)
            {
                try { sum += c.NextValue(); } catch { /* 进程已退出 */ }
            }
            _lastGpu = Math.Clamp(sum, 0, 100);
            return _lastGpu;
        }
        catch
        {
            _gpuUnavailable = true;
            return null;
        }
    }

    /// <summary>本机没有「GPU Engine」性能计数器（无法读取 GPU 占用）。</summary>
    public bool GpuUnavailable => _gpuUnavailable;

    public void Dispose()
    {
        _gpuCounters?.ForEach(c => c.Dispose());
        _gpuPending?.ForEach(c => c.Dispose());
    }

    public static string FormatBytes(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        var i = 0;
        while (bytes >= 1024 && i < units.Length - 1)
        {
            bytes /= 1024;
            i++;
        }
        return i == 0 ? $"{bytes:0} {units[i]}" : $"{bytes:0.#} {units[i]}";
    }

    public static string FormatUptime(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} 天 {t.Hours} 小时 {t.Minutes} 分" : $"{t.Hours} 小时 {t.Minutes} 分 {t.Seconds} 秒";
}

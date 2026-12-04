using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

public sealed partial class DnsPreset : ObservableObject
{
    public required string Name { get; init; }
    public required string Primary { get; init; }
    public string? Secondary { get; init; }
    public string Note { get; init; } = "";
    public bool IsDhcp => Primary == "dhcp";
    public string Servers => IsDhcp ? "由路由器 / DHCP 自动分配" : Secondary == null ? Primary : $"{Primary}  ·  {Secondary}";

    [ObservableProperty] private string _latency = "";
}

public sealed record AdapterInfo(string Id, string Name, string Description, string Type, string Ipv4, IReadOnlyList<string> Dns, bool IsDhcpDns)
{
    public string DnsText => Dns.Count == 0 ? "无" : string.Join(", ", Dns);
    public string Display => $"{Name}（{Type}）";
}

/// <summary>网络工具：刷新 DNS、重置 Winsock / TCP-IP、切换 DNS（记录原值可撤销）、DNS 延迟测试、hosts 管理。</summary>
public static class NetworkService
{
    public static readonly IReadOnlyList<DnsPreset> Presets = new[]
    {
        new DnsPreset { Name = "自动获取（DHCP）", Primary = "dhcp", Note = "恢复 Windows 默认" },
        new DnsPreset { Name = "阿里 AliDNS", Primary = "223.5.5.5", Secondary = "223.6.6.6", Note = "国内访问快" },
        new DnsPreset { Name = "腾讯 DNSPod", Primary = "119.29.29.29", Secondary = "182.254.116.116", Note = "国内访问快" },
        new DnsPreset { Name = "114 DNS", Primary = "114.114.114.114", Secondary = "114.114.115.115", Note = "国内老牌" },
        new DnsPreset { Name = "Cloudflare", Primary = "1.1.1.1", Secondary = "1.0.0.1", Note = "注重隐私" },
        new DnsPreset { Name = "Google", Primary = "8.8.8.8", Secondary = "8.8.4.4", Note = "海外访问" },
    };

    public static string HostsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");

    private static string Netsh => Path.Combine(ProcessRunner.System32, "netsh.exe");

    static NetworkService()
    {
        HistoryService.RegisterUndo("dns", async e =>
        {
            var name = e.Data["adapter"];
            if (e.Data["prevDhcp"] == "1") await SetDnsCoreAsync(name, null, null);
            else
            {
                var servers = e.Data["prev"].Split(',', StringSplitOptions.RemoveEmptyEntries);
                await SetDnsCoreAsync(name, servers.ElementAtOrDefault(0), servers.ElementAtOrDefault(1));
            }
        });
    }

    public static void EnsureRegistered() { }

    public static List<AdapterInfo> GetAdapters()
    {
        var list = new List<AdapterInfo>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            IPInterfaceProperties props;
            try { props = ni.GetIPProperties(); } catch { continue; }
            var ipv4 = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
            if (ipv4 == null) continue;
            var dns = props.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
            var ns = RegistryHelper.GetString($@"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{ni.Id}", "NameServer");
            var type = ni.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Wireless80211 => "无线",
                NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => "有线",
                _ => ni.NetworkInterfaceType.ToString(),
            };
            list.Add(new AdapterInfo(ni.Id, ni.Name, ni.Description, type, ipv4, dns, string.IsNullOrWhiteSpace(ns)));
        }
        return list;
    }

    public static async Task SetDnsAsync(AdapterInfo adapter, DnsPreset preset)
    {
        await SetDnsCoreAsync(adapter.Name, preset.IsDhcp ? null : preset.Primary, preset.Secondary);
        HistoryService.Add(new HistoryEntry
        {
            Kind = "dns", Title = $"DNS「{adapter.Name}」",
            FromLabel = adapter.IsDhcpDns ? "自动（DHCP）" : adapter.DnsText,
            ToLabel = preset.IsDhcp ? "自动（DHCP）" : preset.Servers.Replace("  ·  ", ", "),
            Data = { ["adapter"] = adapter.Name, ["prevDhcp"] = adapter.IsDhcpDns ? "1" : "0", ["prev"] = string.Join(",", adapter.Dns) },
        });
        await FlushDnsAsync();
        Logger.Success($"已将「{adapter.Name}」的 DNS 设为 {preset.Name}");
    }

    private static async Task SetDnsCoreAsync(string adapterName, string? primary, string? secondary)
    {
        var q = ProcessRunner.QuoteArg(adapterName);
        if (primary == null)
        {
            await ProcessRunner.RunCheckedAsync(Netsh, $"interface ipv4 set dnsservers name={q} source=dhcp", "恢复自动 DNS");
            return;
        }
        await ProcessRunner.RunCheckedAsync(Netsh, $"interface ipv4 set dnsservers name={q} source=static address={primary} register=primary validate=no", "设置首选 DNS");
        if (!string.IsNullOrEmpty(secondary))
            await ProcessRunner.RunCheckedAsync(Netsh, $"interface ipv4 add dnsservers name={q} address={secondary} index=2 validate=no", "设置备用 DNS");
    }

    public static async Task<string> FlushDnsAsync()
    {
        var r = await ProcessRunner.RunCheckedAsync(Path.Combine(ProcessRunner.System32, "ipconfig.exe"), "/flushdns", "刷新 DNS 缓存");
        Logger.Success("已刷新 DNS 解析缓存");
        return "DNS 解析缓存已刷新";
    }

    public static async Task<string> ResetWinsockAsync()
    {
        await ProcessRunner.RunCheckedAsync(Netsh, "winsock reset", "重置 Winsock");
        Logger.Success("已重置 Winsock 目录");
        return "Winsock 已重置，重启电脑后生效";
    }

    public static async Task<string> ResetTcpIpAsync()
    {
        var r = await ProcessRunner.RunAsync(Netsh, "int ip reset");
        // 部分条目「拒绝访问」属正常现象，不视为失败
        Logger.Success("已重置 TCP/IP 协议栈：" + ProcessRunner.Shorten(r.Combined, 120));
        return "TCP/IP 已重置，重启电脑后生效";
    }

    public static async Task<string> RenewIpAsync()
    {
        var ipconfig = Path.Combine(ProcessRunner.System32, "ipconfig.exe");
        await ProcessRunner.RunAsync(ipconfig, "/release", 60_000);
        await ProcessRunner.RunAsync(ipconfig, "/renew", 90_000);
        Logger.Success("已重新获取 IP 地址");
        return "已释放并重新获取 IP 地址";
    }

    public static async Task MeasureAsync(DnsPreset preset)
    {
        if (preset.IsDhcp) return;
        preset.Latency = "测试中…";
        try
        {
            using var ping = new Ping();
            var times = new List<long>();
            for (var i = 0; i < 3; i++)
            {
                var reply = await ping.SendPingAsync(preset.Primary, 1500);
                if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
            }
            preset.Latency = times.Count == 0 ? "超时" : $"{times.Average():0} ms";
        }
        catch
        {
            preset.Latency = "失败";
        }
    }

    // ---------------- hosts ----------------

    public static int CountHostsEntries()
    {
        try
        {
            return File.ReadAllLines(HostsPath)
                .Select(l => l.Trim())
                .Count(l => l.Length > 0 && !l.StartsWith('#'));
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>以记事本打开 hosts（本程序已是管理员，记事本继承管理员权限，可直接保存）。</summary>
    public static void OpenHostsInNotepad()
    {
        BackupHosts();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(ProcessRunner.System32, "notepad.exe"), $"\"{HostsPath}\"")
        { UseShellExecute = false });
    }

    public static string BackupHosts()
    {
        if (!File.Exists(HostsPath)) throw new FriendlyException("hosts 文件不存在。");
        var dst = Path.Combine(AppInfo.HostsBackupDir, $"hosts_{DateTime.Now:yyyyMMdd-HHmmss}.bak");
        File.Copy(HostsPath, dst, true);
        Logger.Info("已备份 hosts → " + dst);
        return dst;
    }

    public static async Task RestoreHostsAsync(string backupFile)
    {
        BackupHosts();
        RemoveReadOnly();
        File.Copy(backupFile, HostsPath, true);
        Logger.Success("已从备份还原 hosts：" + Path.GetFileName(backupFile));
        await FlushDnsAsync();
    }

    public static async Task ResetHostsAsync()
    {
        BackupHosts();
        RemoveReadOnly();
        const string content = """
            # Copyright (c) 1993-2009 Microsoft Corp.
            #
            # This is a sample HOSTS file used by Microsoft TCP/IP for Windows.
            #
            # localhost name resolution is handled within DNS itself.
            #	127.0.0.1       localhost
            #	::1             localhost

            """;
        await File.WriteAllTextAsync(HostsPath, content.Replace("\n", "\r\n"), new UTF8Encoding(false));
        Logger.Success("hosts 已重置为 Windows 默认内容（原文件已备份）");
        await FlushDnsAsync();
    }

    private static void RemoveReadOnly()
    {
        try
        {
            var fi = new FileInfo(HostsPath);
            if (fi.Exists && fi.IsReadOnly) fi.IsReadOnly = false;
        }
        catch (UnauthorizedAccessException e)
        {
            throw new FriendlyException("hosts 文件被安全软件锁定，请先在安全软件中解除 hosts 保护。", e);
        }
    }
}

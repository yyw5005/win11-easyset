using System.ServiceProcess;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

public enum StartMode { Auto, DelayedAuto, Manual, Disabled, Unknown }

public sealed record ServiceDef(string Name, string Title, string Impact, StartMode Default, StartMode Suggested,
    RiskLevel Risk = RiskLevel.Safe, string Group = "常规");

public sealed partial class ServiceItem : ObservableObject
{
    public required ServiceDef Def { get; init; }
    public string Name => Def.Name;
    public string Title => Def.Title;
    public string Impact => Def.Impact;
    public RiskLevel Risk => Def.Risk;
    public string Group => Def.Group;
    public string DefaultText => ServiceOptimizer.ModeText(Def.Default);
    public string SuggestedText => ServiceOptimizer.ModeText(Def.Suggested);

    [ObservableProperty] private StartMode _mode;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isInstalled = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isSelected;

    public bool IsDefault => Mode == Def.Default;
    public bool IsOptimized => Mode == Def.Suggested;
    partial void OnModeChanged(StartMode value)
    {
        OnPropertyChanged(nameof(IsDefault));
        OnPropertyChanged(nameof(IsOptimized));
        OnPropertyChanged(nameof(ModeIndex));
    }

    /// <summary>与下拉框绑定：0 自动 1 自动(延迟) 2 手动 3 禁用。</summary>
    public int ModeIndex => Mode switch
    {
        StartMode.Auto => 0,
        StartMode.DelayedAuto => 1,
        StartMode.Manual => 2,
        StartMode.Disabled => 3,
        _ => -1,
    };
}

/// <summary>
/// 服务优化：只列出公认「按需可关」的服务，并写明关闭的影响。修改通过 sc.exe config 完成，
/// 修改前的启动类型记录在操作历史中，可随时撤销或一键还原为 Windows 默认。
/// </summary>
public static class ServiceOptimizer
{
    public static readonly IReadOnlyList<ServiceDef> Catalog = new[]
    {
        new ServiceDef("DiagTrack", "Connected User Experiences and Telemetry（遥测）",
            "收集并上传诊断与使用数据。关闭后不影响日常使用，仅减少数据上传与后台占用。", StartMode.Auto, StartMode.Disabled, Group: "隐私"),
        new ServiceDef("dmwappushservice", "设备管理 WAP 推送消息路由",
            "配合遥测与 MDM 推送使用。家庭电脑关闭无影响；企业 MDM 管理的设备请保留。", StartMode.Manual, StartMode.Disabled, Group: "隐私"),
        new ServiceDef("WerSvc", "Windows 错误报告服务",
            "程序崩溃时收集并上传错误报告。关闭后不再生成 WER 报告，排查崩溃会少一份资料。", StartMode.Manual, StartMode.Disabled, Group: "隐私"),
        new ServiceDef("SysMain", "SysMain（超级预读）",
            "把常用程序预先加载到内存以加快启动。机械硬盘上建议保留；内存紧张或固态硬盘频繁满载时可尝试关闭。",
            StartMode.Auto, StartMode.Manual, Group: "性能"),
        new ServiceDef("WSearch", "Windows Search（搜索索引）",
            "为文件、邮件内容建立索引。关闭后开始菜单 / 资源管理器搜索仍可用，但搜索文件内容会明显变慢；Outlook 搜索也依赖它。",
            StartMode.DelayedAuto, StartMode.Disabled, RiskLevel.Risky, "性能"),
        new ServiceDef("PcaSvc", "程序兼容性助手",
            "检测旧程序的兼容性问题并提示修复。关闭后旧程序出问题时不再弹出兼容性建议。", StartMode.Auto, StartMode.Manual, Group: "性能"),
        new ServiceDef("TrkWks", "分布式链接跟踪客户端",
            "在局域网 NTFS 卷之间跟踪被移动文件的快捷方式。单机用户改为手动无影响。", StartMode.Auto, StartMode.Manual, Group: "性能"),
        new ServiceDef("MapsBroker", "下载的地图管理器",
            "供「地图」应用后台更新离线地图。不用地图应用可禁用。", StartMode.DelayedAuto, StartMode.Disabled, Group: "应用"),
        new ServiceDef("lfsvc", "地理位置服务",
            "为应用提供定位。禁用后天气、地图、查找我的设备等将无法定位。", StartMode.Manual, StartMode.Disabled, RiskLevel.Risky, "应用"),
        new ServiceDef("RetailDemo", "零售演示服务",
            "仅用于商店展示机的演示模式，普通用户可安全禁用。", StartMode.Manual, StartMode.Disabled, Group: "应用"),
        new ServiceDef("wisvc", "Windows 预览体验成员服务",
            "Windows Insider 预览计划所需。不参与预览计划可禁用。", StartMode.Manual, StartMode.Disabled, Group: "应用"),
        new ServiceDef("Fax", "传真",
            "收发传真。几乎没有人再使用，可安全禁用。", StartMode.Manual, StartMode.Disabled, Group: "外设"),
        new ServiceDef("Spooler", "打印后台处理程序",
            "打印与「打印到 PDF」都依赖它。确定不需要打印时禁用，可减少打印相关漏洞的攻击面。",
            StartMode.Auto, StartMode.Manual, RiskLevel.Risky, "外设"),
        new ServiceDef("bthserv", "蓝牙支持服务",
            "蓝牙设备的发现与连接。没有蓝牙或不用蓝牙时可禁用；禁用后蓝牙耳机、键鼠将无法连接。",
            StartMode.Manual, StartMode.Manual, RiskLevel.Risky, "外设"),
        new ServiceDef("SCardSvr", "智能卡",
            "读取智能卡 / U 盾类证书设备。网银 U 盾、企业智能卡用户请保留。", StartMode.Manual, StartMode.Disabled, Group: "外设"),
        new ServiceDef("PhoneSvc", "电话服务",
            "管理设备上的电话状态（手机连接通话等）。不使用通话功能可禁用。", StartMode.Manual, StartMode.Disabled, Group: "外设"),
        new ServiceDef("XblAuthManager", "Xbox Live 身份验证管理器",
            "Xbox 应用与部分商店游戏登录所需。不玩 Xbox / Game Pass 游戏可禁用。", StartMode.Manual, StartMode.Disabled, Group: "Xbox"),
        new ServiceDef("XblGameSave", "Xbox Live 游戏保存",
            "同步 Xbox Live 云存档。不玩 Xbox / Game Pass 游戏可禁用。", StartMode.Manual, StartMode.Disabled, Group: "Xbox"),
        new ServiceDef("XboxNetApiSvc", "Xbox Live 网络服务",
            "Xbox 联机网络功能。不玩 Xbox / Game Pass 游戏可禁用。", StartMode.Manual, StartMode.Disabled, Group: "Xbox"),
        new ServiceDef("XboxGipSvc", "Xbox 配件管理服务",
            "管理 Xbox 手柄等配件的固件与设置。使用 Xbox 手柄时请保留。", StartMode.Manual, StartMode.Manual, Group: "Xbox"),
        new ServiceDef("RemoteRegistry", "远程注册表",
            "允许远程用户修改本机注册表。Windows 默认即为禁用，建议保持。", StartMode.Disabled, StartMode.Disabled, Group: "安全"),
        new ServiceDef("RemoteAccess", "路由和远程访问",
            "企业 VPN 服务器 / 路由功能，普通用户不需要。Windows 默认禁用。", StartMode.Disabled, StartMode.Disabled, Group: "安全"),
        new ServiceDef("WMPNetworkSvc", "Windows Media Player 网络共享",
            "通过 DLNA 共享媒体库。不需要局域网共享媒体可禁用。", StartMode.Manual, StartMode.Disabled, Group: "应用"),
        new ServiceDef("edgeupdate", "Microsoft Edge 更新服务",
            "自动更新 Edge 浏览器。改为手动后 Edge 仍会在打开时检查更新。", StartMode.DelayedAuto, StartMode.Manual, Group: "应用"),
    };

    static ServiceOptimizer()
    {
        HistoryService.RegisterUndo("service", async e =>
        {
            if (Enum.TryParse<StartMode>(e.Data["prev"], out var prev))
                await SetModeCoreAsync(e.Data["name"], prev);
        });
    }

    public static void EnsureRegistered() { }

    public static string ModeText(StartMode m) => m switch
    {
        StartMode.Auto => "自动",
        StartMode.DelayedAuto => "自动（延迟启动）",
        StartMode.Manual => "手动",
        StartMode.Disabled => "禁用",
        _ => "未知",
    };

    public static StartMode ModeFromIndex(int i) => i switch
    {
        0 => StartMode.Auto,
        1 => StartMode.DelayedAuto,
        2 => StartMode.Manual,
        3 => StartMode.Disabled,
        _ => StartMode.Unknown,
    };

    public static async Task<List<ServiceItem>> LoadAsync() => await Task.Run(() =>
    {
        var installed = ServiceController.GetServices().ToDictionary(s => s.ServiceName, StringComparer.OrdinalIgnoreCase);
        var list = new List<ServiceItem>();
        foreach (var def in Catalog)
        {
            var item = new ServiceItem { Def = def };
            if (installed.TryGetValue(def.Name, out var sc))
            {
                item.Mode = ReadMode(def.Name);
                try { item.Status = sc.Status == ServiceControllerStatus.Running ? "正在运行" : "已停止"; }
                catch { item.Status = "未知"; }
            }
            else
            {
                item.IsInstalled = false;
                item.Mode = StartMode.Unknown;
                item.Status = "未安装";
            }
            list.Add(item);
        }
        foreach (var s in installed.Values) s.Dispose();
        return list;
    });

    public static StartMode ReadMode(string name)
    {
        var key = $@"HKLM\SYSTEM\CurrentControlSet\Services\{name}";
        var start = RegistryHelper.GetDword(key, "Start");
        var delayed = RegistryHelper.GetDword(key, "DelayedAutostart") == 1;
        return start switch
        {
            2 => delayed ? StartMode.DelayedAuto : StartMode.Auto,
            3 => StartMode.Manual,
            4 => StartMode.Disabled,
            _ => StartMode.Unknown,
        };
    }

    public static async Task SetModeAsync(ServiceItem item, StartMode mode, bool stopIfDisabled = true)
    {
        var prev = ReadMode(item.Name);
        if (prev == mode) return;
        await SetModeCoreAsync(item.Name, mode);
        if (mode == StartMode.Disabled && stopIfDisabled)
        {
            await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "sc.exe"), $"stop {item.Name}", 30_000);
        }
        HistoryService.Add(new HistoryEntry
        {
            Kind = "service", Title = $"服务「{item.Title}」", FromLabel = ModeText(prev), ToLabel = ModeText(mode),
            Data = { ["name"] = item.Name, ["prev"] = prev.ToString() },
        });
        Logger.Success($"服务 {item.Name}：{ModeText(prev)} → {ModeText(mode)}");
        item.Mode = ReadMode(item.Name);
        try
        {
            using var sc = new ServiceController(item.Name);
            item.Status = sc.Status == ServiceControllerStatus.Running ? "正在运行" : "已停止";
        }
        catch { }
    }

    /// <summary>只改启动类型、不写历史（调用方自己记录）。v1.7.0 供启动项、系统管理器使用。</summary>
    public static Task SetModeRawAsync(string name, StartMode mode) => SetModeCoreAsync(name, mode);

    private static async Task SetModeCoreAsync(string name, StartMode mode)
    {
        var arg = mode switch
        {
            StartMode.Auto => "auto",
            StartMode.DelayedAuto => "delayed-auto",
            StartMode.Manual => "demand",
            StartMode.Disabled => "disabled",
            _ => throw new FriendlyException("未知的启动类型"),
        };
        var r = await ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "sc.exe"), $"config {name} start= {arg}");
        if (!r.Ok)
        {
            var msg = r.ExitCode == 5 ? "拒绝访问：该服务受系统保护，无法修改。" : ProcessRunner.Shorten(r.Combined);
            throw new FriendlyException($"修改服务 {name} 失败：{msg}");
        }
    }
}

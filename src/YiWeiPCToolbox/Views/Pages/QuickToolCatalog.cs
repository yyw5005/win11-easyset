using Wpf.Ui.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>工具中心里的一个按钮。Run 返回要提示给用户的结果（null 表示不提示）。</summary>
public sealed record QuickAction(string Label, Func<Task<string?>> Run, bool Primary = false, string? Confirm = null, bool Danger = false);

/// <summary>工具中心里的一个工具。Status 用于在卡片上显示当前状态（真实读取，读不到返回 null）。</summary>
public sealed record QuickTool(string Id, string Category, string Title, string Desc, SymbolRegular Icon, QuickAction[] Actions, Func<string?>? Status = null);

/// <summary>
/// 工具中心清单：常见电脑问题的一键修复与检测（原创实现，全部用 Windows 自带能力）。
/// 已有独立页面的功能（修改 DNS、补丁卸载、虚拟内存、快速启动、任务栏对齐等）在这里放「前往」入口，不重复实现。
/// </summary>
public static class QuickToolCatalog
{
    private static Func<Task<string?>> Go(Type page, string? highlight = null) => () => { Shell.Navigate(page, highlight); return Task.FromResult<string?>(null); };
    private static Func<Task<string?>> Open(string target, string? args = null) => () => { ProcessRunner.ShellOpen(target, args); return Task.FromResult<string?>(null); };
    private static Func<Task<string?>> R(Func<Task<string>> f) => async () => await f();

    private static IReadOnlyList<QuickTool>? _all;
    public static IReadOnlyList<QuickTool> All => _all ??= Build().Concat(QuickToolsV15.Items()).ToList();

    private static List<QuickTool> Build() => new()
    {
        // ───── 网络 ─────
        new("net.repair", "网络", "网络一键修复", "上不了网、网页打不开时使用：刷新 DNS、重新获取 IP、重置 Winsock 与 TCP/IP。", SymbolRegular.GlobeSync24, new[]
        {
            new QuickAction("一键修复", () => ToolDialogs.RunWithLogAsync("网络一键修复", QuickToolsService.RepairNetworkAsync), true,
                "修复过程中网络会短暂断开几秒，Winsock / TCP-IP 重置需要重启电脑后完全生效。确定继续吗？"),
            new QuickAction("只刷新 DNS", R(QuickToolsService.FlushDnsAsync)),
        }),
        new("net.icon", "网络", "网络图标丢失修复", "任务栏右下角的网络图标不见了：删除隐藏策略、重启网络服务与资源管理器。", SymbolRegular.Wifi124, new[]
        {
            new QuickAction("立即修复", R(QuickToolsService.FixNetworkIconAsync), true, "将重启资源管理器（任务栏会短暂消失），确定继续吗？"),
        }),
        new("net.dns", "网络", "修改 DNS", "切换国内常用 DNS 并测速（已有页面）。", SymbolRegular.Server24, new[]
        {
            new QuickAction("前往", Go(typeof(NetworkPage))),
        }),
        new("net.hotspot", "网络", "一键开启移动热点", "把电脑的网络通过 Wi-Fi 共享给手机等设备，可设置名称和密码。", SymbolRegular.Router24, new[]
        {
            new QuickAction("设置并开启", ToolDialogs.HotspotAsync, true),
        }),
        new("net.share", "网络", "局域网共享", "开启 / 关闭网络发现与文件和打印机共享；关闭 C$、ADMIN$ 等默认共享；共享文件夹。", SymbolRegular.PeopleCommunity24, new[]
        {
            new QuickAction("开启共享", () => ToolDialogs.RunWithLogAsync("开启局域网共享", log => QuickToolsService.SetLanSharingAsync(true, log)), true,
                "将启用「网络发现」和「文件和打印机共享」的防火墙规则，并把相关服务设为自动启动。只建议在家庭 / 办公的可信网络中开启。继续吗？"),
            new QuickAction("关闭共享", () => ToolDialogs.RunWithLogAsync("关闭局域网共享", log => QuickToolsService.SetLanSharingAsync(false, log))),
            new QuickAction("关闭默认共享", R(() => QuickToolsService.SetDefaultSharesAsync(false)), false, "将关闭 C$、D$、ADMIN$ 等系统默认共享（可撤销）。部分企业管理软件依赖它们，家用电脑通常不需要。继续吗？"),
            new QuickAction("恢复默认共享", R(() => QuickToolsService.SetDefaultSharesAsync(true))),
            new QuickAction("共享文件夹向导", Open("shrpubw.exe")),
        }),

        // ───── 打印机 ─────
        new("printer.fix", "打印机", "共享打印机连接修复", "连接共享打印机报错 0x0000011b、0x00000709 时使用，修改内容会完整列出并可撤销。", SymbolRegular.Print24, new[]
        {
            new QuickAction("查看并修复", ToolDialogs.PrinterFixAsync, true),
        }),
        new("printer.spooler", "打印机", "打印任务卡住", "清空打印队列并重启打印服务（Print Spooler）。", SymbolRegular.DocumentDismiss24, new[]
        {
            new QuickAction("清空队列并重启", R(() => QuickToolsService.RestartSpoolerAsync(true)), true, "将删除所有正在等待的打印任务，确定继续吗？"),
            new QuickAction("只重启打印服务", R(() => QuickToolsService.RestartSpoolerAsync(false))),
            new QuickAction("打印机设置", Open("ms-settings:printers")),
        }),

        // ───── 系统 ─────
        new("sys.shutdown", "系统", "定时关机", "设置多少分钟后或几点自动关机，也可以随时取消。", SymbolRegular.Timer24, new[]
        {
            new QuickAction("设置定时关机", ToolDialogs.ShutdownAsync, true),
            new QuickAction("取消定时关机", R(QuickToolsService.CancelShutdownAsync)),
        }),
        new("sys.power", "系统", "电源模式切换", "在平衡、高性能、卓越性能之间切换（可撤销）。", SymbolRegular.BatteryCharge24, new[]
        {
            new QuickAction("卓越性能", R(() => QuickToolsService.SetSchemeAsync("ultimate")), false, "「卓越性能」会让 CPU 一直保持高频，耗电和发热更高，笔记本不建议在电池供电时使用。继续吗？"),
            new QuickAction("高性能", R(() => QuickToolsService.SetSchemeAsync("high"))),
            new QuickAction("平衡（推荐）", R(() => QuickToolsService.SetSchemeAsync("balanced")), true),
        }),
        new("sys.usb", "系统", "U 盘禁用 / 启用", "禁止使用 U 盘、移动硬盘等 USB 存储设备（键盘鼠标不受影响），可随时恢复。", SymbolRegular.UsbStick24, new[]
        {
            new QuickAction("禁用 U 盘", R(() => QuickToolsService.SetUsbStorageAsync(false)), false, "禁用后 U 盘和移动硬盘将无法使用（已插入的拔出后失效），确定吗？", true),
            new QuickAction("启用 U 盘", R(() => QuickToolsService.SetUsbStorageAsync(true)), true),
        }, () => QuickToolsService.UsbStorageEnabled() switch { true => "当前：允许使用", false => "当前：已禁用", _ => null }),
        new("sys.uac", "系统", "用户账户控制（UAC）级别", "查看当前 UAC 通知级别，并打开系统设置调整。", SymbolRegular.ShieldKeyhole24, new[]
        {
            new QuickAction("调整", Open("UserAccountControlSettings.exe")),
        }, () => "当前：" + QuickToolsService.UacLevelText()),
        new("sys.faststart", "系统", "快速启动开关", "关机后再开机更快，但可能导致双系统 / 部分硬件异常（已有设置项）。", SymbolRegular.Flash24, new[]
        {
            new QuickAction("前往", Go(typeof(SystemPage), "system.fast_startup")),
        }),
        new("sys.chkdsk", "系统", "取消开机磁盘扫描", "每次开机都要扫描磁盘时使用（已有设置项，对应 chkntfs）。", SymbolRegular.HardDrive20, new[]
        {
            new QuickAction("前往", Go(typeof(SystemPage), "system.skip_chkdsk")),
        }),
        new("sys.eye", "系统", "护眼模式", "夜间模式（减少蓝光）与经典窗口护眼色。", SymbolRegular.Eye24, new[]
        {
            new QuickAction("夜间模式设置", Open("ms-settings:nightlight"), true),
            new QuickAction("窗口护眼色", Go(typeof(AppearancePage), "appearance.window_color")),
        }),
        new("sys.pagefile", "系统", "虚拟内存调整", "设置页面文件大小或恢复系统自动管理（已有页面）。", SymbolRegular.Memory16, new[]
        {
            new QuickAction("前往", Go(typeof(MaintenancePage))),
        }),
        new("sys.patches", "系统", "系统补丁查看与卸载", "列出已安装的更新，可卸载出问题的补丁（已有页面，使用 wusa）。", SymbolRegular.ArrowSyncCircle24, new[]
        {
            new QuickAction("前往", Go(typeof(MaintenancePage))),
        }),
        new("sys.bgapps", "系统", "后台应用开关", "禁止应用在后台运行，省电省内存（已有设置项）。", SymbolRegular.AppsListDetail24, new[]
        {
            new QuickAction("前往", Go(typeof(SystemPage), "system.background_apps")),
        }),
        new("sys.taskbar", "系统", "任务栏与开始按钮位置", "开始按钮左移（任务栏左对齐）、按钮显示等（已有设置项）。", SymbolRegular.PanelBottom20, new[]
        {
            new QuickAction("前往", Go(typeof(TaskbarPage), "taskbar.align")),
        }),

        // ───── 游戏与运行库 ─────
        new("game.runtime", "游戏与运行库", "游戏闪退检测", "检测 VC++ 运行库、DirectX 9 组件、.NET、WebView2 是否齐全，缺少的可一键安装（微软官方源）。", SymbolRegular.Games24, new[]
        {
            new QuickAction("开始检测", ToolDialogs.RuntimeCheckAsync, true),
        }),

        // ───── 硬件与安全 ─────
        new("hw.info", "硬件与安全", "主机信息", "品牌、型号、序列号（SN）、主板与 BIOS，报修和查保修时常用。", SymbolRegular.Desktop24, new[]
        {
            new QuickAction("查看", ToolDialogs.MachineInfoAsync, true),
        }),
        new("hw.tpm", "硬件与安全", "TPM 2.0 与安全启动检测", "查看是否满足 Windows 11 的 TPM 2.0、安全启动、UEFI 要求。", SymbolRegular.ShieldLock24, new[]
        {
            new QuickAction("检测", ToolDialogs.SecurityChipAsync, true),
        }),
        new("hw.bitlocker", "硬件与安全", "BitLocker 状态", "查看每个分区是否被 BitLocker 加密。", SymbolRegular.LockClosed24, new[]
        {
            new QuickAction("查看", ToolDialogs.BitLockerAsync, true),
            new QuickAction("BitLocker 管理", Open("control.exe", "/name Microsoft.BitLockerDriveEncryption")),
        }),
        new("hw.bsod", "硬件与安全", "蓝屏文件分析", "读取蓝屏转储文件（Minidump）里的停止代码，给出中文含义和排查方向。", SymbolRegular.ErrorCircle24, new[]
        {
            new QuickAction("分析", ToolDialogs.DumpAnalysisAsync, true),
            new QuickAction("蓝屏记录", Go(typeof(CrashLogPage))),
        }),

        // ───── 应用修复 ─────
        new("app.store", "应用修复", "Microsoft Store 修复", "商店打不开、下载卡住：清除缓存或重新注册商店。", SymbolRegular.StoreMicrosoft24, new[]
        {
            new QuickAction("清除商店缓存", Open("wsreset.exe"), true),
            new QuickAction("重新注册商店", () => ToolDialogs.RunWithLogAsync("重新注册 Microsoft Store", QuickToolsService.ReRegisterStoreAsync)),
        }),
        new("app.reset", "应用修复", "系统应用重置", "照片、计算器、截图工具等系统应用打不开时，重置为初始状态（会清除该应用的数据）。", SymbolRegular.ArrowReset24, new[]
        {
            new QuickAction("选择应用重置", ToolDialogs.ResetAppAsync, true),
        }),
        new("app.search", "应用修复", "Windows 搜索修复", "开始菜单搜不到东西、搜索框没反应时使用。", SymbolRegular.Search24, new[]
        {
            new QuickAction("立即修复", () => ToolDialogs.RunWithLogAsync("修复 Windows 搜索", QuickToolsService.RepairSearchAsync), true),
            new QuickAction("重建索引", Open("control.exe", "srchadmin.dll")),
        }),
        new("app.office", "应用修复", "Office 工具", "关闭 / 恢复 Office 自动更新；Office 卸载（微软官方说明与工具）。", SymbolRegular.DocumentText24, new[]
        {
            new QuickAction("关闭自动更新", R(() => QuickToolsService.SetOfficeAutoUpdateAsync(false))),
            new QuickAction("恢复自动更新", R(() => QuickToolsService.SetOfficeAutoUpdateAsync(true))),
            new QuickAction("卸载 Office（官方）", Open(QuickToolsService.OfficeUninstallUrl)),
        }),
    };
}

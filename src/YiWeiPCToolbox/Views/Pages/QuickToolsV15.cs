using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using static YiWeiPCToolbox.Views.UiKit;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>v1.5 新增到「工具中心」的工具（全部用 Windows 自带命令与接口；改系统的操作都进操作历史）。</summary>
internal static class QuickToolsV15
{
    private static Func<Task<string?>> Go(Type page, string? highlight = null) => () => { Shell.Navigate(page, highlight); return Task.FromResult<string?>(null); };
    private static Func<Task<string?>> Open(string target, string? args = null) => () => { ProcessRunner.ShellOpen(target, args); return Task.FromResult<string?>(null); };
    private static Func<Task<string?>> R(Func<Task<string>> f) => async () => await f();
    private static Func<Task<string?>> Show(string title, Func<Task<string>> f) => async () => { await TextResultAsync(title, await f()); return null; };

    public static IEnumerable<QuickTool> Items() => new QuickTool[]
    {
        // ───── 网络 ─────
        new("net.ncsi", "网络", "网络图标叹号修复", "能上网但右下角网络图标显示叹号或「无 Internet」：恢复系统连接探测的默认设置。", SymbolRegular.GlobeError24, new[]
        {
            new QuickAction("立即修复", R(SystemExtras.FixNcsiAsync), true, "将恢复网络连接探测的 Windows 默认设置并重启「网络位置感知」服务（网络会短暂闪断）。可在操作历史撤销。继续吗？"),
            new QuickAction("断网诊断", Go(typeof(NetDiagPage))),
        }),
        new("net.staticip", "网络", "静态 IP 设置", "给网卡设置固定 IP（打印机共享、端口映射常用），或一键改回自动获取。", SymbolRegular.Router24, new[]
        {
            new QuickAction("设置", StaticIpAsync, true),
        }),

        // ───── 系统 ─────
        new("sys.hybridsleep", "系统", "混合睡眠", "睡眠时同时把内存内容写入硬盘，睡眠中断电也不丢工作。台式机常用；现代待机机型没有此选项。", SymbolRegular.WeatherMoon24, new[]
        {
            new QuickAction("查看当前", async () => await SystemExtras.HybridSleepStatusAsync()),
            new QuickAction("开启", R(() => SystemExtras.SetHybridSleepAsync(true)), true),
            new QuickAction("关闭", R(() => SystemExtras.SetHybridSleepAsync(false))),
        }),
        new("sys.sleepstates", "系统", "睡眠能力检测", "查看这台电脑支持哪些睡眠方式（现代待机、传统睡眠 S3、休眠、快速启动），排查「没有睡眠选项」。", SymbolRegular.Sleep24, new[]
        {
            new QuickAction("检测", Show("睡眠能力检测", SystemExtras.SleepStatesAsync), true),
            new QuickAction("睡眠与唤醒排查", Go(typeof(SleepDiagPage))),
        }),
        new("sys.awake", "系统", "防休眠", "下载、渲染、演示时临时不让电脑睡眠和关屏。只在本程序运行期间生效，不改电源设置。", SymbolRegular.Eye24, new[]
        {
            new QuickAction("一直保持", () => Task.FromResult<string?>(SystemExtras.SetAwake(true)), true),
            new QuickAction("1 小时", () => Task.FromResult<string?>(SystemExtras.SetAwake(true, 60))),
            new QuickAction("2 小时", () => Task.FromResult<string?>(SystemExtras.SetAwake(true, 120))),
            new QuickAction("关闭", () => Task.FromResult<string?>(SystemExtras.SetAwake(false))),
        }, () => SystemExtras.AwakeOn ? "当前：已开启" : "当前：关闭"),
        new("sys.floating", "系统", "桌面悬浮网速窗", "桌面角落显示实时网速、CPU 和内存占用的小窗口，可拖动、双击打开主界面。开启后关闭主窗口会缩到托盘。", SymbolRegular.TopSpeed24, new[]
        {
            new QuickAction("开启", () => { FloatingMonitor.SetEnabled(true); return Task.FromResult<string?>("悬浮窗已显示在桌面右下角，可拖动到任意位置。"); }, true),
            new QuickAction("关闭", () => { FloatingMonitor.SetEnabled(false); return Task.FromResult<string?>("已关闭悬浮窗。"); }),
        }, () => FloatingMonitor.IsOpen ? "当前：已开启" : "当前：关闭"),
        new("sys.advstartup", "系统", "高级启动", "重启进入高级启动菜单：安全模式、启动修复、系统还原、UEFI（BIOS）设置。", SymbolRegular.ArrowRepeatAll24, new[]
        {
            new QuickAction("立即重启进入", R(SystemExtras.RebootToAdvancedStartupAsync), false, "电脑将在 5 秒后重启，请先保存所有工作。继续吗？", true),
        }),
        new("sys.wurepair", "系统", "Windows 更新修复", "更新一直失败、卡在 0% 时使用：停止更新服务，把更新缓存改名备份（不删除）后重建。", SymbolRegular.ArrowSyncCircle24, new[]
        {
            new QuickAction("开始修复", () => ToolDialogs.RunWithLogAsync("Windows 更新修复", SystemExtras.RepairWindowsUpdateAsync), true,
                "将暂时停止 Windows 更新、BITS、加密服务和 Windows Installer，并把 SoftwareDistribution、catroot2 改名保留。正在进行的更新下载会重新开始。继续吗？"),
            new QuickAction("更新设置", Go(typeof(UpdatePage))),
        }),
        new("sys.restorepoint", "系统", "系统还原点", "查看、创建系统还原点，或打开系统还原把电脑恢复到之前的状态。", SymbolRegular.History24, new[]
        {
            new QuickAction("查看列表", Show("系统还原点", SystemExtras.ListRestorePointsAsync), true),
            new QuickAction("创建还原点", async () => { await Shell.CreateRestorePointAsync(); return null; }),
            new QuickAction("系统还原", Open("rstrui.exe")),
            new QuickAction("系统保护设置", Open("SystemPropertiesProtection.exe")),
        }),
        new("sys.reliability", "系统", "可靠性历史", "Windows 记录的稳定性指数和最近 30 天的程序崩溃、更新失败、异常关机。", SymbolRegular.DataTrending24, new[]
        {
            new QuickAction("查看", Show("可靠性历史", SystemExtras.ReliabilityReportAsync), true),
            new QuickAction("打开可靠性监视器", Open("perfmon.exe", "/rel")),
        }),
        new("sys.collect", "系统", "系统信息收集", "把系统信息、驱动、已装软件、最近 7 天日志打包成桌面上的 zip，方便发给技术人员排查。", SymbolRegular.DocumentData24, new[]
        {
            new QuickAction("生成", () => ToolDialogs.RunWithLogAsync("系统信息收集", SystemExtras.CollectSystemInfoAsync), true,
                "压缩包里会包含电脑名、用户名、已装软件和系统日志，只在本机生成、不会上传。只发给你信任的人。继续吗？"),
        }),

        // ───── 硬件与安全 ─────
        new("hw.keyboard", "硬件与安全", "键盘失灵修复", "笔记本内置键盘或外接键盘突然不能用、设备管理器显示代码 19 时：恢复键盘过滤驱动设置。", SymbolRegular.Keyboard24, new[]
        {
            new QuickAction("修复", R(SystemExtras.FixKeyboardAsync), true, "将把键盘类设备的过滤驱动设置恢复为系统默认（kbdclass），重启电脑后生效。可在操作历史撤销。继续吗？"),
            new QuickAction("键盘检测", Go(typeof(DeviceTestPage))),
        }, SystemExtras.KeyboardFilterStatus),
        new("hw.touch", "硬件与安全", "触摸屏开关", "触摸屏乱跳、误触时临时禁用，需要时再启用（只影响触摸屏，不影响键盘鼠标）。", SymbolRegular.HandDraw24, new[]
        {
            new QuickAction("禁用触摸屏", R(() => SystemExtras.SetTouchscreenAsync(false)), false, "禁用后触摸屏不再响应，可随时在这里启用或在操作历史撤销。继续吗？"),
            new QuickAction("启用触摸屏", R(() => SystemExtras.SetTouchscreenAsync(true)), true),
        }),
        new("hw.driverrestore", "硬件与安全", "驱动还原", "把之前「驱动备份」导出的文件夹重新安装回系统，重装系统后很有用。", SymbolRegular.ArrowDownload24, new[]
        {
            new QuickAction("选择备份文件夹", RestoreDriversAsync, true),
            new QuickAction("驱动备份", Go(typeof(MaintenancePage))),
        }),
        new("hw.minidump", "硬件与安全", "蓝屏文件导出", "把蓝屏转储文件（Minidump）复制到桌面，方便发给售后或技术人员。", SymbolRegular.DocumentArrowRight24, new[]
        {
            new QuickAction("导出到桌面", () => Task.FromResult<string?>(SystemExtras.ExportMinidumps()), true),
            new QuickAction("蓝屏记录", Go(typeof(CrashLogPage))),
        }),
        new("hw.cfa", "硬件与安全", "文件夹防勒索", "开启 Windows 自带的「受控文件夹访问」：文档、图片、桌面只允许受信任的程序修改。", SymbolRegular.ShieldLock24, new[]
        {
            new QuickAction("查看当前", async () => await SystemExtras.ControlledFolderStatusAsync()),
            new QuickAction("开启", R(SystemExtras.EnableControlledFolderAsync), true, "开启后，少数未签名的软件（如部分国产办公、游戏存档工具）保存到文档 / 桌面时可能被拦截，需要在安全中心里手动放行。可在操作历史撤销。继续吗？"),
            new QuickAction("在安全中心管理", Open("windowsdefender://ransomwareprotection")),
        }),

        // ───── 应用修复 ─────
        new("app.winget", "应用修复", "WinGet 修复", "「软件更新」「装机必备」提示找不到 winget 时：重新注册系统的「应用安装程序」。", SymbolRegular.BoxArrowUp24, new[]
        {
            new QuickAction("立即修复", () => ToolDialogs.RunWithLogAsync("WinGet 修复", SystemExtras.RepairWingetAsync), true),
            new QuickAction("在商店更新", Open("ms-windows-store://pdp/?productid=9NBLGGH4NNS1")),
        }),
    };

    /// <summary>以只读文本框展示较长的结果，可复制。</summary>
    public static async Task TextResultAsync(string title, string text)
    {
        var box = new System.Windows.Controls.TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinWidth = 520, MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new System.Windows.Media.FontFamily("Consolas, Microsoft YaHei UI"),
        };
        if (await Shell.Dialogs.ShowAsync(title, box, "复制", "关闭") == ContentDialogResult.Primary)
        {
            try { Clipboard.SetText(text); Shell.Toast.Success(title, "已复制到剪贴板。"); } catch { }
        }
    }

    private static async Task<string?> RestoreDriversAsync()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "选择之前备份的驱动文件夹" };
        if (d.ShowDialog() != true) return null;
        if (!await Shell.Dialogs.ConfirmAsync("驱动还原", $"将把「{d.FolderName}」里的全部驱动安装到系统中。请确认这些驱动来自本机之前的备份。继续吗？", "开始还原")) return null;
        return await ToolDialogs.RunWithLogAsync("驱动还原", log => SystemExtras.RestoreDriversAsync(d.FolderName, log));
    }

    private static async Task<string?> StaticIpAsync()
    {
        var nics = await SystemExtras.ReadNicsAsync();
        if (nics.Count == 0) throw new FriendlyException("没有找到已连接的物理网卡。");
        var combo = new ComboBox { MinWidth = 340 };
        foreach (var n in nics) combo.Items.Add(new ComboBoxItem { Content = $"{n.Name}（{(n.Dhcp ? "自动获取" : "静态")} {n.Ip}）", Tag = n });
        combo.SelectedIndex = 0;
        System.Windows.Controls.TextBox Box() => new() { MinWidth = 340, Margin = new Thickness(0, 0, 0, 6) };
        var ip = Box(); var prefix = Box(); var gw = Box(); var dns1 = Box(); var dns2 = Box();
        void Fill()
        {
            if (combo.SelectedItem is not ComboBoxItem { Tag: SystemExtras.NicInfo n }) return;
            ip.Text = n.Ip; prefix.Text = n.Prefix > 0 ? n.Prefix.ToString() : "24"; gw.Text = n.Gateway;
            var d = n.Dns.Split(',', StringSplitOptions.RemoveEmptyEntries);
            dns1.Text = d.ElementAtOrDefault(0) ?? ""; dns2.Text = d.ElementAtOrDefault(1) ?? "";
        }
        combo.SelectionChanged += (_, _) => Fill();
        Fill();
        var panel = Stack(Caption("网卡："), combo, Caption("IP 地址："), ip, Caption("子网前缀长度（255.255.255.0 填 24）："), prefix, Caption("默认网关："), gw,
            Caption("首选 DNS："), dns1, Caption("备用 DNS（可空）："), dns2,
            Caption("已按当前地址预填。IP 不要和局域网里其他设备冲突；设置错误导致断网时，点「改回自动获取」即可恢复。"));
        var res = await Shell.Dialogs.ShowAsync("静态 IP 设置", new ScrollViewer { Content = panel, MaxHeight = 480, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, "设为静态 IP", "取消", "改回自动获取");
        if (combo.SelectedItem is not ComboBoxItem { Tag: SystemExtras.NicInfo nic }) return null;
        if (res == ContentDialogResult.Secondary) return await SystemExtras.SetDhcpAsync(nic.Index);
        if (res != ContentDialogResult.Primary) return null;
        if (!int.TryParse(prefix.Text.Trim(), out var p)) throw new FriendlyException("子网前缀长度要填数字，如 24。");
        return await SystemExtras.SetStaticIpAsync(nic, ip.Text.Trim(), p, gw.Text.Trim(), dns1.Text, dns2.Text);
    }
}

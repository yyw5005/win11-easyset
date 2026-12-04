using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using static YiWeiPCToolbox.Views.UiKit;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>v1.6.0 新增到「工具中心」的工具。改系统的操作都进操作历史；不可撤销的会在确认框里写明。</summary>
internal static class QuickToolsV16
{
    private static Func<Task<string?>> Go(Type page, string? highlight = null) => () => { Shell.Navigate(page, highlight); return Task.FromResult<string?>(null); };
    private static Func<Task<string?>> Open(string target, string? args = null) => () => { ProcessRunner.ShellOpen(target, args); return Task.FromResult<string?>(null); };
    private static Func<Task<string?>> R(Func<Task<string>> f) => async () => await f();
    private static Func<Task<string?>> Show(string title, Func<Task<string>> f) => async () => { await QuickToolsV15.TextResultAsync(title, await f()); return null; };

    public static IEnumerable<QuickTool> Items() => new QuickTool[]
    {
        // ───── 网络 ─────
        new("net.smb", "网络", "共享文件夹 / NAS 打不开", "Win11 24H2 后家用 NAS、路由器 U 盘共享常打不开（0x80070035、来宾访问被阻止、1219 多重连接）。先诊断，再用账号密码连接、清除旧凭据或把网络改为专用。", SymbolRegular.FolderLink24, new[]
        {
            new QuickAction("诊断", Show("共享访问诊断", SystemExtras.DiagnoseSmbAsync), true),
            new QuickAction("用账号密码连接", ConnectShareAsync),
            new QuickAction("清除共享凭据", ClearCredentialsAsync),
            new QuickAction("改为专用网络", R(SystemExtras.SetNetworksPrivateAsync), false, "将把当前所有「公用」类型的网络改为「专用」，局域网里的其他设备将能发现这台电脑。只建议在家庭 / 办公室的可信网络里这样做。可在操作历史撤销。继续吗？"),
        }),
        new("net.time", "网络", "时间不准 / 同步失败", "time.windows.com 在国内经常同步失败。改用阿里云、国家授时中心的授时服务器并立即同步。", SymbolRegular.Clock24, new[]
        {
            new QuickAction("改用国内服务器并同步", () => ToolDialogs.RunWithLogAsync("时间校准", _ => SystemExtras.SyncTimeChinaAsync()), true),
            new QuickAction("日期和时间设置", Open("ms-settings:dateandtime")),
        }),

        // ───── 打印机 ─────
        new("printer.manage", "打印机", "打印机管理", "删除残留 / 重复的打印机、打印测试页、按 IP 地址添加网络打印机（使用本机已有的驱动）。", SymbolRegular.PrintAdd24, new[]
        {
            new QuickAction("管理已安装的打印机", ManagePrintersAsync, true),
            new QuickAction("按 IP 添加打印机", AddIpPrinterAsync),
        }),

        // ───── 系统 ─────
        new("sys.trayicons", "系统", "托盘图标全部显示", "Win11 把很多软件的托盘图标藏进了「^」里。一键全部显示在任务栏右下角，即时生效。", SymbolRegular.PanelBottomContract20, new[]
        {
            new QuickAction("全部显示", R(SystemExtras.ShowAllTrayIconsAsync), true),
            new QuickAction("任务栏设置", Open("ms-settings:taskbar")),
        }),
        new("sys.lid", "系统", "合盖 / 电源键动作", "笔记本接显示器合盖用、远程使用时，设置合上盖子或按电源键时电脑做什么（插电和电池同时生效）。", SymbolRegular.Laptop24, new[]
        {
            new QuickAction("查看当前", async () => await SystemExtras.ButtonActionsStatusAsync()),
            new QuickAction("合盖：不操作", R(() => SystemExtras.SetButtonActionAsync(SystemExtras.LidAction, 0)), true, "合盖后电脑将继续运行（适合接外接显示器）。放进包里前请先手动睡眠或关机，避免发热耗电。继续吗？"),
            new QuickAction("合盖：睡眠", R(() => SystemExtras.SetButtonActionAsync(SystemExtras.LidAction, 1))),
            new QuickAction("电源键：关机", R(() => SystemExtras.SetButtonActionAsync(SystemExtras.PowerButtonAction, 3))),
            new QuickAction("电源键：睡眠", R(() => SystemExtras.SetButtonActionAsync(SystemExtras.PowerButtonAction, 1))),
        }),
        new("sys.codepage", "系统", "软件中文乱码", "同花顺、监控软件、老游戏出现乱码，最常见的原因是开了「UTF-8 Beta」或非 Unicode 程序语言不是中文。先看诊断结论再决定。", SymbolRegular.Translate24, new[]
        {
            new QuickAction("诊断", () => Task.FromResult<string?>(SystemExtras.CodePageStatus()), true),
            new QuickAction("恢复中文代码页", R(SystemExtras.RestoreChineseCodePageAsync), false, "将把系统代码页改回简体中文（936），并关闭「UTF-8 Beta」。需要重启电脑生效；依赖 UTF-8 的开发工具可能受影响。可在操作历史撤销。继续吗？"),
            new QuickAction("区域设置", Open("intl.cpl")),
        }),
        new("sys.fontcache", "系统", "字体缓存重建", "新装的字体在软件里找不到、界面文字变成方块时使用。", SymbolRegular.TextFont24, new[]
        {
            new QuickAction("立即重建", R(SystemExtras.RebuildFontCacheAsync), true, "将停止字体缓存服务并删除缓存文件，重启电脑后自动重新生成。继续吗？"),
        }),
        new("sys.unblock", "系统", "解除下载文件锁定", "从网上下载的 CHM 打开空白、Office 宏被阻止、提示「此文件来自其他计算机」：选择文件夹批量解除（只对可信来源的文件使用）。", SymbolRegular.LockOpen24, new[]
        {
            new QuickAction("选择文件夹", UnblockAsync, true),
        }),
        new("hw.usbsuspend", "硬件与安全", "USB / 蓝牙设备自动掉线", "USB 鼠标、键盘、蓝牙适配器用着用着断开，常见原因是系统为省电暂停 USB 端口。关闭「USB 选择性暂停」。", SymbolRegular.UsbStick24, new[]
        {
            new QuickAction("查看当前", async () => await SystemExtras.UsbSuspendStatusAsync()),
            new QuickAction("关闭选择性暂停", R(() => SystemExtras.SetUsbSuspendAsync(false)), true),
            new QuickAction("恢复默认", R(() => SystemExtras.SetUsbSuspendAsync(true))),
        }),

        // ───── 应用修复 ─────
        new("app.storerecover", "应用修复", "应用商店被卸载后找回", "开始菜单里找不到 Microsoft Store：先尝试重新注册系统里的商店；没有安装包时用微软官方命令 wsreset -i 重新安装。LTSC 版系统没有商店，会如实提示。", SymbolRegular.StoreMicrosoft24, new[]
        {
            new QuickAction("找回商店", () => ToolDialogs.RunWithLogAsync("找回应用商店", log => SystemExtras.RecoverStoreAsync(log ?? (_ => { }))), true),
        }),
    };

    private static async Task<string?> ManagePrintersAsync()
    {
        var printers = await V16Services.ListPrintersAsync();
        if (printers.Count == 0) return "没有安装任何打印机。";
        var panel = new StackPanel { MinWidth = 460 };
        var boxes = new List<(CheckBox Box, V16Services.PrinterInfo P)>();
        foreach (var p in printers)
        {
            var cb = new CheckBox { Content = $"{p.Name}（{(p.Status is "Normal" ? "正常" : p.Status is "Offline" ? "脱机" : p.Status)}{(p.Shared ? "，已共享" : "")}）", ToolTip = $"端口：{p.Port}\n驱动：{p.Driver}", Margin = new Thickness(0, 0, 0, 4) };
            boxes.Add((cb, p));
            panel.Children.Add(cb);
        }
        panel.Children.Add(Caption("勾选后：「删除所选」移除打印机（驱动保留，需要时可重新添加，不可撤销）；「打印测试页」给勾选的第一台打印测试页。系统自带的「Microsoft Print to PDF」等虚拟打印机也可以删除，但一般不需要。"));
        var res = await Shell.Dialogs.ShowAsync("打印机管理", new ScrollViewer { Content = panel, MaxHeight = 440 }, "删除所选", "关闭", "打印测试页");
        var chosen = boxes.Where(b => b.Box.IsChecked == true).Select(b => b.P).ToList();
        if (res == ContentDialogResult.Secondary)
            return chosen.Count == 0 ? "请先勾选一台打印机。" : await V16Services.PrintTestPageAsync(chosen[0].Name);
        if (res != ContentDialogResult.Primary || chosen.Count == 0) return null;
        if (!await Shell.Dialogs.ConfirmAsync("删除打印机", "将删除：" + string.Join("、", chosen.Select(c => c.Name)) + "\n此操作不可撤销（需要时重新添加即可）。继续吗？", "删除", danger: true)) return null;
        return await V16Services.RemovePrintersAsync(chosen.Select(c => c.Name));
    }

    private static async Task<string?> AddIpPrinterAsync()
    {
        var drivers = await V16Services.PrinterDriversAsync();
        if (drivers.Count == 0) throw new FriendlyException("本机没有可用的打印机驱动。请先到打印机厂商官网下载安装驱动，再回来添加。");
        var ip = new System.Windows.Controls.TextBox { MinWidth = 340, Margin = new Thickness(0, 0, 0, 6) };
        var name = new System.Windows.Controls.TextBox { MinWidth = 340, Margin = new Thickness(0, 0, 0, 6), Text = "网络打印机" };
        var drv = new ComboBox { MinWidth = 340 };
        foreach (var d in drivers) drv.Items.Add(d);
        drv.SelectedIndex = 0;
        var panel = Stack(Caption("打印机 IP 地址（打印机面板或配置页上能看到）："), ip, Caption("名称："), name, Caption("驱动（本机已安装的）："), drv,
            Caption("列表里没有你的打印机型号时，请先到厂商官网下载安装驱动。"));
        if (await Shell.Dialogs.ShowAsync("按 IP 添加打印机", panel, "添加") != ContentDialogResult.Primary) return null;
        return await V16Services.AddIpPrinterAsync(ip.Text, string.IsNullOrWhiteSpace(name.Text) ? "网络打印机" : name.Text.Trim(), drv.SelectedItem as string ?? drivers[0]);
    }

    private static async Task<string?> UnblockAsync()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "选择要解除锁定的文件夹（会包含子文件夹）", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads" };
        if (d.ShowDialog() != true) return null;
        if (!await Shell.Dialogs.ConfirmAsync("解除下载文件锁定", $"将解除「{d.FolderName}」及子文件夹里所有文件的「来自其他计算机」标记。\n只对你信任来源的文件这样做。继续吗？", "解除锁定")) return null;
        return await ToolDialogs.RunWithLogAsync("解除下载文件锁定", _ => SystemExtras.UnblockFolderAsync(d.FolderName));
    }

    private static async Task<string?> ConnectShareAsync()
    {
        System.Windows.Controls.TextBox Box(string tip) => new() { MinWidth = 340, Margin = new Thickness(0, 0, 0, 6), ToolTip = tip };
        var path = Box(@"例如 \\192.168.1.10\share"); var user = Box("NAS / 共享电脑上的用户名");
        var pwd = new System.Windows.Controls.PasswordBox { MinWidth = 340, Margin = new Thickness(0, 0, 0, 6) };
        var panel = Stack(Caption(@"共享路径（\\设备名或IP\共享文件夹）："), path, Caption("用户名："), user, Caption("密码："), pwd,
            Caption("密码只交给 Windows 的 net use 命令，由系统保存在「凭据管理器」里，本程序不保存。连接后下次开机自动重连。"));
        if (await Shell.Dialogs.ShowAsync("用账号密码连接共享", panel, "连接") != ContentDialogResult.Primary) return null;
        if (string.IsNullOrWhiteSpace(path.Text) || string.IsNullOrWhiteSpace(user.Text)) throw new FriendlyException("共享路径和用户名都要填写。");
        return await SystemExtras.ConnectShareAsync(path.Text, user.Text.Trim(), pwd.Password);
    }

    private static async Task<string?> ClearCredentialsAsync()
    {
        var creds = await SystemExtras.ListShareCredentialsAsync();
        var panel = new StackPanel { MinWidth = 420 };
        var boxes = new List<(CheckBox Box, SystemExtras.SavedCredential C)>();
        if (creds.Count == 0) panel.Children.Add(Caption("没有找到已保存的共享 / 远程桌面凭据。"));
        foreach (var c in creds)
        {
            var cb = new CheckBox { Content = c.Display, IsChecked = true, ToolTip = c.Target, Margin = new Thickness(0, 0, 0, 4) };
            boxes.Add((cb, c));
            panel.Children.Add(cb);
        }
        var all = new CheckBox { Content = "同时断开所有已映射的共享（net use * /delete）", IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(all);
        panel.Children.Add(Caption("删除后再访问共享时会要求重新输入用户名和密码。此操作不可撤销。"));
        if (await Shell.Dialogs.ShowAsync("清除共享凭据", new ScrollViewer { Content = panel, MaxHeight = 420 }, "删除所选") != ContentDialogResult.Primary) return null;
        return await SystemExtras.DeleteShareCredentialsAsync(boxes.Where(b => b.Box.IsChecked == true).Select(b => b.C), all.IsChecked == true);
    }
}

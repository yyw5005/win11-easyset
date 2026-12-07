using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>
/// 工具中心：常见电脑问题的一键修复与检测，按类别平铺成网格，支持搜索。
/// 所有修复都使用 Windows 自带能力；写注册表的操作可在「操作历史」中撤销。
/// </summary>
public sealed class ToolCenterPage : ToolPage, IHighlightable
{
    internal static ToolCenterPage? Current { get; private set; }

    private readonly StackPanel _host = new();
    private readonly TextBox _search;
    private readonly WrapPanel _cats = new() { Margin = new Thickness(0, 0, 0, 12) };
    private readonly Dictionary<string, Border> _cards = new();
    internal readonly OperationConsole Console = new() { ConsoleHeight = 160 };
    private string _cat = "全部";

    public ToolCenterPage() : base("工具中心", Glyphs.Repair,
        "网络、打印机、运行库、蓝屏等常见问题的一键修复与检测。全部使用 Windows 自带功能，修改注册表的操作都会先备份，可在「操作历史」中撤销。",
        Row(Btn("创建还原点", Glyphs.UpdateRestore, Shell.CreateRestorePointAsync)))
    {
        Current = this;
        _search = Search("搜索工具（如：打印机、热点、蓝屏、dy）…", _ => Render());
        _search.Margin = new Thickness(0, 0, 0, 12);
        Add(_search);
        Add(_cats);
        Add(Console);
        Add(_host);
        BuildCats();
        Render();
    }

    private void BuildCats()
    {
        var cats = new[] { "全部" }.Concat(QuickToolCatalog.All.Select(t => t.Category).Distinct());
        foreach (var c in cats)
        {
            var b = new Button { Content = c, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 8, 12, 8), Tag = c };
            b.Click += (_, _) => { _cat = c; Render(); };
            _cats.Children.Add(b);
        }
    }

    private void Render()
    {
        foreach (Button b in _cats.Children) b.Appearance = (string)b.Tag == _cat ? ControlAppearance.Primary : ControlAppearance.Secondary;
        var q = _search.Text.Trim();
        var tools = QuickToolCatalog.All.Where(t => (_cat == "全部" || t.Category == _cat)
                                                    && (q.Length == 0 || Pinyin.Match(t.Title, q) || t.Desc.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Category.Contains(q)))
            .ToList();
        _host.Children.Clear();
        _cards.Clear();
        if (tools.Count == 0)
        {
            _host.Children.Add(new EmptyState { Glyph = Glyphs.Search, Title = "没有找到相关工具", Description = "换个关键词试试。" });
            return;
        }
        foreach (var g in tools.GroupBy(t => t.Category))
        {
            var h = Section(g.Key);
            _host.Children.Add(h);
            var grid = new AdaptiveGrid { MinItemWidth = 340, MaxColumns = 3, Margin = new Thickness(-4, 0, -4, 8) };
            foreach (var t in g) grid.Children.Add(ToolCard(t));
            _host.Children.Add(grid);
        }
    }

    private Border ToolCard(QuickTool t)
    {
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(SymbolTile(t.Icon, Palette.Brand, 40));
        var title = Text(t.Title, Fs.Body, true);
        var desc = Caption(t.Desc);
        var info = Stack(title, desc);
        if (t.Status != null)
        {
            string? st = null;
            try { st = t.Status(); } catch { }
            if (st != null)
            {
                var s = Caption(st, false);
                s.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
                s.Margin = new Thickness(0, 4, 0, 0);
                info.Children.Add(s);
            }
        }
        info.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(info, 1);
        head.Children.Add(info);

        var actions = new WrapPanel { Margin = new Thickness(52, 10, 0, 0) };
        foreach (var a in t.Actions)
        {
            var b = Btn(a.Label, null, async () =>
            {
                if (a.Confirm != null && !await Shell.Dialogs.ConfirmAsync(t.Title, a.Confirm, a.Label, danger: a.Danger)) return;
                try
                {
                    var msg = await a.Run();
                    if (!string.IsNullOrEmpty(msg)) Shell.Toast.Success(t.Title, msg);
                    if (t.Status != null) Render();
                }
                catch (Exception e) { Shell.ShowError(t.Title, e); }
            }, a.Primary);
            b.Margin = new Thickness(0, 0, 8, 6);
            b.Padding = new Thickness(12, 5, 12, 5);
            actions.Children.Add(b);
        }
        var card = Card(Stack(head, actions), new Thickness(4), new Thickness(16, 12, 16, 12));
        _cards[t.Id] = card;
        return HoverLift(card);
    }

    public void Highlight(string id)
    {
        if (_cat != "全部" || _search.Text.Length > 0) { _cat = "全部"; _search.Text = ""; Render(); }
        if (!_cards.TryGetValue(id, out var card)) return;
        card.BringIntoView();
        card.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
        card.BorderThickness = new Thickness(2);
        _ = Task.Delay(2400).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            card.SetResourceReference(Border.BorderBrushProperty, "GlassCardStroke");
            card.BorderThickness = new Thickness(1);
        }));
    }
}

/// <summary>工具中心里需要额外界面的工具（对话框）。</summary>
internal static class ToolDialogs
{
    /// <summary>在工具中心的控制台里运行并显示输出（不在工具中心时只提示结果）。</summary>
    public static async Task<string?> RunWithLogAsync(string title, Func<Action<string>?, Task<string>> work)
    {
        var console = ToolCenterPage.Current?.Console;
        if (console == null || console.IsRunning)
        {
            Shell.Toast.Info(title, "正在执行，请稍候…");
            return await work(null);
        }
        console.Begin(title, false);
        try
        {
            var msg = await work(l => Shell.RunOnUi(() => console.Append(l)));
            console.End(true, msg);
            return msg;
        }
        catch (Exception e)
        {
            console.End(false, e.Message);
            throw;
        }
    }

    private static FrameworkElement KeyValues(IEnumerable<(string Key, string Value)> rows)
    {
        var g = new Grid { MinWidth = 420 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var r = 0;
        foreach (var (k, v) in rows)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var kt = Caption(k, false);
            kt.Margin = new Thickness(0, 4, 12, 4);
            var vt = new System.Windows.Controls.TextBox { Text = v, IsReadOnly = true, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            vt.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextFillColorPrimaryBrush");
            Grid.SetRow(kt, r); Grid.SetRow(vt, r); Grid.SetColumn(vt, 1);
            g.Children.Add(kt); g.Children.Add(vt);
            r++;
        }
        return g;
    }

    public static async Task<string?> MachineInfoAsync()
    {
        var rows = await QuickToolsService.ReadMachineInfoAsync();
        var res = await Shell.Dialogs.ShowAsync("主机信息", KeyValues(rows), "复制全部", "关闭");
        if (res == ContentDialogResult.Primary)
        {
            Clipboard.SetText(string.Join(Environment.NewLine, rows.Select(x => $"{x.Key}：{x.Value}")));
            return "已复制到剪贴板。";
        }
        return null;
    }

    public static async Task<string?> SecurityChipAsync()
    {
        var rows = await QuickToolsService.ReadSecurityChipAsync();
        var panel = Stack(KeyValues(rows.Select(x => (x.Key, (x.Ok == true ? "✓ " : x.Ok == false ? "✗ " : "") + x.Value))),
            Caption("Windows 11 要求：TPM 2.0、支持安全启动、UEFI 启动。如显示未启用，通常需要进入 BIOS 打开 TPM（Intel 叫 PTT，AMD 叫 fTPM）和安全启动。"));
        await Shell.Dialogs.ShowAsync("TPM 与安全启动", panel, "", "关闭");
        return null;
    }

    public static async Task<string?> BitLockerAsync()
    {
        var rows = await QuickToolsService.ReadBitLockerAsync();
        FrameworkElement content = rows.Count == 0
            ? Caption("无法读取 BitLocker 状态：当前系统版本可能不支持 BitLocker（如家庭版只有「设备加密」），或需要管理员权限。")
            : Stack(KeyValues(rows.Select(x => (x.Drive, x.Status))),
                Caption("提示：开启 BitLocker 的电脑重装系统或更换主板前，请先在「BitLocker 管理」中备份恢复密钥。"));
        await Shell.Dialogs.ShowAsync("BitLocker 状态", content, "", "关闭");
        return null;
    }

    public static async Task<string?> DumpAnalysisAsync()
    {
        var dumps = await QuickToolsService.AnalyzeDumpsAsync();
        if (dumps.Count == 0)
        {
            await Shell.Dialogs.AlertAsync("蓝屏文件分析", "没有找到蓝屏转储文件（C:\\Windows\\Minidump）。\n没有蓝屏过，或系统设置为不保存小型转储文件。");
            return null;
        }
        var list = new StackPanel { MaxWidth = 620 };
        foreach (var d in dumps)
        {
            var head = Text($"{d.Time:yyyy-MM-dd HH:mm}  ·  {Path.GetFileName(d.File)}", Fs.BodySmall, true);
            list.Children.Add(head);
            if (d.Error != null) { list.Children.Add(Caption("无法读取：" + d.Error)); }
            else
            {
                list.Children.Add(Text($"停止代码 0x{d.Code:X8}{(d.Name.Length > 0 ? "  " + d.Name : "")}", Fs.BodySmall));
                list.Children.Add(Caption(d.Meaning));
                list.Children.Add(Caption("参数：" + string.Join("，", d.Params.Select(p => "0x" + p.ToString("X")))));
            }
            list.Children.Add(new Separator { Margin = new Thickness(0, 8, 0, 8) });
        }
        list.Children.Add(Caption("说明：这里只读取转储文件头中的停止代码与参数，不能精确定位到具体驱动（那需要调试符号）。如果多次出现同一个代码，可按说明的方向排查。"));
        var sv = new ScrollViewer { Content = list, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var res = await Shell.Dialogs.ShowAsync($"蓝屏文件分析（{dumps.Count} 个）", sv, "复制结果", "关闭");
        if (res == ContentDialogResult.Primary)
        {
            Clipboard.SetText(string.Join(Environment.NewLine, dumps.Select(d => d.Error != null ? $"{d.Time:yyyy-MM-dd HH:mm} {Path.GetFileName(d.File)} 无法读取：{d.Error}"
                : $"{d.Time:yyyy-MM-dd HH:mm} {Path.GetFileName(d.File)} 0x{d.Code:X8} {d.Name} 参数 {string.Join(",", d.Params.Select(p => "0x" + p.ToString("X")))}")));
            return "已复制到剪贴板。";
        }
        return null;
    }

    public static async Task<string?> PrinterFixAsync()
    {
        var ok = await Shell.Dialogs.ConfirmAsync("共享打印机连接修复", QuickToolsService.PrinterFixDetails, "确认修复");
        if (!ok) return null;
        return await QuickToolsService.FixSharedPrinterAsync();
    }

    public static async Task<string?> ShutdownAsync()
    {
        var mode = new ComboBox { MinWidth = 220 };
        foreach (var m in new[] { 15, 30, 45, 60, 90, 120, 180, 240 }) mode.Items.Add(new ComboBoxItem { Content = m < 60 ? $"{m} 分钟后" : $"{m / 60.0:0.#} 小时后", Tag = m });
        mode.Items.Add(new ComboBoxItem { Content = "指定时间", Tag = -1 });
        mode.SelectedIndex = 3;
        var time = new System.Windows.Controls.TextBox { Text = DateTime.Now.AddHours(1).ToString("HH:mm"), MinWidth = 120, IsEnabled = false, Margin = new Thickness(0, 8, 0, 0) };
        mode.SelectionChanged += (_, _) => time.IsEnabled = mode.SelectedItem is ComboBoxItem { Tag: -1 };
        var panel = Stack(Caption("选择关机时间（到时会自动关闭所有程序，请提前保存工作）："), mode, time, Caption("「指定时间」格式为 时:分（24 小时制），早于现在的时间表示明天。"));
        if (await Shell.Dialogs.ShowAsync("定时关机", panel, "开始计时") != ContentDialogResult.Primary) return null;
        int seconds;
        if (mode.SelectedItem is ComboBoxItem { Tag: int m2 } && m2 > 0) seconds = m2 * 60;
        else
        {
            if (!TimeSpan.TryParse(time.Text.Trim(), out var ts) || ts.TotalHours >= 24) throw new FriendlyException("时间格式不正确，请输入如 23:30。");
            var target = DateTime.Today.Add(ts);
            if (target <= DateTime.Now) target = target.AddDays(1);
            seconds = (int)Math.Max(60, (target - DateTime.Now).TotalSeconds);
        }
        return await QuickToolsService.ScheduleShutdownAsync(seconds);
    }

    public static async Task<string?> HotspotAsync()
    {
        var info = await QuickToolsService.ReadHotspotAsync();
        if (info.Error != null) throw new FriendlyException(info.Error + "\n也可以在「设置 → 网络和 Internet → 移动热点」中手动开启。");
        var ssid = new System.Windows.Controls.TextBox { Text = info.Ssid, MinWidth = 260 };
        var pass = new System.Windows.Controls.TextBox { Text = info.Passphrase, MinWidth = 260, Margin = new Thickness(0, 0, 0, 8) };
        var panel = Stack(
            Caption(info.IsOn ? $"热点当前已开启，已连接 {info.Clients} 台设备。" : "热点当前未开启。"),
            Caption("热点名称："), ssid, Caption("密码（至少 8 位）："), pass,
            Caption("需要电脑有无线网卡且本身已联网；部分网卡不支持同时连接 Wi-Fi 和开热点。"));
        var res = await Shell.Dialogs.ShowAsync("移动热点", panel, info.IsOn ? "保存并重新开启" : "开启热点", "取消", info.IsOn ? "关闭热点" : null);
        if (res == ContentDialogResult.Secondary) return await QuickToolsService.StopHotspotAsync();
        if (res != ContentDialogResult.Primary) return null;
        if (info.IsOn && (ssid.Text != info.Ssid || pass.Text != info.Passphrase)) await QuickToolsService.StopHotspotAsync();
        return await QuickToolsService.StartHotspotAsync(ssid.Text, pass.Text);
    }

    public static async Task<string?> ResetAppAsync()
    {
        var box = new ComboBox { MinWidth = 260 };
        foreach (var (pkg, name) in QuickToolsService.ResettableApps) box.Items.Add(new ComboBoxItem { Content = name, Tag = pkg });
        box.SelectedIndex = 0;
        var panel = Stack(Caption("选择要重置的系统应用。重置会清除该应用的设置和本地数据（不影响你的文档和照片文件）。"), box);
        if (await Shell.Dialogs.ShowAsync("系统应用重置", panel, "重置") != ContentDialogResult.Primary) return null;
        if (box.SelectedItem is not ComboBoxItem { Tag: string p, Content: string n }) return null;
        return await QuickToolsService.ResetAppAsync(p, n);
    }

    public static async Task<string?> RuntimeCheckAsync()
    {
        var checks = await QuickToolsService.CheckRuntimesAsync();
        var missing = checks.Count(c => c.Installed == false);
        var list = new StackPanel { MinWidth = 520 };
        foreach (var c in checks)
        {
            var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = Stack(Text(c.Name, Fs.BodySmall, true), Caption(c.Detail + (c.Note != null ? "  ·  " + c.Note : "")));
            g.Children.Add(left);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (c.Installed == true) right.Children.Add(MakePill("已安装", PillTone.Success));
            else
            {
                right.Children.Add(MakePill("缺少", PillTone.Caution));
                var c0 = c;
                if (c.WingetId != null)
                {
                    var b = Btn("安装", Glyphs.Download, async () => await InstallRuntimeAsync(c0), true);
                    b.Margin = new Thickness(8, 0, 0, 0);
                    right.Children.Add(b);
                }
                else if (c.Name.Contains("3.5"))
                {
                    var b = Btn("启用", null, async () =>
                    {
                        try { Shell.Toast.Success(c0.Name, await RunWithLogAsync("启用 .NET Framework 3.5", QuickToolsService.EnableNetFx3Async) ?? ""); }
                        catch (Exception e) { Shell.ShowError(c0.Name, e); }
                    }, true);
                    b.Margin = new Thickness(8, 0, 0, 0);
                    right.Children.Add(b);
                }
                if (c.Url != null)
                {
                    var link = new HyperlinkButton { Content = "官方下载", NavigateUri = c.Url, Margin = new Thickness(4, 0, 0, 0) };
                    right.Children.Add(link);
                }
            }
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            list.Children.Add(g);
        }
        var head = Caption(missing == 0 ? "常用运行库都已安装。如果游戏仍闪退，可尝试更新显卡驱动、以管理员身份运行或校验游戏文件完整性。"
            : $"缺少 {missing} 项。点「安装」通过微软官方的 winget 源静默安装（需要联网），或点「官方下载」手动安装。");
        head.Margin = new Thickness(0, 0, 0, 8);
        var sv = new ScrollViewer { Content = Stack(head, list), MaxHeight = 480, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        await Shell.Dialogs.ShowAsync("游戏闪退检测：运行库", sv, "", "关闭");
        return null;
    }

    private static async Task InstallRuntimeAsync(QuickToolsService.RuntimeCheck c)
    {
        if (!(await WingetLocator.EnsureAsync()).Ready) { Shell.Toast.Info(c.Name, "没有可用的 winget，请点「官方下载」手动安装，或先在工具中心「安装官方 winget」。"); return; }
        var item = new SoftwareItem { Id = c.WingetId!, Name = c.Name, Category = "系统必备" };
        Shell.Toast.Info(c.Name, "正在通过 winget 下载并安装，请稍候…");
        try
        {
            await RunWithLogAsync("安装 " + c.Name, async log =>
            {
                await WingetService.InstallAsync(item, l => log?.Invoke(l));
                return $"{c.Name} 安装完成。";
            });
            Shell.Toast.Success(c.Name, "安装完成，可以重新检测确认。");
        }
        catch (Exception e) { Shell.ShowError(c.Name, e); }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using YiWeiPCToolbox.Core;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;
using Button = System.Windows.Controls.Button;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>首页的快捷入口与「待处理」状态卡片。</summary>
public partial class DashboardPage
{
    private UniformGrid? _statusGrid;
    private UniformGrid? _catGrid;

    /// <summary>首页快捷入口（一排大图标）。</summary>
    private static readonly (string Title, SymbolRegular Symbol, Type Page)[] QuickList =
    {
        ("垃圾清理", SymbolRegular.Broom24, typeof(CleanupPage)),
        ("软件更新", SymbolRegular.ArrowCircleUp24, typeof(SoftwareUpdatePage)),
        ("驱动检测", SymbolRegular.DeveloperBoard24, typeof(DriverPage)),
        ("启动加速", SymbolRegular.Rocket24, typeof(StartupPage)),
        ("工具中心", SymbolRegular.Toolbox24, typeof(ToolCenterPage)),
        ("图标修复", SymbolRegular.Image24, typeof(IconRepairPage)),
        ("4K 壁纸", SymbolRegular.ImageMultiple24, typeof(WallpaperPage)),
        ("功能大全", SymbolRegular.GridDots24, typeof(AllToolsPage)),
    };

    private bool _guardBuilt;

    /// <summary>
    /// 主视觉底部的三个小入口：安全防护（安全中心报告的杀毒软件实时防护状态）、开机用时（系统诊断日志里最近一次开机用时）、
    /// 陪伴天数（本程序数据目录的创建日期）。读不到就如实显示「无法读取」。
    /// </summary>
    private async Task BuildGuardRowAsync()
    {
        if (_guardBuilt) return;
        _guardBuilt = true;
        var av = GuardEntry(SymbolRegular.ShieldCheckmark24, "安全防护", "读取中…", typeof(VirusScanPage));
        var boot = GuardEntry(SymbolRegular.Timer24, "开机用时", "读取中…", typeof(BootTimePage));
        var days = GuardEntry(SymbolRegular.HeartPulse24, "一维PC工具箱", "读取中…", typeof(HistoryPage));
        GuardRow.Children.Add(av.Card);
        GuardRow.Children.Add(boot.Card);
        GuardRow.Children.Add(days.Card);

        try
        {
            var created = Directory.GetCreationTime(AppInfo.DataDir);
            var n = Math.Max(1, (int)(DateTime.Now.Date - created.Date).TotalDays + 1);
            days.Main.Text = $"已陪伴 {n} 天";
            days.Sub.Text = $"自 {created:yyyy-MM-dd} 首次运行";
        }
        catch { days.Main.Text = "无法读取"; }

        var avList = await Task.Run(Services.SecurityExtras.ReadAntivirus);
        if (avList.Count == 0) { av.Main.Text = "无法读取"; av.Sub.Text = "安全中心没有返回杀毒软件信息"; }
        else
        {
            var on = avList.Where(a => a.RealtimeOn).ToList();
            av.Main.Text = on.Count > 0 ? "实时防护已开启" : "实时防护未开启";
            av.Main.Foreground = Palette.Brush(on.Count > 0 ? Palette.Success : Palette.Danger);
            av.Sub.Text = string.Join("、", (on.Count > 0 ? on : avList).Select(a => a.Name));
        }

        var last = await Task.Run(() => Services.BootAnalysisService.ReadBoots(1));
        if (last.Error != null || last.Boots.Count == 0) { boot.Main.Text = "无法读取"; boot.Sub.Text = last.Error ?? "系统没有记录开机用时"; }
        else
        {
            var b = last.Boots[0];
            boot.Main.Text = $"{b.BootMs / 1000.0:0.0} 秒";
            boot.Sub.Text = $"{b.Time:M月d日 HH:mm} 那次开机";
        }
    }

    private static (Border Card, TextBlock Main, TextBlock Sub) GuardEntry(SymbolRegular symbol, string title, string main, Type page)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var tile = SymbolTile(symbol, Palette.Brand, 38);
        tile.CornerRadius = new CornerRadius(19);
        g.Children.Add(tile);
        var mainT = Text(main, Fs.Body, true, wrap: false);
        var sub = Caption("", false);
        var t = Stack(Caption(title, false), mainT, sub);
        t.Margin = new Thickness(12, 0, 4, 0);
        t.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        var card = Card(g, new Thickness(0, 0, 8, 0), new Thickness(16, 12, 16, 12));
        card.CornerRadius = new CornerRadius(14);
        return (Clickable(card, () => Shell.Navigate(page), title), mainT, sub);
    }

    private void BuildCategories()
    {
        _ = BuildGuardRowAsync();
        if (_catGrid != null) { RefreshStatus(); return; }

        _catGrid = new UniformGrid { Columns = QuickList.Length, Margin = new Thickness(-4, 12, -4, 0) };
        foreach (var q in QuickList) _catGrid.Children.Add(QuickTile(q.Title, q.Symbol, q.Page));
        CategoryHost.Children.Add(_catGrid);

        var statusTitle = new TextBlock { Text = "待处理" };
        statusTitle.SetResourceReference(StyleProperty, "SectionTitle");
        statusTitle.Margin = new Thickness(0, 20, 0, 8);
        _statusGrid = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 0, -4, 0) };
        CategoryHost.Children.Add(statusTitle);
        CategoryHost.Children.Add(_statusGrid);
        RefreshStatus();
        SizeChanged += (_, e) =>
        {
            if (_catGrid != null) _catGrid.Columns = e.NewSize.Width < 820 ? 4 : QuickList.Length;
            if (_statusGrid != null) _statusGrid.Columns = e.NewSize.Width < 760 ? 1 : 3;
        };
        Shell.BadgesChanged += RefreshStatus;
    }

    /// <summary>快捷入口：图标块在上、文字在下，可用键盘操作。</summary>
    private static Button QuickTile(string title, SymbolRegular symbol, Type page)
    {
        var icon = SymbolTile(symbol, Palette.Brand, 48);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var label = Text(title, Fs.BodySmall, false, wrap: false);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = new Thickness(0, 8, 0, 0);
        var b = new Button { Content = Stack(icon, label), ToolTip = title };
        b.SetResourceReference(StyleProperty, "ToolTileButton");
        System.Windows.Automation.AutomationProperties.SetName(b, title);
        b.Click += (_, _) => Shell.Navigate(page);
        return b;
    }

    private void RefreshStatus()
    {
        if (_statusGrid == null) return;
        var s = AppSettings.Current;
        _statusGrid.Children.Clear();
        _statusGrid.Children.Add(StatusCard("软件更新", SymbolRegular.ArrowCircleUp24, Palette.Software,
            s.SoftwareUpdateCount < 0 ? "尚未检查" : s.SoftwareUpdateCount == 0 ? "全部是最新版本" : $"{s.SoftwareUpdateCount} 个软件可更新",
            s.SoftwareLastChecked is { } t1 ? $"上次检查 {t1:MM-dd HH:mm}" : "点击检查已安装软件的新版本", typeof(SoftwareUpdatePage)));
        var drvMain = s.DriverProblemCount < 0 && s.DriverUpdateCount < 0 ? "尚未检查"
            : s.DriverProblemCount > 0 ? $"{s.DriverProblemCount} 个设备有问题"
            : s.DriverUpdateCount > 0 ? $"{s.DriverUpdateCount} 个驱动可更新" : "设备工作正常";
        _statusGrid.Children.Add(StatusCard("驱动", SymbolRegular.DeveloperBoard24, Palette.Driver, drvMain,
            s.DriverLastChecked is { } t2 ? $"上次检查驱动更新 {t2:MM-dd HH:mm}" : "查看问题设备、通过 Windows 更新获取驱动", typeof(DriverPage)));
        _statusGrid.Children.Add(StatusCard("壁纸", SymbolRegular.ImageMultiple24, Palette.Personal,
            s.WallpaperDailyBing ? "每日自动更换：已开启" : "精选 4K 壁纸",
            "必应每日一图、风景、星空、Mac 风格…", typeof(WallpaperPage)));
    }

    private static Border StatusCard(string title, SymbolRegular symbol, System.Windows.Media.Color color, string main, string sub, Type page)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(SymbolTile(symbol, color, 44));
        var t = Stack(Caption(title, false), Text(main, Fs.Subtitle, true, wrap: false), Caption(sub, false));
        t.Margin = new Thickness(16, 0, 8, 0);
        t.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        var arrow = Glyph(Glyphs.ChevronRight, 12, "TextFillColorSecondaryBrush");
        Grid.SetColumn(arrow, 2);
        g.Children.Add(arrow);
        var card = Card(g, new Thickness(4), new Thickness(16, 12, 16, 12));
        return Clickable(card, () => Shell.Navigate(page), $"{title}：{main}");
    }
}

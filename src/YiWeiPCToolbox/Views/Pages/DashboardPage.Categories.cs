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

    private void BuildCategories()
    {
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
        var label = Text(title, 13, false, wrap: false);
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
        var t = Stack(Caption(title, false), Text(main, 16, true, wrap: false), Caption(sub, false));
        t.Margin = new Thickness(14, 0, 8, 0);
        t.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        var arrow = Glyph(Glyphs.ChevronRight, 12, "TextFillColorSecondaryBrush");
        Grid.SetColumn(arrow, 2);
        g.Children.Add(arrow);
        var card = Card(g, new Thickness(4), new Thickness(16, 14, 16, 14));
        return Clickable(card, () => Shell.Navigate(page), $"{title}：{main}");
    }
}

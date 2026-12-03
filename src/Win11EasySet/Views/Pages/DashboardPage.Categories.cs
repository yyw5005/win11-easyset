using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Win11EasySet.Core;
using Wpf.Ui.Controls;
using static Win11EasySet.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Win11EasySet.Views.Pages;

/// <summary>首页的「待处理」状态卡片与「功能分类」入口（彩色图标块 + 悬停上浮效果）。</summary>
public partial class DashboardPage
{
    private UniformGrid? _statusGrid;
    private UniformGrid? _catGrid;

    private static readonly (string Title, string Desc, SymbolRegular Symbol, System.Windows.Media.Color Color, Type Page)[] CategoryList =
    {
        ("体检优化", "评分、一键修复、启动项", SymbolRegular.HeartPulse24, Palette.Health, typeof(HealthCheckPage)),
        ("系统设置", "资源管理器、任务栏、隐私", SymbolRegular.Settings24, Palette.SystemSet, typeof(ExplorerPage)),
        ("软件管理", "更新、卸载、装机必备", SymbolRegular.AppsAddIn24, Palette.Software, typeof(SoftwareUpdatePage)),
        ("驱动管理", "检测与更新设备驱动", SymbolRegular.DeveloperBoard24, Palette.Driver, typeof(DriverPage)),
        ("清理维护", "垃圾清理、系统修复", SymbolRegular.Broom24, Palette.Clean, typeof(CleanupPage)),
        ("磁盘工具", "健康、空间分析、粉碎", SymbolRegular.HardDrive20, Palette.Disk, typeof(DisksPage)),
        ("网络工具", "测速、IP 检测、连接", SymbolRegular.Globe24, Palette.Network, typeof(NetTestPage)),
        ("个性化", "4K 壁纸、任务栏透明", SymbolRegular.ImageMultiple24, Palette.Personal, typeof(WallpaperPage)),
        ("硬件信息", "处理器、显卡、内存", SymbolRegular.DesktopPulse24, Palette.Hardware, typeof(HardwarePage)),
        ("工具箱", "系统常用工具入口", SymbolRegular.Toolbox24, Palette.Toolbox, typeof(ToolboxPage)),
        ("操作历史", "查看并撤销修改", SymbolRegular.History24, Palette.Settings, typeof(HistoryPage)),
        ("设置", "主题、更新、托盘", SymbolRegular.Settings24, Palette.Settings, typeof(SettingsPage)),
    };

    private void BuildCategories()
    {
        if (_catGrid != null) { RefreshStatus(); return; }
        var statusTitle = new TextBlock { Text = "待处理" };
        statusTitle.SetResourceReference(StyleProperty, "SectionTitle");
        statusTitle.Margin = new Thickness(0, 16, 0, 8);
        _statusGrid = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 0, -4, 0) };
        CategoryHost.Children.Add(statusTitle);
        CategoryHost.Children.Add(_statusGrid);
        RefreshStatus();

        var catTitle = new TextBlock { Text = "功能分类" };
        catTitle.SetResourceReference(StyleProperty, "SectionTitle");
        catTitle.Margin = new Thickness(0, 24, 0, 8);
        _catGrid = new UniformGrid { Columns = 4, Margin = new Thickness(-4, 0, -4, 0) };
        foreach (var c in CategoryList) _catGrid.Children.Add(CategoryTile(c.Title, c.Desc, c.Symbol, c.Color, c.Page));
        CategoryHost.Children.Add(catTitle);
        CategoryHost.Children.Add(_catGrid);
        SizeChanged += (_, e) =>
        {
            if (_catGrid != null) _catGrid.Columns = e.NewSize.Width < 900 ? 3 : 4;
            if (_statusGrid != null) _statusGrid.Columns = e.NewSize.Width < 760 ? 1 : 3;
        };
        Shell.BadgesChanged += RefreshStatus;
    }

    private static Border CategoryTile(string title, string desc, SymbolRegular symbol, System.Windows.Media.Color color, Type page)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(SymbolTile(symbol, color, 40));
        var t = Stack(Text(title, 14, true, wrap: false), Caption(desc, false));
        t.Margin = new Thickness(12, 0, 0, 0);
        t.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        var card = Card(g, new Thickness(4), new Thickness(14, 12, 14, 12));
        card.Cursor = Cursors.Hand;
        card.MouseLeftButtonUp += (_, _) => Shell.Navigate(page);
        return HoverLift(card);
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
        card.Cursor = Cursors.Hand;
        card.MouseLeftButtonUp += (_, _) => Shell.Navigate(page);
        return HoverLift(card);
    }
}

using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>功能大全：按模块分组，用图标网格平铺全部功能（含工具中心里的快速修复），支持搜索。</summary>
public sealed class AllToolsPage : ToolPage
{
    private readonly StackPanel _host = new();
    private readonly System.Windows.Controls.TextBox _search;

    public AllToolsPage() : base("功能大全", Glyphs.AllApps, "本程序的全部功能都在这里，按类别排列。也可以用顶部搜索框（支持拼音首字母）直接找到具体设置。")
    {
        _search = Search("在功能大全中筛选（如：清理、驱动、打印机、dy）…", _ => Render());
        _search.Margin = new Thickness(0, 0, 0, 16);
        Add(_search);
        Add(_host);
        Render();
    }

    private void Render()
    {
        var q = _search.Text.Trim();
        _host.Children.Clear();
        var any = false;
        foreach (var m in ModuleCatalog.Modules)
        {
            var pages = m.Pages.Where(p => p.Page != typeof(AllToolsPage)
                                           && (q.Length == 0 || Pinyin.Match(p.Title, q) || p.Desc.Contains(q, StringComparison.OrdinalIgnoreCase) || Pinyin.Match(m.Title, q)))
                .ToList();
            if (pages.Count == 0) continue;
            any = true;
            _host.Children.Add(SectionHeader(m.Title, m.Icon));
            var grid = new AdaptiveGrid { MinItemWidth = 220, Margin = new Thickness(-4, 0, -4, 8) };
            foreach (var p in pages) grid.Children.Add(Tile(p.Title, p.Desc, p.Icon, () => Shell.Navigate(p.Page)));
            _host.Children.Add(grid);
        }

        // 工具中心里的快速修复项也平铺在这里
        var tools = QuickToolCatalog.All.Where(t => q.Length == 0 || Pinyin.Match(t.Title, q) || t.Desc.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Category.Contains(q)).ToList();
        if (tools.Count > 0)
        {
            any = true;
            foreach (var g in tools.GroupBy(t => t.Category))
            {
                _host.Children.Add(SectionHeader("工具中心 · " + g.Key, SymbolRegular.Toolbox24));
                var grid = new AdaptiveGrid { MinItemWidth = 220, Margin = new Thickness(-4, 0, -4, 8) };
                foreach (var t in g) grid.Children.Add(Tile(t.Title, t.Desc, t.Icon, () => Shell.Navigate(typeof(ToolCenterPage), t.Id)));
                _host.Children.Add(grid);
            }
        }
        if (!any) _host.Children.Add(new EmptyState { Glyph = Glyphs.Search, Title = "没有找到相关功能", Description = "换个关键词试试，或使用顶部的全局搜索。" });
    }

    private static FrameworkElement SectionHeader(string title, SymbolRegular icon)
    {
        var i = new SymbolIcon { Symbol = icon, FontSize = Fs.Subtitle, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        i.SetResourceReference(ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        var t = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(StyleProperty, "SectionTitle");
        t.Margin = new Thickness(0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 8) };
        row.Children.Add(i);
        row.Children.Add(t);
        return row;
    }

    public static Button Tile(string title, string desc, SymbolRegular icon, Action onClick)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(SymbolTile(icon, Palette.Brand, 40));
        var t = Stack(Text(title, Fs.Body, true, wrap: false), Caption(desc, false));
        foreach (var tb in t.Children.OfType<TextBlock>()) tb.TextTrimming = TextTrimming.CharacterEllipsis;
        t.Margin = new Thickness(12, 0, 0, 0);
        t.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        var b = new Button { Content = g, ToolTip = desc.Length > 0 ? $"{title}\n{desc}" : title };
        b.SetResourceReference(StyleProperty, "ToolTileButton");
        System.Windows.Automation.AutomationProperties.SetName(b, title);
        b.Click += (_, _) => onClick();
        return b;
    }
}

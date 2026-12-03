using Win11EasySet.Core;
using Win11EasySet.Services;
using Win11EasySet.Tweaks;
using Win11EasySet.Views.Pages;

namespace Win11EasySet.Views;

public sealed class SearchItem
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public string Glyph { get; init; } = Glyphs.Search;
    public string Extra { get; init; } = "";
    public required Action Execute { get; init; }

    private string? _initials;
    public string Initials => _initials ??= Pinyin.Initials(Title);

    public override string ToString() => Title;
}

/// <summary>全局搜索索引：设置项、页面、工具、服务、软件……支持中文、英文与拼音首字母。</summary>
public static class SearchIndex
{
    private static List<SearchItem>? _items;

    public static IReadOnlyList<SearchItem> Items => _items ??= Build();

    private static List<SearchItem> Build()
    {
        var list = new List<SearchItem>();
        var pageOf = new Dictionary<TweakCategory, Type>
        {
            [TweakCategory.Explorer] = typeof(ExplorerPage),
            [TweakCategory.Taskbar] = typeof(TaskbarPage),
            [TweakCategory.Appearance] = typeof(AppearancePage),
            [TweakCategory.Privacy] = typeof(PrivacyPage),
            [TweakCategory.System] = typeof(SystemPage),
            [TweakCategory.Update] = typeof(UpdatePage),
            [TweakCategory.Performance] = typeof(PerformancePage),
            [TweakCategory.Defender] = typeof(DefenderPage),
        };

        foreach (var t in TweakCatalog.All)
        {
            var page = pageOf[t.Category];
            list.Add(new SearchItem
            {
                Title = t.Title, Subtitle = $"{t.CategoryInfo.Title} · {t.Description}", Glyph = t.Glyph,
                Extra = string.Join(" ", t.Keywords) + " " + t.Id,
                Execute = () => Shell.Navigate(page, t.Id),
            });
        }

        (string Title, string Glyph, Type Page, string Extra)[] pages =
        {
            ("系统概览", Glyphs.Home, typeof(DashboardPage), "首页 仪表盘 cpu 内存 显卡 激活"),
            ("资源管理器", Glyphs.Folder, typeof(ExplorerPage), "explorer"),
            ("任务栏与开始", Glyphs.TaskView, typeof(TaskbarPage), "taskbar start"),
            ("外观", Glyphs.Personalize, typeof(AppearancePage), "主题 深色"),
            ("右键菜单管理", Glyphs.BulletedList, typeof(ContextMenuPage), "context menu shellex"),
            ("隐私与通知", Glyphs.Lock, typeof(PrivacyPage), "privacy"),
            ("Microsoft Defender", Glyphs.Shield, typeof(DefenderPage), "杀毒 安全中心"),
            ("系统与电源", Glyphs.Settings, typeof(SystemPage), "power"),
            ("Windows 更新", Glyphs.Sync, typeof(UpdatePage), "update"),
            ("游戏与性能", Glyphs.Game, typeof(PerformancePage), "game performance"),
            ("启动项管理", Glyphs.PowerButton, typeof(StartupPage), "开机启动 自启动 startup run"),
            ("服务优化", Glyphs.Manage, typeof(ServicesPage), "services"),
            ("预装应用卸载", Glyphs.Package, typeof(AppsPage), "appx uwp 卸载 自带应用"),
            ("常用软件", Glyphs.Shop, typeof(SoftwarePage), "winget 安装软件"),
            ("磁盘清理", Glyphs.Broom, typeof(CleanupPage), "垃圾 清理 c盘 空间"),
            ("网络工具", Glyphs.Network, typeof(NetworkPage), "dns hosts winsock"),
            ("工具箱", Glyphs.Repair, typeof(ToolboxPage), "tools"),
            ("操作历史", Glyphs.History, typeof(HistoryPage), "撤销 回滚 日志 log"),
            ("设置与关于", Glyphs.Settings, typeof(SettingsPage), "主题 更新 导出 导入 配置 许可"),
        };
        foreach (var p in pages)
            list.Add(new SearchItem { Title = p.Title, Subtitle = "页面", Glyph = p.Glyph, Extra = p.Extra, Execute = () => Shell.Navigate(p.Page) });

        foreach (var tool in ToolboxService.SystemTools.Concat(ToolboxService.SpecialFolders))
            list.Add(new SearchItem { Title = tool.Title, Subtitle = $"{tool.Group} · {tool.Description}", Glyph = tool.Glyph, Extra = tool.Description, Execute = tool.Open });

        foreach (var s in ServiceOptimizer.Catalog)
            list.Add(new SearchItem { Title = s.Title, Subtitle = "服务优化 · " + s.Name, Glyph = Glyphs.Manage, Extra = s.Name, Execute = () => Shell.Navigate(typeof(ServicesPage), s.Name) });

        foreach (var sw in WingetService.Catalog)
            list.Add(new SearchItem { Title = sw.Name, Subtitle = "常用软件 · " + sw.Description, Glyph = Glyphs.Download, Extra = sw.Id, Execute = () => Shell.Navigate(typeof(SoftwarePage), sw.Id) });

        list.Add(new SearchItem { Title = "推荐方案（一键优化）", Subtitle = "只包含安全项，先显示对比清单", Glyph = Glyphs.Lightbulb, Extra = "优化 推荐", Execute = () => _ = Shell.ApplyRecommendedAsync() });
        list.Add(new SearchItem { Title = "创建系统还原点", Subtitle = "修改前的完整系统备份", Glyph = Glyphs.UpdateRestore, Extra = "备份 还原", Execute = () => _ = Shell.CreateRestorePointAsync() });
        list.Add(new SearchItem { Title = "刷新 DNS 缓存", Subtitle = "网络工具 · ipconfig /flushdns", Glyph = Glyphs.Network, Extra = "flushdns", Execute = () => Shell.Navigate(typeof(NetworkPage)) });
        list.Add(new SearchItem { Title = "编辑 hosts 文件", Subtitle = "网络工具 · 以管理员身份用记事本打开", Glyph = Glyphs.Edit, Extra = "hosts", Execute = () => Shell.Navigate(typeof(NetworkPage), "hosts") });
        list.Add(new SearchItem { Title = "浏览器强制深色网页", Subtitle = "工具箱 · Edge / Chrome flags 指引", Glyph = Glyphs.Brightness, Extra = "dark mode flags 夜间", Execute = () => Shell.Navigate(typeof(ToolboxPage), "darkweb") });
        return list;
    }

    public static IEnumerable<SearchItem> Query(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Enumerable.Empty<SearchItem>();
        var q = text.Trim();
        var ql = q.ToLowerInvariant().Replace(" ", "");
        var ascii = ql.All(c => c < 0x80);
        return Items
            .Select(i =>
            {
                double score = 0;
                if (i.Title.Contains(q, StringComparison.OrdinalIgnoreCase)) score = i.Title.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 10 : 8;
                else if (ascii && i.Initials.StartsWith(ql, StringComparison.Ordinal)) score = 7;
                else if (ascii && i.Initials.Contains(ql, StringComparison.Ordinal)) score = 5;
                else if (i.Extra.Contains(q, StringComparison.OrdinalIgnoreCase)) score = 4;
                else if (i.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase)) score = 2;
                return (i, score);
            })
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .ThenBy(x => x.i.Title.Length)
            .Select(x => x.i);
    }
}

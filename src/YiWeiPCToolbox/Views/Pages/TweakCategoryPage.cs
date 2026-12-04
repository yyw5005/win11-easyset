using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Tweaks;
using YiWeiPCToolbox.ViewModels;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>
/// 设置分类页的通用实现：所有设置项都来自 TweakCatalog 数据表，按分类生成卡片。
/// 各分类页只是传入不同分类的子类，便于导航与搜索定位。
/// </summary>
public abstract class TweakCategoryPage : Page, IHighlightable, IRefreshable
{
    private readonly CategoryInfo _info;
    private readonly ObservableCollection<TweakItemViewModel> _items = new();
    private readonly ItemsControl _list;
    private readonly ContentControl _host = new();
    private readonly TextBlock _summary;
    private bool _loadedOnce;
    private string? _pendingHighlight;

    protected StackPanel Root { get; }

    protected TweakCategoryPage(TweakCategory category)
    {
        _info = Categories.Get(category);
        Title = _info.Title;
        foreach (var t in TweakCatalog.InCategory(category)) _items.Add(new TweakItemViewModel(t));

        Root = new StackPanel();
        Root.SetResourceReference(StyleProperty, "PageContent");

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var restoreAll = new Button { Content = "本页全部还原默认", Margin = new Thickness(0, 0, 8, 0), Icon = Icon(Glyphs.Undo) };
        restoreAll.Click += async (_, _) => await RestoreAllAsync();
        var refresh = new Button { Content = "刷新", Icon = Icon(Glyphs.Refresh) };
        refresh.Click += async (_, _) => await RefreshAsync();
        actions.Children.Add(restoreAll);
        actions.Children.Add(refresh);

        Root.Children.Add(new PageHeader { Glyph = _info.Glyph, Title = _info.Title, Subtitle = _info.Subtitle, Content = actions });

        _summary = new TextBlock { Margin = new Thickness(0, 0, 0, 12) };
        _summary.SetResourceReference(StyleProperty, "CaptionText");
        Root.Children.Add(_summary);

        _list = new ItemsControl { ItemsSource = _items };
        _list.SetResourceReference(ItemsControl.ItemTemplateProperty, "TweakCardTemplate");
        _host.Content = Skeleton.CardList(Math.Min(_items.Count, 6));
        Root.Children.Add(_host);

        Content = Root;
        Loaded += async (_, _) => await OnShownAsync();
        Shell.TweaksChanged += () => { if (IsLoaded) _ = RefreshAsync(); };
    }

    protected static IconElement Icon(string glyph) => new FontIcon { Glyph = glyph, FontFamily = new System.Windows.Media.FontFamily(Glyphs.FontFamily) };

    /// <summary>在卡片列表之前插入额外内容（说明、提示条等）。</summary>
    protected void InsertBeforeList(UIElement element) => Root.Children.Insert(Root.Children.IndexOf(_summary), element);

    private async Task OnShownAsync()
    {
        if (!_loadedOnce)
        {
            _loadedOnce = true;
            await RefreshAsync();
            _host.Content = _list;
            if (_pendingHighlight != null)
            {
                var id = _pendingHighlight;
                _pendingHighlight = null;
                _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Highlight(id));
            }
        }
        else
        {
            await RefreshAsync();
        }
    }

    public async Task RefreshAsync()
    {
        await Task.WhenAll(_items.Select(i => i.LoadAsync()));
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var modified = _items.Count(i => i.IsModified && !i.Tweak.IsActionOnly);
        var unsupported = _items.Count(i => !i.IsSupported);
        _summary.Text = $"共 {_items.Count} 项 · 已修改 {modified} 项" + (unsupported > 0 ? $" · {unsupported} 项不适用于当前系统版本" : "") +
                        " · 每次修改前都会自动备份注册表，可在「操作历史」中撤销";
    }

    private async Task RestoreAllAsync()
    {
        var wanted = _items.Where(i => i.Tweak.DefaultKey != null && i.IsSupported && i.State != i.Tweak.DefaultKey)
            .Select(i => (i.Tweak, i.Tweak.DefaultKey!)).ToList();
        await Shell.ApplyBatchAsync($"还原默认 · {_info.Title}", "以下项目将还原为 Windows 默认值：", wanted);
        await RefreshAsync();
    }

    public void Highlight(string id)
    {
        var vm = _items.FirstOrDefault(i => i.Id == id);
        if (vm == null) return;
        if (!ReferenceEquals(_host.Content, _list))
        {
            // 列表还在加载（显示骨架屏），加载完成后再定位
            _pendingHighlight = id;
            return;
        }
        if (_list.ItemContainerGenerator.ContainerFromItem(vm) is FrameworkElement fe) fe.BringIntoView();
        vm.Flash();
    }
}

public sealed class ExplorerPage : TweakCategoryPage { public ExplorerPage() : base(TweakCategory.Explorer) { } }
public sealed class TaskbarPage : TweakCategoryPage
{
    public TaskbarPage() : base(TweakCategory.Taskbar)
    {
        InsertBeforeList(new InfoBar
        {
            Title = "关于 24H2 的 UCPD 保护",
            Message = "Windows 11 24H2 的「用户选择保护驱动（UCPD）」会拒绝第三方程序修改少数任务栏键（如小组件按钮）。遇到时本工具会提示并引导到系统设置手动更改，不会强行绕过。",
            Severity = InfoBarSeverity.Informational, IsOpen = true, IsClosable = true, Margin = new Thickness(0, 0, 0, 16),
        });
    }
}
public sealed class AppearancePage : TweakCategoryPage { public AppearancePage() : base(TweakCategory.Appearance) { } }
public sealed class PrivacyPage : TweakCategoryPage { public PrivacyPage() : base(TweakCategory.Privacy) { } }
public sealed class SystemPage : TweakCategoryPage { public SystemPage() : base(TweakCategory.System) { } }
public sealed class UpdatePage : TweakCategoryPage { public UpdatePage() : base(TweakCategory.Update) { } }
public sealed class PerformancePage : TweakCategoryPage { public PerformancePage() : base(TweakCategory.Performance) { } }
public sealed class DefenderPage : TweakCategoryPage
{
    public DefenderPage() : base(TweakCategory.Defender)
    {
        InsertBeforeList(new InfoBar
        {
            Title = "本页只提供官方入口与组策略开关",
            Message = "本工具不会以任何方式绕过 Defender 的篡改防护，也不捆绑 NSudo、MinSudo 等提权工具。关闭实时保护会让电脑处于无防护状态，请只在排查问题时临时使用，并及时还原。",
            Severity = InfoBarSeverity.Warning, IsOpen = true, IsClosable = false, Margin = new Thickness(0, 0, 0, 16),
        });
    }
}

using System.Windows;
using System.Windows.Threading;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Views;
using YiWeiPCToolbox.Views.Pages;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace YiWeiPCToolbox;

public partial class MainWindow : FluentWindow
{
    private readonly PageProvider _pages = new();

    public MainWindow()
    {
        InitializeComponent();
        Shell.Window = this;
        Shell.Toast.Attach(ToastHost);
        Shell.Dialogs.Attach(DialogHost);

        WindowBackdropType = App.Backdrop;
        if (AppSettings.Current.Theme == "system")
            SystemThemeWatcher.Watch(this, App.Backdrop, !AppSettings.Current.UseBrandAccent);

        RootNavigation.SetPageProviderService(_pages);
        UpdateBadges();
        Shell.BadgesChanged += UpdateBadges;
        SoftwareUpdateService.CountChanged += UpdateBadges;

        // 导航图标：全部中性灰，当前页的图标改为实心并使用主题蓝
        RootNavigation.Navigated += (_, _) => Dispatcher.BeginInvoke(SyncNavIcons, DispatcherPriority.Background);

        SearchBox.TextChanged += OnSearchTextChanged;
        SearchBox.SuggestionChosen += OnSuggestionChosen;
        SearchBox.QuerySubmitted += OnQuerySubmitted;

        Loaded += (_, _) =>
        {
            RootNavigation.Navigate(typeof(DashboardPage));
            if (!AppSettings.Current.NavPaneOpen) RootNavigation.IsPaneOpen = false;
            if (!SystemActions.IsAdmin())
                Shell.Toast.Warning("未以管理员身份运行", "大部分系统设置需要管理员权限，请右键程序选择「以管理员身份运行」。");
        };
        SizeChanged += (_, e) =>
        {
            // 窄窗口时自动收起导航栏，保证内容区宽度
            if (e.NewSize.Width < 1100 && RootNavigation.IsPaneOpen) RootNavigation.IsPaneOpen = false;
            else if (e.NewSize.Width >= 1100 && e.PreviousSize.Width < 1100 && AppSettings.Current.NavPaneOpen) RootNavigation.IsPaneOpen = true;
        };
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // 任务栏效果需要本程序保持运行：关闭窗口时缩到托盘
        if (!App.Exiting && (TaskbarService.IsRunning || AppSettings.Current.KeepInTray))
        {
            e.Cancel = true;
            Hide();
            TrayIcon.Show();
            return;
        }
        if (!App.Exiting)
        {
            try { if (TaskbarService.IsRunning) TaskbarService.Stop(); } catch { }
            TrayIcon.Hide();
        }
        base.OnClosing(e);
    }

    /// <summary>导航栏角标：软件可更新数量；驱动问题设备 + 可用驱动更新数量。数据都来自上次真实检查的结果。</summary>
    public void UpdateBadges()
    {
        var s = AppSettings.Current;
        SoftwareUpdateNav.InfoBadge = s.SoftwareUpdateCount > 0
            ? new InfoBadge { Value = s.SoftwareUpdateCount > 99 ? "99+" : s.SoftwareUpdateCount.ToString(), Severity = InfoBadgeSeverity.Attention }
            : null;
        var d = Math.Max(0, s.DriverProblemCount) + Math.Max(0, s.DriverUpdateCount);
        DriverNav.InfoBadge = d > 0
            ? new InfoBadge { Value = d > 99 ? "99+" : d.ToString(), Severity = s.DriverProblemCount > 0 ? InfoBadgeSeverity.Critical : InfoBadgeSeverity.Attention }
            : null;
    }

    private void SyncNavIcons()
    {
        var selected = RootNavigation.SelectedItem;
        foreach (var item in RootNavigation.MenuItems.OfType<NavigationViewItem>().Concat(RootNavigation.FooterMenuItems.OfType<NavigationViewItem>()))
        {
            if (item.Icon is not SymbolIcon icon) continue;
            var on = ReferenceEquals(item, selected);
            icon.Filled = on;
            if (on) icon.SetResourceReference(ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            else icon.ClearValue(ForegroundProperty);
        }
    }

    private async void OnRestorePointClick(object sender, RoutedEventArgs e) => await Shell.CreateRestorePointAsync();

    public void ApplyBackdrop()
    {
        WindowBackdropType = App.Backdrop;
        SystemThemeWatcher.UnWatch(this);
        if (AppSettings.Current.Theme == "system") SystemThemeWatcher.Watch(this, App.Backdrop, !AppSettings.Current.UseBrandAccent);
    }

    public void NavigateTo(Type pageType, string? highlightId)
    {
        RootNavigation.Navigate(pageType);
        if (highlightId == null) return;
        // 等待页面加载与过渡动画完成后再高亮
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_pages.Get(pageType) is IHighlightable h) h.Highlight(highlightId);
        };
        timer.Start();
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        args.Handled = true; // 使用自己的拼音匹配，替代控件默认过滤
        var results = SearchIndex.Query(args.Text).Take(12).ToList();
        sender.ItemsSource = results;
        sender.IsSuggestionListOpen = results.Count > 0 && !string.IsNullOrWhiteSpace(args.Text);
    }

    private void OnSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is SearchItem item) Execute(item);
    }

    private void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var first = SearchIndex.Query(args.QueryText).FirstOrDefault();
        if (first != null) Execute(first);
    }

    private void Execute(SearchItem item)
    {
        SearchBox.IsSuggestionListOpen = false;
        SearchBox.Text = string.Empty;
        try
        {
            item.Execute();
        }
        catch (Exception e)
        {
            Shell.ShowError(item.Title, e);
        }
    }

    /// <summary>页面实例缓存：导航时复用同一个页面对象，便于搜索跳转后高亮。</summary>
    private sealed class PageProvider : INavigationViewPageProvider
    {
        private readonly Dictionary<Type, object> _cache = new();

        public object? GetPage(Type pageType)
        {
            if (!_cache.TryGetValue(pageType, out var page))
            {
                page = Activator.CreateInstance(pageType)!;
                _cache[pageType] = page;
            }
            return page;
        }

        public object? Get(Type t) => _cache.GetValueOrDefault(t);
    }
}

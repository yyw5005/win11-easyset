using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Controls.Glass;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Views;
using YiWeiPCToolbox.Views.Pages;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using MenuItem = System.Windows.Controls.MenuItem;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox;

public partial class MainWindow : FluentWindow
{
    private readonly Dictionary<Type, object> _pageCache = new();
    private readonly Dictionary<string, Button> _moduleButtons = new();
    private readonly Dictionary<string, Type> _lastPageOfModule = new();
    private readonly Dictionary<Type, Button> _subNavButtons = new();
    private readonly Dictionary<string, CountBadge> _moduleBadges = new();
    private readonly Dictionary<string, (Border Tile, SymbolIcon Icon)> _moduleTiles = new();
    private string? _selectedModuleKey;

    private static readonly Brush TileIdle = Freeze(new LinearGradientBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 90));
    private static readonly Brush TileStroke = Freeze(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush TileSelected = Freeze(new LinearGradientBrush(Colors.White, Color.FromRgb(0xE8, 0xF0, 0xFF), 90));
    private static readonly Brush BrandBrushCode = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    /// <summary>顶部模块选中态：白色方块 + 品牌蓝图标 + 轻微弹跳。</summary>
    private void SelectModuleTile(string key)
    {
        if (_selectedModuleKey == key) return;
        _selectedModuleKey = key;
        foreach (var (k, (tile, icon)) in _moduleTiles)
        {
            var on = k == key;
            tile.Background = on ? TileSelected : TileIdle;
            tile.BorderBrush = on ? Brushes.Transparent : TileStroke;
            icon.Foreground = on ? BrandBrushCode : Brushes.White;
            tile.Effect = on ? new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(0x0B, 0x2A, 0x8A), BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.35 } : null;
            if (on) YiWeiPCToolbox.Controls.Motion.Pop(tile);
        }
    }
    private AppModule? _currentModule;
    private Type? _currentPage;
    private readonly GlassLens _moduleLens;
    private readonly GlassLens _subNavLens;

    public MainWindow()
    {
        InitializeComponent();
        FitToWorkArea(Width, Height, center: true);
        Shell.Window = this;
        Shell.Toast.Attach(ToastHost);
        Shell.Dialogs.Attach(DialogHost);

        // v1.9.0 液态玻璃：窗口材质（Win11 DWM 系统背景 / Win10 亚克力 / 自动退回不透明）+ 氛围层 + 选中透镜
        GlassBackdrop.Attach(this);
        GlassFx.AttachAmbience(Ambience);
        HeaderBand.SizeChanged += (_, e) =>
        {
            Ambience.RowDefinitions[0].Height = new GridLength(e.NewSize.Height);
            GlassFx.ScheduleSnapshot();
        };
        // v1.9.1：模块透镜的内缩与模块按钮的高亮底（Bd，上 4 下 6）完全一致；品牌色带上不画外阴影
        // （深蓝阴影在蓝底上像一个错位的方框，真机截图里的「蓝色框没对齐」就是它）
        _moduleLens = new GlassLens(ModuleLensLayer, GlassKind.OnBrand, 10) { Inset = new Thickness(0, 4, 0, 6) };
        _moduleLens.Surface.Elevation = 0;
        // v1.9.1：二级导航按钮高 40（下边距 2 不在按钮内），透镜不再额外内缩 2px，圆角与按钮高亮底统一为 8
        _subNavLens = new GlassLens(SubNavLensLayer, GlassKind.Clear, 8);
        GlassFx.Changed += SyncLenses;
        WindowBackdropType = GlassBackdrop.WpfUiBackdrop;
        if (AppSettings.Current.Theme == "system")
            SystemThemeWatcher.Watch(this, GlassBackdrop.WpfUiBackdrop, !AppSettings.Current.UseBrandAccent);

        HeaderVersion.Text = AppInfo.VersionText;
        StatusVersion.Text = $"{AppInfo.AppName} {AppInfo.VersionText}";
        StatusAdmin.Text = SystemActions.IsAdmin() ? "已以管理员身份运行" : "未以管理员身份运行（部分功能不可用）";

        BuildModuleBar();
        // 模块按钮因窗口宽度变化、按压动效等改变位置后，角标跟着重新定位
        ModuleBar.SizeChanged += (_, _) => PlaceModuleBadges();
        ModuleBar.LayoutUpdated += (_, _) => PlaceModuleBadges();
        UpdateBadges();
        Shell.BadgesChanged += UpdateBadges;
        SoftwareUpdateService.CountChanged += UpdateBadges;

        ContentFrame.Navigated += (_, _) =>
        {
            while (ContentFrame.CanGoBack) ContentFrame.RemoveBackEntry();
        };

        WireSearch();

        Loaded += (_, _) =>
        {
            try { AppIconService.SetDpiScale(VisualTreeHelper.GetDpi(this).DpiScaleX); } catch { }
            NavigateTo(typeof(DashboardPage), null);
            if (!SystemActions.IsAdmin() && !Smoke.Enabled)
                Shell.Toast.Warning("未以管理员身份运行", "大部分系统设置需要管理员权限，请右键程序选择「以管理员身份运行」。");
            Smoke.Write("READY", "主窗口已显示");
            Smoke.StartCommands(OnSmokeCommand);
            Smoke.StartWatchdog(Dispatcher);
        };
        DpiChanged += (_, e) => AppIconService.SetDpiScale(e.NewDpi.DpiScaleX);
        SizeChanged += (_, e) => ApplyResponsive(e.NewSize.Width);
        StateChanged += (_, _) => SyncMaxGlyph();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // 任务栏效果需要本程序保持运行：关闭窗口时缩到托盘
        if (!App.Exiting && (TaskbarService.IsRunning || AppSettings.Current.KeepInTray || Views.FloatingMonitor.IsOpen))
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

    // ───────────────────────── 顶部模块入口 ─────────────────────────

    private void BuildModuleBar()
    {
        foreach (var m in ModuleCatalog.Modules)
        {
            // v1.5：大图标放在圆角「玻璃」方块里（白色半透明底 + 顶部高光），选中时方块变白、图标变品牌蓝
            var icon = new SymbolIcon { Symbol = m.Icon, FontSize = 26, Filled = true, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var tile = new Border
            {
                Width = 48, Height = 48, CornerRadius = new CornerRadius(15), HorizontalAlignment = HorizontalAlignment.Center,
                Background = TileIdle, BorderBrush = TileStroke, BorderThickness = new Thickness(1), Child = icon,
            };
            _moduleTiles[m.Key] = (tile, icon);
            var text = new TextBlock { Text = m.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            // v1.11.0：角标放在独立的覆盖层（ModuleBadgeLayer），定位到图标方块外沿右上角，完整显示数字；
            // 以前放在按钮内容里，内容高度略超出时会被布局裁剪，只露出半个红点
            var badge = new CountBadge(onBrand: true);
            _moduleBadges[m.Key] = badge;
            ModuleBadgeLayer.Children.Add(badge);
            badge.SizeChanged += (_, _) => PlaceModuleBadges();
            badge.IsVisibleChanged += (_, _) => PlaceModuleBadges();
            var iconHost = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
            iconHost.Children.Add(tile);
            var content = new StackPanel();
            content.Children.Add(iconHost);
            content.Children.Add(text);
            var b = new Button
            {
                // v1.9.1：去掉列出全部子页面的大提示框（会挡住页面标题）；模块名本身已经说明用途
                Content = content, Tag = m.Key, MinWidth = 92, Height = 96, Margin = new Thickness(2, 0, 2, 0),
            };
            b.SetResourceReference(StyleProperty, "ModuleTabButton");
            System.Windows.Automation.AutomationProperties.SetName(b, m.Title);
            System.Windows.Automation.AutomationProperties.SetAutomationId(b, "module_" + m.Key);
            b.Click += (_, _) => OpenModule(m);
            _moduleButtons[m.Key] = b;
            ModuleBar.Children.Add(b);
        }
    }

    /// <summary>把每个模块角标放到对应图标方块的右上角外沿：角标左边缘压在方块右边内 8px，上边高出方块 7px。</summary>
    private void PlaceModuleBadges()
    {
        foreach (var (key, badge) in _moduleBadges)
        {
            if (badge.Visibility != Visibility.Visible || !_moduleTiles.TryGetValue(key, out var t) || !t.Tile.IsLoaded) continue;
            try
            {
                var p = t.Tile.TranslatePoint(new Point(t.Tile.ActualWidth, 0), ModuleBadgeLayer);
                Canvas.SetLeft(badge, Math.Round(p.X - 8));
                Canvas.SetTop(badge, Math.Round(p.Y - 7));
            }
            catch (InvalidOperationException) { }
        }
    }

    private void OpenModule(AppModule m)
    {
        var target = _lastPageOfModule.TryGetValue(m.Key, out var last) && m.SubNav ? last : m.Pages[0].Page;
        NavigateTo(target, null);
    }

    /// <summary>窄窗口：模块按钮收窄、二级导航变窄，保证内容区宽度。</summary>
    private void ApplyResponsive(double width)
    {
        var narrow = width < 1180;
        foreach (var b in _moduleButtons.Values) b.MinWidth = narrow ? 80 : 92;
        SubNavHost.Width = width < 1120 ? 176 : 208;
        SearchHost.Width = width < 1120 ? 300 : 400;
    }

    // ───────────────────────── 导航 ─────────────────────────

    public void NavigateTo(Type pageType, string? highlightId)
    {
        var found = ModuleCatalog.Find(pageType);
        var module = found?.Module ?? _currentModule ?? ModuleCatalog.Modules[0];

        if (!ReferenceEquals(module, _currentModule)) BuildSubNav(module);
        _currentModule = module;
        _currentPage = pageType;
        _lastPageOfModule[module.Key] = pageType;

        foreach (var (key, btn) in _moduleButtons) btn.Tag = key; // 保持 Tag
        foreach (var (key, btn) in _moduleButtons)
            btn.SetValue(ModuleTab.IsSelectedProperty, key == module.Key);
        SelectModuleTile(module.Key);
        foreach (var (type, btn) in _subNavButtons)
            btn.SetValue(ModuleTab.IsSelectedProperty, type == pageType);
        MoveLenses(animate: true);

        // 没有二级导航的模块：不是模块首页时显示「返回」条
        var showBack = !module.SubNav && module.Pages[0].Page != pageType;
        BackBar.Visibility = showBack ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Content = "返回" + module.Pages[0].Title;

        var smokeWatch = System.Diagnostics.Stopwatch.StartNew();
        var page = GetPage(pageType);
        if (Smoke.Enabled) Dispatcher.BeginInvoke(() => Smoke.PageShown(pageType.Name, smokeWatch.Elapsed), DispatcherPriority.ContextIdle);
        if (!ReferenceEquals(ContentFrame.Content, page))
        {
            // v1.10.0：切页时记住离开页面的滚动位置，回来时恢复（页面实例本来就缓存，搜索框 / 筛选也随之保留）
            if (ContentFrame.Content is Page leaving) _scrollMemory[leaving.GetType()] = ContentScroller.VerticalOffset;
            ContentFrame.Navigate(page);
            var restore = highlightId == null && _scrollMemory.TryGetValue(pageType, out var y) ? y : 0;
            ContentScroller.ScrollToTop();
            if (restore > 0)
                Dispatcher.BeginInvoke(() => ContentScroller.ScrollToVerticalOffset(restore), DispatcherPriority.Loaded);
            PlayEnter();
        }

        if (highlightId == null) return;
        // 等待页面加载完成后再高亮
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (page is IHighlightable h) h.Highlight(highlightId);
        };
        timer.Start();
    }

    private object GetPage(Type t)
    {
        if (!_pageCache.TryGetValue(t, out var p))
        {
            p = Activator.CreateInstance(t)!;
            _pageCache[t] = p;
        }
        return p;
    }

    public object? CachedPage(Type t) => _pageCache.GetValueOrDefault(t);

    /// <summary>v1.9.0：顶部模块与二级导航的玻璃透镜滑到当前选中项（简洁模式隐藏透镜，用原来的底色与指示条）。</summary>
    private void MoveLenses(bool animate)
    {
        if (!GlassFx.Enabled)
        {
            _moduleLens.MoveTo(null);
            _subNavLens.MoveTo(null);
            return;
        }
        var module = _currentModule != null ? _moduleButtons.GetValueOrDefault(_currentModule.Key) : null;
        _moduleLens.MoveTo(module, animate);
        var sub = _currentPage != null ? _subNavButtons.GetValueOrDefault(_currentPage) : null;
        _subNavLens.MoveTo(sub, animate && !_subNavRebuilt);
        _subNavRebuilt = false;
    }

    private bool _subNavRebuilt;
    private readonly Dictionary<Type, double> _scrollMemory = new();

    private void SyncLenses() => MoveLenses(animate: false);

    private void PlayEnter()
    {
        if (GlassFx.Enabled)
        {
            GlassInteraction.PageEnter(ContentFrame);
            return;
        }
        if (!UiKit.MotionEnabled) return;
        var tt = new TranslateTransform(0, 10);
        ContentFrame.RenderTransform = tt;
        ContentFrame.Opacity = 0;
        var dur = TimeSpan.FromMilliseconds(200);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ContentFrame.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
    }

    private void BuildSubNav(AppModule m)
    {
        SubNav.Children.Clear();
        _subNavButtons.Clear();
        _subNavRebuilt = true;
        SubNavHost.Visibility = m.SubNav ? Visibility.Visible : Visibility.Collapsed;
        if (!m.SubNav) return;
        var header = new TextBlock { Text = m.Title, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 4, 0, 8) };
        header.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        SubNav.Children.Add(header);
        foreach (var p in m.Pages)
        {
            var icon = new SymbolIcon { Symbol = p.Icon, FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { Text = p.Title, FontSize = 14, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var badge = new CountBadge(onBrand: false) { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 0, 0) };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(icon);
            Grid.SetColumn(label, 1);
            g.Children.Add(label);
            Grid.SetColumn(badge, 2);
            g.Children.Add(badge);
            var b = new Button { Content = g, Tag = badge };
            if (p.Desc.Length > 0)
            {
                // v1.10.0：一行简短说明，悬停 0.5 秒后才出现，显示在导航项右侧，不盖住页面标题
                b.ToolTip = new ToolTip { Content = p.Desc, MaxWidth = 280, Placement = System.Windows.Controls.Primitives.PlacementMode.Right, HorizontalOffset = 6 };
                ToolTipService.SetInitialShowDelay(b, 500);
                ToolTipService.SetBetweenShowDelay(b, 400);
            }
            b.SetResourceReference(StyleProperty, "SubNavButton");
            System.Windows.Automation.AutomationProperties.SetName(b, p.Title);
            System.Windows.Automation.AutomationProperties.SetAutomationId(b, "subnav_" + p.Page.Name);
            var type = p.Page;
            b.Click += (_, _) => NavigateTo(type, null);
            _subNavButtons[type] = b;
            SubNav.Children.Add(b);
        }
        UpdateBadges();
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (_currentModule != null) NavigateTo(_currentModule.Pages[0].Page, null);
    }

    /// <summary>拖动顶部蓝色区域的空白处移动窗口，双击最大化 / 还原。</summary>
    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && IsInsideButton(d)) return;
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        try { DragMove(); } catch { }
    }

    private static bool IsInsideButton(DependencyObject d)
    {
        while (d != null)
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.TextBoxBase or AutoSuggestBox) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    // ───────────────────────── 角标 ─────────────────────────

    /// <summary>角标：软件可更新数量；驱动问题设备 + 可用驱动更新数量。数据都来自上次真实检查的结果。</summary>
    public void UpdateBadges()
    {
        var sw = Math.Max(0, IssueCounts.SoftwareUpdates);
        var drv = IssueCounts.DriverBadge;
        SetBadge(_moduleBadges.GetValueOrDefault("software"), sw);
        SetBadge(_moduleBadges.GetValueOrDefault("repair"), drv);
        if (_subNavButtons.TryGetValue(typeof(SoftwareUpdatePage), out var b1)) SetBadge(b1.Tag as CountBadge, sw);
        if (_subNavButtons.TryGetValue(typeof(DriverPage), out var b2)) SetBadge(b2.Tag as CountBadge, drv);
    }

    private static void SetBadge(CountBadge? badge, int n)
    {
        if (badge != null) badge.Count = n;
    }

    // ───────────────────────── 标题栏按钮（v1.9.1 自绘） ─────────────────────────

    private void OnMinClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaxClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>最大化 / 还原图标与提示跟随窗口状态。</summary>
    private void SyncMaxGlyph()
    {
        var max = WindowState == WindowState.Maximized;
        MaxGlyph.Data = Geometry.Parse(max ? "M2.5,0.5 H9.5 V7.5 M0.5,2.5 H7.5 V9.5 H0.5 Z" : "M0.5,0.5 H9.5 V9.5 H0.5 Z");
        MaxButton.ToolTip = max ? "向下还原" : "最大化";
        System.Windows.Automation.AutomationProperties.SetName(MaxButton, max ? "向下还原" : "最大化");
    }

    // ───────────────────────── 冒烟测试命令（只读操作） ─────────────────────────

    private void OnSmokeCommand(string verb, string arg)
    {
        switch (verb)
        {
            case "nav":
                var t = typeof(MainWindow).Assembly.GetType("YiWeiPCToolbox.Views.Pages." + arg) ?? throw new ArgumentException("没有这个页面：" + arg);
                NavigateTo(t, null);
                Smoke.Write("NAV", arg);
                break;
            case "theme":
                AppSettings.Current.Theme = arg;
                App.ApplyTheme(arg);
                ApplyBackdrop();
                break;
            case "effects":
                AppSettings.Current.UiEffects = arg;
                ApplyBackdrop();
                Controls.Glass.GlassFx.Apply();
                break;
            case "search":
                SearchBox.Focus();
                SearchBox.Text = arg;
                break;
            case "searchclear":
                SearchBox.Text = "";
                break;
            case "health":
                NavigateTo(typeof(HealthCheckPage), "run");
                break;
            case "wallpaper":
                NavigateTo(typeof(WallpaperPage), null);
                if (CachedPage(typeof(WallpaperPage)) is WallpaperPage wp) _ = wp.SwitchForSmokeAsync(arg);
                break;
            case "scroll":
                ContentScroller.ScrollToVerticalOffset(arg == "end" ? ContentScroller.ScrollableHeight : double.Parse(arg));
                break;
            case "size":
                var wh = arg.Split('x');
                WindowState = WindowState.Normal;
                FitToWorkArea(double.Parse(wh[0]), double.Parse(wh[1]), center: false);
                break;
            case "exit":
                App.ExitApp();
                break;
        }
    }

    /// <summary>
    /// v1.11.0：窗口不超出屏幕工作区。默认 1200×800 在 1366×768 的笔记本（工作区约 1366×728）上比屏幕还高，
    /// 居中后标题栏跑到屏幕上方、拖不动——冒烟测试在 1024×768 的构建机上截图时发现。按主屏工作区（DIP）收窄尺寸与最小尺寸。
    /// center=false 时放到工作区左上角（冒烟测试改尺寸用）。
    /// </summary>
    private void FitToWorkArea(double w, double h, bool center)
    {
        var wa = SystemParameters.WorkArea;
        if (wa.Width < 200 || wa.Height < 200) { Width = w; Height = h; return; }
        MinWidth = Math.Min(MinWidth, wa.Width);
        MinHeight = Math.Min(MinHeight, wa.Height);
        Width = Math.Min(w, wa.Width);
        Height = Math.Min(h, wa.Height);
        if (center)
        {
            if (w > wa.Width || h > wa.Height)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = wa.Left + (wa.Width - Width) / 2;
                Top = wa.Top + (wa.Height - Height) / 2;
            }
        }
        else
        {
            Left = wa.Left;
            Top = wa.Top;
        }
    }

    // ───────────────────────── 菜单与状态栏 ─────────────────────────

    private void OnMenuClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MenuButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string header, string glyph, Action a)
        {
            var mi = new MenuItem { Header = header, Icon = UiKit.Icon(glyph) };
            mi.Click += (_, _) => a();
            menu.Items.Add(mi);
        }
        Add("设置", Glyphs.Settings, () => NavigateTo(typeof(SettingsPage), null));
        Add("操作历史（撤销修改）", Glyphs.History, () => NavigateTo(typeof(HistoryPage), null));
        Add("创建系统还原点", Glyphs.UpdateRestore, () => _ = Shell.CreateRestorePointAsync());
        Add("检查更新", Glyphs.Sync, () => OnCheckUpdateClick(this, new RoutedEventArgs()));
        menu.Items.Add(new Separator());
        Add("项目主页（开源）", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen(AppInfo.RepoUrl));
        Add("反馈问题", Glyphs.Megaphone, () => ProcessRunner.ShellOpen(AppInfo.IssuesUrl));
        Add("打开日志文件夹", Glyphs.FolderOpen, () => ProcessRunner.ShellOpen(AppInfo.LogDir));
        menu.Items.Add(new Separator());
        Add("退出程序", Glyphs.PowerButton, App.ExitApp);
        menu.IsOpen = true;
    }

    private async void OnRestorePointClick(object sender, RoutedEventArgs e) => await Shell.CreateRestorePointAsync();

    private void OnHistoryClick(object sender, RoutedEventArgs e) => NavigateTo(typeof(HistoryPage), null);

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        CheckUpdateLink.IsEnabled = false;
        CheckUpdateLink.Content = "正在检查…";
        try
        {
            var r = await UpdateService.CheckAsync();
            if (r.IsNewer) await UpdateService.PromptAsync(r);
            else Shell.Toast.Success("检查更新", $"已是最新版本（{AppInfo.VersionText}）。");
        }
        catch (Exception ex)
        {
            Shell.ShowError("检查更新", ex);
        }
        finally
        {
            CheckUpdateLink.IsEnabled = true;
            CheckUpdateLink.Content = "检查更新";
        }
    }

    public void ApplyBackdrop()
    {
        SystemThemeWatcher.UnWatch(this);
        GlassBackdrop.Apply();
        if (AppSettings.Current.Theme == "system") SystemThemeWatcher.Watch(this, GlassBackdrop.WpfUiBackdrop, !AppSettings.Current.UseBrandAccent);
    }

    // ───────────────────────── 搜索 ─────────────────────────

    // ───────────────────────── 搜索（v1.5.1 自绘胶囊搜索框） ─────────────────────────

    private void WireSearch()
    {
        SearchBox.TextChanged += (_, _) =>
        {
            var text = SearchBox.Text ?? "";
            SearchPlaceholder.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var results = string.IsNullOrWhiteSpace(text) ? new List<SearchItem>() : SearchIndex.Query(text).Take(12).ToList();
            SearchList.ItemsSource = results;
            if (results.Count > 0) SearchList.SelectedIndex = 0;
            var wasOpen = SearchPopup.IsOpen;
            SearchPopup.IsOpen = results.Count > 0;
            // v1.9.0：搜索结果面板以玻璃「升起」的方式出现（只在刚打开时）
            if (!wasOpen && SearchPopup.IsOpen && SearchPopup.Child is UIElement child) GlassInteraction.Rise(child, fromY: -6, fromScale: 0.97, ms: 420);
        };
        SearchBox.GotKeyboardFocus += (_, _) => SetSearchFocusLook(true);
        SearchBox.LostKeyboardFocus += (_, _) => SetSearchFocusLook(false);
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case System.Windows.Input.Key.Down:
                    if (SearchList.Items.Count > 0) SearchList.SelectedIndex = Math.Min(SearchList.SelectedIndex + 1, SearchList.Items.Count - 1);
                    SearchList.ScrollIntoView(SearchList.SelectedItem);
                    e.Handled = true; break;
                case System.Windows.Input.Key.Up:
                    if (SearchList.Items.Count > 0) SearchList.SelectedIndex = Math.Max(SearchList.SelectedIndex - 1, 0);
                    SearchList.ScrollIntoView(SearchList.SelectedItem);
                    e.Handled = true; break;
                case System.Windows.Input.Key.Enter:
                    var item = SearchList.SelectedItem as SearchItem ?? SearchIndex.Query(SearchBox.Text ?? "").FirstOrDefault();
                    if (item != null) Execute(item);
                    e.Handled = true; break;
                case System.Windows.Input.Key.Escape:
                    SearchPopup.IsOpen = false;
                    SearchBox.Text = string.Empty;
                    e.Handled = true; break;
            }
        };
        SearchList.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if ((e.OriginalSource as DependencyObject) is { } src && ItemsControl.ContainerFromElement(SearchList, src) is ListBoxItem li && li.DataContext is SearchItem item)
                Execute(item);
        };
        SearchCapsule.MouseLeftButtonDown += (_, e) => { SearchBox.Focus(); e.Handled = true; };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
        };
    }

    private static readonly Brush CapsuleIdle = Frozen(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    private static readonly Brush CapsuleFocused = Frozen(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF));
    private static readonly Brush CapsuleStrokeIdle = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    private static readonly Brush CapsuleStrokeFocused = Frozen(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void SetSearchFocusLook(bool focused)
    {
        SearchCapsule.Background = focused ? CapsuleFocused : CapsuleIdle;
        SearchCapsule.BorderBrush = focused ? CapsuleStrokeFocused : CapsuleStrokeIdle;
    }

    private void Execute(SearchItem item)
    {
        SearchPopup.IsOpen = false;
        SearchBox.Text = string.Empty;
        Keyboard.ClearFocus();
        try
        {
            item.Execute();
        }
        catch (Exception e)
        {
            Shell.ShowError(item.Title, e);
        }
    }
}

/// <summary>模块按钮 / 二级导航按钮的「选中」附加属性，样式里据此高亮。</summary>
public static class ModuleTab
{
    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.RegisterAttached(
        "IsSelected", typeof(bool), typeof(ModuleTab), new FrameworkPropertyMetadata(false));

    public static bool GetIsSelected(DependencyObject d) => (bool)d.GetValue(IsSelectedProperty);
    public static void SetIsSelected(DependencyObject d, bool v) => d.SetValue(IsSelectedProperty, v);
}

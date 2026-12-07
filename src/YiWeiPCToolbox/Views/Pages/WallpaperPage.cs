using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>
/// 壁纸：分类浏览（以 4K 为主）、预览、设为桌面 / 锁屏、下载、收藏、历史、每日自动更换。
/// 图片全部在运行时从公开来源获取，并在每张图上标明来源与作者。
/// </summary>
public sealed class WallpaperPage : ToolPage
{
    private readonly AdaptiveGrid _grid = new() { Margin = new Thickness(-6, 0, -6, 0), MinItemWidth = 250, MaxColumns = 6 }; // v1.5.1：自适应列数，铺满整行
    // 分类标签自动换行，不再使用会压住文字的横向滚动条
    private readonly WrapPanel _chips = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _source = Caption("");
    private readonly InfoBar _notice = new() { IsClosable = true, IsOpen = false, Severity = InfoBarSeverity.Warning, Title = "已自动切换来源", Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBlock _hint = Caption("");
    private readonly ContentControl _status = Host();
    private readonly Button _more;
    private readonly ComboBox _fit = new() { MinWidth = 120 };
    private readonly ComboBox _monitor = new() { MinWidth = 200 };
    private string _category = "bing";
    private int _page = 1;
    private bool _hasMore;
    private bool _loading;
    private CancellationTokenSource? _cts;
    private ScrollViewer? _scroller;
    private const double ThumbH = 151;

    public WallpaperPage() : base("壁纸", Glyphs.Personalize,
        "4K 壁纸一键设为桌面或锁屏；本机自带壁纸即时显示，网络图片来自必应、Windows 聚焦、Wallhaven 等公开来源",
        Row(Btn("打开下载文件夹", Glyphs.FolderOpen, () => ProcessRunner.ShellOpen(WallpaperService.DownloadDir))))
    {
        Header.Accent = Palette.Gradient(Palette.Personal);

        // 分类
        foreach (var c in WallpaperService.Categories)
        {
            var b = new Button { Content = c.Title, Icon = new SymbolIcon { Symbol = ChipSymbol(c.Key), FontSize = Fs.Subtitle }, Margin = new Thickness(0, 0, 8, 4), Padding = new Thickness(12, 8, 12, 8), Tag = c.Key };
            b.Click += async (_, _) => await SwitchAsync(c.Key);
            _chips.Children.Add(b);
        }
        Add(_chips);

        // 设置条
        foreach (var (key, text) in WallpaperService.FitModes) _fit.Items.Add(new ComboBoxItem { Content = text, Tag = key });
        _fit.SelectedIndex = Math.Max(0, Array.FindIndex(WallpaperService.FitModes, f => f.Key == AppSettings.Current.WallpaperFit));
        _fit.SelectionChanged += (_, _) =>
        {
            if (_fit.SelectedItem is ComboBoxItem { Tag: string k }) { AppSettings.Current.WallpaperFit = k; AppSettings.Current.Save(); }
        };
        _monitor.Items.Add(new ComboBoxItem { Content = "所有显示器", Tag = "" });
        _monitor.SelectedIndex = 0;
        var daily = new Wpf.Ui.Controls.ToggleSwitch { IsChecked = AppSettings.Current.WallpaperDailyBing, Content = "每天自动换成必应每日一图" };
        daily.Click += async (_, _) =>
        {
            AppSettings.Current.WallpaperDailyBing = daily.IsChecked == true;
            AppSettings.Current.Save();
            if (daily.IsChecked == true)
            {
                WallpaperService.StartDailyTimer();
                AppSettings.Current.WallpaperLastDailyDate = "";
                await WallpaperService.DailyCheckAsync();
                Shell.Toast.Success("每日壁纸", "已开启：程序运行期间（包括在托盘中）每天自动更换一次。建议在「设置」中开启「关闭窗口时最小化到托盘」。");
            }
        };
        var bar = new Grid();
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var fitRow = FormField("填充方式", _fit);
        var monRow = FormField("应用到", _monitor);
        monRow.Margin = new Thickness(24, 0, 0, 0);
        Grid.SetColumn(monRow, 1);
        daily.HorizontalAlignment = HorizontalAlignment.Right;
        daily.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(daily, 2);
        bar.Children.Add(fitRow);
        bar.Children.Add(monRow);
        bar.Children.Add(daily);
        Add(Card(bar, padding: new Thickness(16, 12, 16, 12)));

        _hint.Margin = new Thickness(2, 4, 0, 0);
        Add(_hint);
        _source.Margin = new Thickness(2, 2, 0, 12);
        _source.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        Add(_source);
        Add(_notice);
        Add(_status);
        Add(_grid);
        _more = Btn("加载更多", Glyphs.More, LoadMoreAsync);
        _more.HorizontalAlignment = HorizontalAlignment.Center;
        _more.Margin = new Thickness(0, 12, 0, 0);
        _more.Visibility = Visibility.Collapsed;
        Add(_more);
        Add(Caption("版权说明：必应图片版权归各摄影师 / 图片社所有；Wallhaven 图片由用户上传，版权归原作者；摄影精选来自 Unsplash（Unsplash 许可）；" +
                    "「Windows 自带」直接读取本机 C:\\Windows\\Web 文件夹里的系统壁纸（版权归微软，仅在本机使用）；「原创渐变」为本程序在本机原创生成，可自由使用。本程序不内置、不转载任何受版权保护的图片，只在你使用时从来源网站获取。"));
    }

    private static SymbolRegular ChipSymbol(string key) => key switch
    {
        "local" => SymbolRegular.Desktop24,
        "spotlight" => SymbolRegular.Lightbulb24,
        "bing" => SymbolRegular.CalendarToday24,
        "landscape" => SymbolRegular.MountainTrail24,
        "city" => SymbolRegular.BuildingSkyscraper24,
        "space" => SymbolRegular.Planet24,
        "minimalism" => SymbolRegular.Circle24,
        "abstract" => SymbolRegular.Shapes24,
        "animals" => SymbolRegular.AnimalPawPrint24,
        "nature" => SymbolRegular.LeafThree24,
        "mac" => SymbolRegular.Color24,
        "photo" => SymbolRegular.Camera24,
        "fav" => SymbolRegular.Heart24,
        "history" => SymbolRegular.History24,
        _ => SymbolRegular.Image24,
    };

    protected override async Task OnFirstShownAsync()
    {
        LoadMonitors();
        _scroller = FindScroller(this);
        if (_scroller != null) _scroller.ScrollChanged += OnScroll;
        await SwitchAsync("local");
    }

    protected override Task OnReshownAsync()
    {
        if (_category is "fav" or "history") return SwitchAsync(_category);
        return Task.CompletedTask;
    }

    private void LoadMonitors()
    {
        try
        {
            foreach (var m in WallpaperService.GetMonitors())
                _monitor.Items.Add(new ComboBoxItem { Content = m.Name, Tag = m.Id });
        }
        catch (Exception e)
        {
            Logger.Warn("读取显示器列表失败：" + e.Message);
        }
    }

    private static ScrollViewer? FindScroller(DependencyObject d)
    {
        var p = VisualTreeHelper.GetParent(d);
        while (p != null)
        {
            if (p is ScrollViewer sv) return sv;
            p = VisualTreeHelper.GetParent(p);
        }
        return null;
    }

    private async void OnScroll(object sender, ScrollChangedEventArgs e)
    {
        if (!IsVisible || _loading || !_hasMore || _scroller == null) return;
        if (_scroller.ScrollableHeight - _scroller.VerticalOffset < 400) await LoadMoreAsync();
    }

    /// <summary>冒烟测试用：切换分类（只读取列表与缩略图，不设壁纸）。</summary>
    public Task SwitchForSmokeAsync(string key) => SwitchAsync(key);

    private async Task SwitchAsync(string key)
    {
        _category = key;
        foreach (Button b in _chips.Children) b.Appearance = (string)b.Tag == key ? ControlAppearance.Primary : ControlAppearance.Secondary;
        var cat = WallpaperService.Categories.First(c => c.Key == key);
        _hint.Text = cat.Hint;
        _source.Text = "";
        _notice.IsOpen = false;
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        _grid.Children.Clear();
        _page = 1;
        _hasMore = false;
        _more.Visibility = Visibility.Collapsed;
        await LoadPageAsync(_cts.Token);
    }

    private async Task LoadMoreAsync()
    {
        if (_loading || !_hasMore || _cts == null) return;
        _page++;
        await LoadPageAsync(_cts.Token);
    }

    private async Task LoadPageAsync(CancellationToken ct)
    {
        // v1.11.0：记下发起请求时的分类，结果回来时分类已经切走就丢弃（防止上一个分类的图片显示在新分类下）
        var requested = _category;
        _loading = true;
        if (_grid.Children.Count == 0) _status.Content = Stack(Skeleton.CardList(2, 120), Caption(_category is "local" or "mac" or "fav" or "history" ? "正在读取…" : "正在连接壁纸来源…（国外来源最多等待 6 秒，连不上会自动换成国内可访问的备用来源）"));
        try
        {
            var r = await WallpaperService.FetchAsync(requested, _page, ct);
            if (ct.IsCancellationRequested || requested != _category) return;
            var items = r.Items;
            _hasMore = r.HasMore;
            _status.Content = null;
            _source.Text = "当前来源：" + r.Source;
            if (r.Notice != null)
            {
                _notice.Message = r.Notice; _notice.IsOpen = true;
                // v1.5.1：标题与实际来源保持一致（例如「抽象」源连不上时，标题改为备用来源，不再写「Wallhaven · 抽象」）
                var cat = WallpaperService.Categories.First(c => c.Key == _category);
                _hint.Text = $"{cat.Title}：原来源连不上，下面显示的是备用来源（{r.Source}）的图片，不区分分类";
            }
            if (items.Count == 0 && _grid.Children.Count == 0)
            {
                _status.Content = new EmptyState
                {
                    Glyph = _category == "fav" ? "\uE734" : Glyphs.Info,
                    Title = _category switch { "fav" => "还没有收藏", "history" => "还没有历史记录", _ => "没有找到壁纸" },
                    Description = _category switch { "fav" => "点击壁纸右下角的心形按钮即可收藏。", "history" => "设置或下载过的壁纸会出现在这里。", _ => "换个分类试试，或稍后再来。" },
                };
            }
            foreach (var rec in items)
            {
                var item = new WallpaperItem { Record = rec, IsFavorite = WallpaperService.Store.IsFavorite(rec.Key) };
                var card = BuildCard(item, ct);
                _grid.Children.Add(card);
                FadeIn(card, 260);
                _ = WallpaperService.LoadThumbAsync(item, ct);
            }
            if (_category == "history" && items.Count > 0)
                _status.Content = Btn("清空历史记录", Glyphs.Delete, async () =>
                {
                    WallpaperService.Store.ClearHistory();
                    await SwitchAsync("history");
                });
            _more.Visibility = _hasMore ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (ct.IsCancellationRequested) return;
            Logger.Warn($"壁纸加载失败（{_category} 第 {_page} 页）：{e.Message}");
            var failedPage = _page;
            if (_page > 1) _page--;
            var retry = Btn("重试", Glyphs.Refresh, async () =>
            {
                if (failedPage > 1) { _page = failedPage - 1; _status.Content = null; await LoadMoreAsync(); }
                else await SwitchAsync(_category);
            }, primary: true);
            retry.HorizontalAlignment = HorizontalAlignment.Center;
            retry.Margin = new Thickness(0, 8, 0, 0);
            var bing = Btn("改看必应每日一图", Glyphs.Personalize, () => SwitchAsync("bing"));
            bing.HorizontalAlignment = HorizontalAlignment.Center;
            bing.Margin = new Thickness(0, 8, 0, 0);
            _status.Content = Stack(
                new EmptyState { Glyph = Glyphs.Error, Title = "加载失败", Description = e.Message + "\n可能是网络较慢或该网站在当前网络下无法访问。" },
                Row(retry, _category == "bing" ? new FrameworkElement() : bing));
            ((StackPanel)((StackPanel)_status.Content).Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
        }
        finally
        {
            if (!ct.IsCancellationRequested) _loading = false;
        }
    }

    // ───────────────────────── 壁纸卡片 ─────────────────────────

    private FrameworkElement BuildCard(WallpaperItem item, CancellationToken ct)
    {
        var img = new System.Windows.Controls.Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var placeholder = new Skeleton();
        // 单张缩略图失败：显示占位（可点击重试），不影响其它卡片
        var failText = Stack(Glyph(Glyphs.Error, 22, "TextFillColorTertiaryBrush"), Caption("缩略图加载失败，点击重试", false));
        failText.HorizontalAlignment = HorizontalAlignment.Center;
        failText.VerticalAlignment = VerticalAlignment.Center;
        foreach (var c in failText.Children.OfType<FrameworkElement>()) c.HorizontalAlignment = HorizontalAlignment.Center;
        var failBox = new Border { Visibility = Visibility.Collapsed, Child = failText, Cursor = Cursors.Hand };
        failBox.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        failBox.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            item.ThumbFailed = false;
            _ = WallpaperService.LoadThumbAsync(item, ct);
        };
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(WallpaperItem.Thumb))
                Shell.RunOnUi(() => { img.Source = item.Thumb; placeholder.Visibility = Visibility.Collapsed; FadeIn(img, 300); });
            else if (e.PropertyName == nameof(WallpaperItem.ThumbFailed))
                Shell.RunOnUi(() =>
                {
                    placeholder.Visibility = item.ThumbFailed ? Visibility.Collapsed : Visibility.Visible;
                    failBox.Visibility = item.ThumbFailed ? Visibility.Visible : Visibility.Collapsed;
                    failBox.ToolTip = "缩略图加载失败：" + item.ThumbError + "\n点击重试";
                });
        };
        // 宽度随网格列宽变化，高度保持 16:9
        var imgHost = new Grid { Height = ThumbH, ClipToBounds = true, Cursor = Cursors.Hand };
        imgHost.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width * 9 / 16 - imgHost.Height) > 0.5) imgHost.Height = Math.Round(e.NewSize.Width * 9 / 16);
            imgHost.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, imgHost.Height), 8, 8);
        };
        imgHost.Children.Add(placeholder);
        imgHost.Children.Add(failBox);
        imgHost.Children.Add(img);

        // 左上角：4K 标签
        if (item.BadgeText.Length > 0)
        {
            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = item.BadgeText, Foreground = Brushes.White, FontSize = Fs.Caption, FontWeight = FontWeights.SemiBold },
            };
            imgHost.Children.Add(badge);
        }

        // 悬停时显示的操作层
        var overlay = new Grid { Opacity = 0, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xA0, 0, 0, 0), 90) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 10) };
        actions.Children.Add(OverlayBtn("设为壁纸", Glyphs.Personalize, () => SetDesktopAsync(item), true));
        actions.Children.Add(OverlayBtn("锁屏", Glyphs.Lock, () => SetLockAsync(item)));
        actions.Children.Add(OverlayBtn("下载", Glyphs.Download, () => DownloadAsync(item)));
        overlay.Children.Add(actions);
        imgHost.Children.Add(overlay);
        imgHost.MouseEnter += (_, _) => overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
        imgHost.MouseLeave += (_, _) => overlay.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        imgHost.MouseLeftButtonUp += async (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInside<System.Windows.Controls.Primitives.ButtonBase>(d)) return;
            await PreviewAsync(item);
        };

        var busy = new ProgressRing { IsIndeterminate = true, Width = 28, Height = 28, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        imgHost.Children.Add(busy);
        item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(WallpaperItem.IsBusy)) busy.Visibility = item.IsBusy ? Visibility.Visible : Visibility.Collapsed; };

        // 文字区：标题 + 来源 / 作者 + 收藏
        var fav = new Button { Appearance = ControlAppearance.Transparent, Padding = new Thickness(8), VerticalAlignment = VerticalAlignment.Top, ToolTip = "收藏" };
        void UpdateFav()
        {
            var icon = new SymbolIcon { Symbol = SymbolRegular.Heart24, Filled = item.IsFavorite };
            if (item.IsFavorite) icon.Foreground = Palette.Brush(Palette.Personal);
            fav.Icon = icon;
            fav.ToolTip = item.IsFavorite ? "取消收藏" : "收藏";
        }
        UpdateFav();
        fav.Click += (_, _) =>
        {
            item.IsFavorite = !item.IsFavorite;
            WallpaperService.Store.SetFavorite(item.Record, item.IsFavorite);
            UpdateFav();
            Shell.Toast.Success("收藏", item.IsFavorite ? "已加入「我的收藏」。" : "已取消收藏。");
        };
        var textGrid = new Grid { Margin = new Thickness(10, 8, 4, 10) };
        textGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        textGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = Text(item.Title, Fs.BodySmall, true, wrap: false);
        title.ToolTip = item.Title;
        var credit = Caption($"{item.SourceText} · {item.Credit}", false);
        credit.ToolTip = $"{item.SourceText}\n{item.Credit}{(item.Record.PageUrl.Length > 0 ? "\n" + item.Record.PageUrl : "")}";
        textGrid.Children.Add(Stack(title, credit));
        Grid.SetColumn(fav, 1);
        textGrid.Children.Add(fav);

        var card = new Border { Margin = new Thickness(8), Padding = new Thickness(0), Child = Stack(imgHost, textGrid) };
        card.SetResourceReference(StyleProperty, "CardBorder");
        card.Padding = new Thickness(0);
        return HoverLift(card);
    }

    private static bool IsInside<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private static Button OverlayBtn(string text, string glyph, Func<Task> onClick, bool primary = false)
    {
        var b = Btn(text, glyph, onClick, primary);
        b.Padding = new Thickness(10, 4, 10, 4);
        b.Margin = new Thickness(3, 0, 3, 0);
        b.FontSize = Fs.Caption;
        return b;
    }

    // ───────────────────────── 操作 ─────────────────────────

    private string? SelectedMonitor => _monitor.SelectedItem is ComboBoxItem { Tag: string id } && id.Length > 0 ? id : null;

    private async Task<string?> EnsureFileAsync(WallpaperItem item)
    {
        item.IsBusy = true;
        try
        {
            return await WallpaperService.DownloadAsync(item.Record, null, CancellationToken.None);
        }
        catch (Exception e)
        {
            Shell.ShowError("下载壁纸", e);
            return null;
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    private async Task SetDesktopAsync(WallpaperItem item)
    {
        var file = await EnsureFileAsync(item);
        if (file == null) return;
        try
        {
            WallpaperService.SetDesktop(file, SelectedMonitor, AppSettings.Current.WallpaperFit);
            WallpaperService.Store.AddHistory(item.Record);
            Shell.Toast.Success("桌面壁纸", $"已设为{(SelectedMonitor == null ? "所有显示器的" : "所选显示器的")}桌面壁纸。");
        }
        catch (Exception e) { Shell.ShowError("设置桌面壁纸", e); }
    }

    private async Task SetLockAsync(WallpaperItem item)
    {
        var file = await EnsureFileAsync(item);
        if (file == null) return;
        if (await WallpaperService.TrySetLockScreenAsync(file))
        {
            WallpaperService.Store.AddHistory(item.Record);
            Shell.Toast.Success("锁屏", "已设为锁屏图片。如果锁屏仍显示「Windows 聚焦」，请在系统设置中把锁屏背景改为「图片」。", "打开锁屏设置",
                () => { ProcessRunner.ShellOpen("ms-settings:lockscreen"); return Task.CompletedTask; });
        }
        else
        {
            Shell.Toast.Warning("锁屏", $"系统不允许直接设置锁屏（以管理员身份运行时可能出现这种情况）。图片已保存到：\n{file}\n请在锁屏设置中选择「图片」后点「浏览照片」选择它。", "打开锁屏设置",
                () => { ProcessRunner.ShellOpen("ms-settings:lockscreen"); return Task.CompletedTask; });
        }
    }

    private async Task DownloadAsync(WallpaperItem item)
    {
        var file = await EnsureFileAsync(item);
        if (file == null) return;
        WallpaperService.Store.AddHistory(item.Record);
        Shell.Toast.Success("已下载", Path.GetFileName(file), "打开文件夹", () =>
        {
            ProcessRunner.ShellOpen("explorer.exe", $"/select,\"{file}\"");
            return Task.CompletedTask;
        });
    }

    private async Task PreviewAsync(WallpaperItem item)
    {
        var img = new System.Windows.Controls.Image { Stretch = Stretch.Uniform, MaxHeight = 400, Source = item.Thumb };
        var ring = new ProgressRing { IsIndeterminate = true, Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var imgHost = new Grid { Width = 712, Height = 400 };
        imgHost.Children.Add(img);
        imgHost.Children.Add(ring);
        var info = Stack(
            Text(item.Title, Fs.Body, true),
            Caption($"来源：{item.SourceText}{(item.ResolutionText.Length > 0 ? "  ·  分辨率 " + item.ResolutionText : "")}"),
            Caption("署名：" + item.Credit));
        info.Margin = new Thickness(0, 12, 0, 0);
        if (item.Record.PageUrl.Length > 0)
        {
            var link = new HyperlinkButton { Content = "打开图片来源页", NavigateUri = item.Record.PageUrl, Padding = new Thickness(0, 4, 0, 0) };
            info.Children.Add(link);
        }
        var content = Stack(imgHost, info);

        // 在后台载入大图（生成类壁纸直接渲染原尺寸，其它下载原图）
        _ = Task.Run(async () =>
        {
            try
            {
                var file = await WallpaperService.DownloadAsync(item.Record, null, CancellationToken.None);
                var bmp = WallpaperService.LoadBitmap(file, 1600);
                Shell.RunOnUi(() => { img.Source = bmp; ring.Visibility = Visibility.Collapsed; });
            }
            catch (Exception e)
            {
                Shell.RunOnUi(() => { ring.Visibility = Visibility.Collapsed; info.Children.Add(Caption("原图加载失败：" + e.Message)); });
            }
        });

        var res = await Shell.Dialogs.ShowAsync("壁纸预览", content, "设为桌面壁纸", "关闭", "设为锁屏");
        if (res == ContentDialogResult.Primary) await SetDesktopAsync(item);
        else if (res == ContentDialogResult.Secondary) await SetLockAsync(item);
    }
}

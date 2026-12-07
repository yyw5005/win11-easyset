using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Tweaks;
using YiWeiPCToolbox.ViewModels;
using YiWeiPCToolbox.Controls;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>
/// 任务栏透明效果（v1.8.0 重做）：效果卡片选择、真实预览（颜色 + 透明度 + 模糊示意）、分状态规则（最大化 / 开始菜单）、
/// 保持频率、开机自启、运行状态。引擎原理见 <see cref="TaskbarEngine"/>。
/// </summary>
public sealed class TaskbarEffectPage : ToolPage
{
    private static readonly TaskbarMode[] Modes = { TaskbarMode.Default, TaskbarMode.Clear, TaskbarMode.Acrylic, TaskbarMode.Blur, TaskbarMode.Tinted, TaskbarMode.Opaque };

    private static readonly Dictionary<TaskbarMode, string> Descs = new()
    {
        [TaskbarMode.Default] = "不做修改，由 Windows 自己绘制",
        [TaskbarMode.Clear] = "完全透明，只留图标",
        [TaskbarMode.Acrylic] = "半透明 + 模糊，最耐看",
        [TaskbarMode.Blur] = "经典毛玻璃模糊",
        [TaskbarMode.Tinted] = "自选颜色和透明度，不模糊",
        [TaskbarMode.Opaque] = "自选颜色，完全不透明",
    };

    private static readonly (string Name, uint Rgb)[] Swatches =
    {
        ("黑色", 0x000000), ("深灰", 0x1F2937), ("白色", 0xFFFFFF), ("深蓝", 0x1E3A8A),
        ("品牌蓝", 0x2563EB), ("墨绿", 0x064E3B), ("酒红", 0x7F1D1D), ("暖棕", 0x78350F),
    };

    private readonly Dictionary<TaskbarMode, Border> _modeTiles = new();
    private readonly WrapPanel _swatchPanel = new();
    private readonly Slider _alpha = new() { Minimum = 0, Maximum = 100, Width = 220, SmallChange = 1, LargeChange = 10, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _alphaText = Text("", Fs.BodySmall, true, wrap: false);
    private readonly TextBlock _colorHint = Caption("");
    private readonly ComboBox _maxMode = new() { MinWidth = 200 };
    private readonly ComboBox _startMode = new() { MinWidth = 200 };
    private readonly ComboBox _keepAlive = new() { MinWidth = 240 };
    private readonly Wpf.Ui.Controls.ToggleSwitch _autostart = new() { IsEnabled = false };
    private readonly TextBlock _stateTitle = Text("", Fs.Subtitle, true, wrap: false);
    private readonly TextBlock _stateSub = Caption("");
    private readonly Border _stateTile = new();
    private readonly StackPanel _notices = new();
    private readonly Wpf.Ui.Controls.Button _stopBtn;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    // 预览
    private readonly Grid _wall = new();
    private readonly Rectangle _stripBlur = new();
    private readonly Rectangle _stripTint = new();
    private readonly TextBlock _previewLabel = Caption("", false);

    private uint _rgb;
    private bool _suppress;

    private static readonly (string Key, string Text)[] StateChoices =
    {
        ("Same", "与平时相同"), ("Default", "系统默认外观"), ("Acrylic", "亚克力"), ("Blur", "毛玻璃"),
        ("Tinted", "半透明纯色"), ("Opaque", "不透明纯色"), ("Clear", "全透明"),
    };

    public TaskbarEffectPage() : base("任务栏透明", Glyphs.Taskbar, "全透明、亚克力、毛玻璃或自定义颜色；最大化窗口和开始菜单可单独设置，支持多显示器")
    {
        // ── 运行状态 ──
        _stopBtn = Btn("恢复系统默认", Glyphs.Undo, () => { SelectMode(TaskbarMode.Default); return Task.CompletedTask; }, BtnKind.Secondary);
        var stateGrid = new Grid();
        stateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stateGrid.Children.Add(_stateTile);
        var mid = Stack(_stateTitle, _stateSub);
        _stateSub.Margin = new Thickness(0, 2, 0, 0);
        mid.Margin = new Thickness(Sp.S4, 0, Sp.S4, 0);
        mid.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(mid, 1);
        stateGrid.Children.Add(mid);
        _stopBtn.Margin = new Thickness(0);
        Grid.SetColumn(_stopBtn, 2);
        stateGrid.Children.Add(_stopBtn);
        Add(Card(stateGrid, padding: new Thickness(Sp.S4, Sp.S3, Sp.S4, Sp.S3)));
        Add(_notices);
        // v1.11.0：Windows 11 22H2+ 用 TranslucentTB（开源，官方 GitHub 下载并校验）
        if (TranslucentTbService.Applicable) BuildTranslucentTbSection();

        // ── 效果 ──
        Add(Section("效果"));
        var grid = CardGrid(200, 3);
        foreach (var m in Modes) grid.Children.Add(ModeTile(m));
        Add(grid);

        // ── 颜色与透明度 + 预览 ──
        Add(Section("颜色与透明度"));
        var colorGrid = new Grid();
        colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 280 });
        colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Sp.S5) });
        colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Text("颜色", Fs.BodySmall, false, "TextFillColorSecondaryBrush", false));
        _swatchPanel.Margin = new Thickness(0, Sp.S2, 0, Sp.S4);
        left.Children.Add(_swatchPanel);
        left.Children.Add(Text("不透明度", Fs.BodySmall, false, "TextFillColorSecondaryBrush", false));
        _alphaText.Margin = new Thickness(Sp.S3, 0, 0, 0);
        _alphaText.MinWidth = 44;
        _alphaText.VerticalAlignment = VerticalAlignment.Center;
        var alphaRow = Row(_alpha, _alphaText);
        alphaRow.Margin = new Thickness(0, Sp.S1, 0, Sp.S2);
        left.Children.Add(alphaRow);
        left.Children.Add(_colorHint);
        colorGrid.Children.Add(left);

        var preview = BuildPreview();
        Grid.SetColumn(preview, 2);
        colorGrid.Children.Add(preview);
        Add(Card(colorGrid, padding: new Thickness(Sp.S5, Sp.S4, Sp.S5, Sp.S4)));

        _alpha.ValueChanged += (_, _) =>
        {
            _alphaText.Text = $"{_alpha.Value:0}%";
            if (_suppress) return;
            CommitColor(saveNow: false);
        };
        // 松开滑块时立即写盘一次
        _alpha.PreviewMouseLeftButtonUp += (_, _) => AppSettings.Current.SaveSoon();

        // ── 分状态规则 ──
        Add(Section("不同情况下的效果"));
        foreach (var (k, t) in StateChoices) { _maxMode.Items.Add(new ComboBoxItem { Content = t, Tag = k }); _startMode.Items.Add(new ComboBoxItem { Content = t, Tag = k }); }
        _maxMode.SelectionChanged += (_, _) => { if (!_suppress) SaveStateRule(_maxMode, v => AppSettings.Current.TaskbarMaximizedMode = v); };
        _startMode.SelectionChanged += (_, _) => { if (!_suppress) SaveStateRule(_startMode, v => AppSettings.Current.TaskbarStartMode = v); };
        Add(SettingRow(Glyphs.OpenInNewWindow, "有窗口最大化时", "每块显示器单独判断：只有最大化窗口所在屏幕的任务栏会切换。推荐「亚克力」，文字更清楚。", _maxMode));
        Add(SettingRow(Glyphs.StartPoint, "开始菜单、搜索或通知中心打开时", "推荐「系统默认外观」：交给 Windows 绘制，打开开始菜单时不会闪。", _startMode));

        // ── 后台运行 ──
        Add(Section("后台运行"));
        foreach (var (ms, t) in TaskbarService.KeepAliveChoices) _keepAlive.Items.Add(new ComboBoxItem { Content = t, Tag = ms });
        _keepAlive.SelectionChanged += (_, _) =>
        {
            if (_suppress || _keepAlive.SelectedItem is not ComboBoxItem { Tag: int ms }) return;
            AppSettings.Current.TaskbarKeepAliveMs = ms;
            AppSettings.Current.Save();
            if (TaskbarService.IsRunning) TaskbarService.UpdateConfig();
        };
        Add(SettingRow(Glyphs.Speed, "保持频率", "鼠标悬停在任务栏上时，Windows 会短暂改回原样，本程序按这个间隔重新设置。间隔越短越稳，CPU 占用也略高。", _keepAlive));
        _autostart.Click += async (_, _) => await ToggleAutostartAsync();
        Add(SettingRow(Glyphs.PowerButton, "开机自动启动到托盘", "登录 Windows 后在后台启动本程序（只显示托盘图标），保持任务栏效果。用「最高权限」计划任务实现，可随时关闭。", _autostart));

        // ── 系统透明效果 ──
        Add(Section("系统透明效果"));
        var tw = TweakCatalog.Find("appearance.transparency");
        if (tw != null)
        {
            var vm = new TweakItemViewModel(tw);
            var cc = new ContentControl { Content = vm };
            cc.SetResourceReference(ContentControl.ContentTemplateProperty, "TweakCardTemplate");
            Add(cc);
            _ = vm.LoadAsync();
        }
        Add(Caption("「透明效果」是 Windows 自带的开关；关闭后亚克力和毛玻璃会变成不透明。全透明、半透明纯色不受影响。"));
        BuildRegistrySection();

        _statusTimer.Tick += (_, _) => UpdateState();
        Loaded += (_, _) => { UpdateState(); _statusTimer.Start(); };
        Unloaded += (_, _) => _statusTimer.Stop();
    }

    protected override async Task OnFirstShownAsync()
    {
        Load();
        try
        {
            // 查询计划任务要启动 schtasks，放到后台，避免页面打开时卡一下
            var on = await Task.Run(TaskbarService.IsAutoStartEnabledSync);
            _suppress = true;
            _autostart.IsChecked = on;
            _suppress = false;
        }
        finally { _autostart.IsEnabled = true; }
    }

    // ───────────── 构建 ─────────────

    private Border ModeTile(TaskbarMode m)
    {
        var swatch = new Border { Width = 44, Height = 28, CornerRadius = new CornerRadius(6), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
        swatch.Background = new LinearGradientBrush(Color.FromRgb(0x38, 0xBD, 0xF8), Color.FromRgb(0xF5, 0x9E, 0x0B), 30);
        var bar = new Border { Height = 10, VerticalAlignment = VerticalAlignment.Bottom, Background = SampleBrush(m, 0x40000000) };
        swatch.Child = bar;
        var title = Text(TaskbarService.ModeText(m), Fs.Body, true, wrap: false);
        var available = TaskbarCompat.IsAvailable(m, out var reason);
        var desc = Caption(reason.Length > 0 ? reason : Descs[m], false);
        var mid = Stack(title, desc);
        mid.Margin = new Thickness(Sp.S3, 0, 0, 0);
        mid.VerticalAlignment = VerticalAlignment.Center;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(swatch);
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);
        var card = Card(g, new Thickness(Sp.S1), new Thickness(Sp.S3, Sp.S3, Sp.S3, Sp.S3));
        card.Tag = m;
        if (!available)
        {
            // v1.10.0：本机不可用的效果置灰并写明原因，不能点
            card.Opacity = 0.5;
            card.ToolTip = reason;
            ToolTipService.SetShowOnDisabled(card, true);
            _modeTiles[m] = card;
            return card;
        }
        Clickable(card, () => SelectMode(m), "任务栏效果：" + TaskbarService.ModeText(m));
        // 悬停离开时 HoverLift 会把边框还原成普通描边，这里再按选中状态刷新一次
        card.MouseLeave += (_, _) => RefreshVisuals();
        _modeTiles[m] = card;
        return card;
    }

    /// <summary>小色块里任务栏条的示意颜色。</summary>
    private static Brush SampleBrush(TaskbarMode m, uint argb) => m switch
    {
        TaskbarMode.Clear => Brushes.Transparent,
        TaskbarMode.Opaque => new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x37)),
        TaskbarMode.Default => new SolidColorBrush(Color.FromArgb(0xE6, 0x20, 0x20, 0x20)),
        TaskbarMode.Acrylic or TaskbarMode.Blur => new SolidColorBrush(Color.FromArgb(0x80, 0xE5, 0xE7, 0xEB)),
        _ => new SolidColorBrush(Color.FromArgb(0x66, 0x00, 0x00, 0x00)),
    };

    /// <summary>
    /// 预览：一块示意「桌面」（彩色渐变 + 几个色块）+ 底部任务栏条。任务栏条 = 桌面底部的模糊副本（亚克力 / 毛玻璃时）+ 所选颜色与透明度 + 图标。
    /// 颜色和透明度与实际设置的值完全一致；模糊强度由系统决定，这里只做示意。
    /// </summary>
    private FrameworkElement BuildPreview()
    {
        _wall.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromRgb(0x0E, 0xA5, 0xE9), 0), new(Color.FromRgb(0x25, 0x63, 0xEB), 0.5), new(Color.FromRgb(0xF5, 0x9E, 0x0B), 1),
        }, new Point(0, 0), new Point(1, 1));
        void Blob(double x, double y, double d, Color c)
        {
            var e = new Ellipse { Width = d, Height = d, Fill = new SolidColorBrush(c), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x, y, 0, 0) };
            _wall.Children.Add(e);
        }
        Blob(30, 40, 90, Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
        Blob(170, 70, 120, Color.FromArgb(0xCC, 0x16, 0xA3, 0x4A));
        Blob(300, 20, 80, Color.FromArgb(0xCC, 0xDC, 0x26, 0x26));
        var host = new Grid { Height = 150, ClipToBounds = true };
        host.Children.Add(_wall);

        var strip = new Grid { Height = 36, VerticalAlignment = VerticalAlignment.Bottom, ClipToBounds = true };
        _stripBlur.Margin = new Thickness(-24);
        _stripBlur.Effect = new BlurEffect { Radius = 24, KernelType = KernelType.Gaussian };
        strip.Children.Add(_stripBlur);
        strip.Children.Add(_stripTint);
        var icons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 6; i++)
            icons.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(4), Margin = new Thickness(5, 0, 5, 0), Background = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)) });
        strip.Children.Add(icons);
        host.Children.Add(strip);
        // 桌面底部 36px 的副本，作为任务栏条的「背后」内容
        host.SizeChanged += (_, e) =>
        {
            var w = Math.Max(1, e.NewSize.Width);
            var h = Math.Max(1, e.NewSize.Height);
            _stripBlur.Fill = new VisualBrush(_wall) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(-24, h - 36 - 24, w + 48, 36 + 48), Stretch = Stretch.Fill };
        };

        var frame = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = host, BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BorderBrushProperty, "GlassCardStroke");
        // 圆角裁剪
        host.SizeChanged += (_, e) => host.Clip = new RectangleGeometry(new Rect(e.NewSize), 9, 9);
        _previewLabel.Margin = new Thickness(0, Sp.S2, 0, 0);
        return Stack(frame, _previewLabel);
    }

    // ───────────── 状态与交互 ─────────────

    private void Load()
    {
        _suppress = true;
        var s = AppSettings.Current;
        _rgb = s.TaskbarColor & 0xFFFFFF;
        BuildSwatches();
        _alpha.Value = Math.Round(((s.TaskbarColor >> 24) & 0xFF) * 100.0 / 255);
        _alphaText.Text = $"{_alpha.Value:0}%";
        SelectCombo(_maxMode, s.TaskbarMaximizedMode);
        SelectCombo(_startMode, s.TaskbarStartMode);
        foreach (ComboBoxItem it in _keepAlive.Items) if (it.Tag is int ms && ms == s.TaskbarKeepAliveMs) _keepAlive.SelectedItem = it;
        if (_keepAlive.SelectedItem == null) _keepAlive.SelectedIndex = 1;
        _suppress = false;
        RefreshVisuals();
        UpdateState();
        UpdateNotices();
    }

    private static void SelectCombo(ComboBox cb, string key)
    {
        foreach (ComboBoxItem it in cb.Items)
            if (string.Equals(it.Tag as string, key, StringComparison.OrdinalIgnoreCase)) { cb.SelectedItem = it; return; }
        cb.SelectedIndex = 0;
    }

    private void BuildSwatches()
    {
        _swatchPanel.Children.Clear();
        var list = Swatches.ToList();
        if (!list.Any(c => c.Rgb == _rgb)) list.Add(("自定义（已保存的颜色）", _rgb));
        foreach (var (name, rgb) in list)
        {
            var c = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            var dot = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(c), BorderThickness = new Thickness(1) };
            dot.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
            var ring = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(2), Child = dot, Margin = new Thickness(0, 0, Sp.S1, Sp.S1), Tag = rgb, ToolTip = name, Cursor = System.Windows.Input.Cursors.Hand, Focusable = true, Background = Brushes.Transparent };
            ring.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "BrandFocusVisual");
            System.Windows.Automation.AutomationProperties.SetName(ring, "颜色：" + name);
            void Pick() { _rgb = rgb; CommitColor(saveNow: true); }
            ring.MouseLeftButtonUp += (_, _) => Pick();
            ring.KeyDown += (_, e) => { if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space) { e.Handled = true; Pick(); } };
            _swatchPanel.Children.Add(ring);
        }
    }

    private uint CurrentArgb => ((uint)Math.Round(_alpha.Value * 255 / 100) << 24) | _rgb;

    /// <summary>颜色或透明度变化：内存里的设置和引擎立即更新（任务栏马上变），写盘节流（拖动滑块时不会每个刻度写一次文件）。</summary>
    private void CommitColor(bool saveNow)
    {
        var s = AppSettings.Current;
        s.TaskbarColor = CurrentArgb;
        if (saveNow) s.Save(); else s.SaveSoon();
        if (TaskbarService.IsRunning) TaskbarService.UpdateConfig();
        RefreshVisuals();
    }

    private void SelectMode(TaskbarMode mode)
    {
        if (!TaskbarCompat.IsAvailable(mode, out var why))
        {
            Shell.Toast.Warning("任务栏效果", why);
            return;
        }
        var s = AppSettings.Current;
        s.TaskbarMode = mode.ToString();
        s.TaskbarColor = CurrentArgb;
        s.Save();
        try
        {
            if (mode == TaskbarMode.Default)
            {
                TaskbarService.Stop();
                if (!s.KeepInTray && !FloatingMonitor.IsOpen) TrayIcon.Hide();
            }
            else
            {
                TaskbarService.Start();
                TrayIcon.Show();
            }
        }
        catch (Exception e) { Shell.ShowError("任务栏效果", e); }
        RefreshVisuals();
        UpdateState();
        UpdateNotices();
    }

    private void SaveStateRule(ComboBox cb, Action<string> set)
    {
        if (cb.SelectedItem is not ComboBoxItem { Tag: string key }) return;
        set(key);
        AppSettings.Current.Save();
        if (TaskbarService.IsRunning) TaskbarService.UpdateConfig();
    }

    private void RefreshVisuals()
    {
        var mode = TaskbarService.DesktopMode;
        foreach (var (m, tile) in _modeTiles)
        {
            var sel = m == mode;
            tile.BorderThickness = new Thickness(sel ? 2 : 1);
            tile.Padding = sel ? new Thickness(Sp.S3 - 1) : new Thickness(Sp.S3);
            if (sel) tile.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
            else tile.SetResourceReference(Border.BorderBrushProperty, "GlassCardStroke");
            tile.SetResourceReference(Border.BackgroundProperty, sel ? "CardBackgroundFillColorSecondaryBrush" : "GlassCardFill");
        }
        foreach (Border ring in _swatchPanel.Children)
        {
            var sel = ring.Tag is uint v && v == _rgb;
            if (sel) ring.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
            else ring.BorderBrush = Brushes.Transparent;
        }

        // 颜色对当前模式是否有意义
        var usesColor = mode is TaskbarMode.Acrylic or TaskbarMode.Blur or TaskbarMode.Tinted or TaskbarMode.Opaque;
        _alpha.IsEnabled = mode is not TaskbarMode.Opaque and not TaskbarMode.Clear;
        _colorHint.Text = mode switch
        {
            TaskbarMode.Default => "当前是系统默认外观，颜色和不透明度会在选择其他效果后生效。",
            TaskbarMode.Clear => "全透明不使用颜色；最大化等其他情况选了亚克力 / 纯色时仍会用这里的颜色。",
            TaskbarMode.Opaque => "不透明纯色会忽略不透明度。",
            TaskbarMode.Acrylic => "亚克力的不透明度最低按 1% 处理（0% 会导致任务栏拖动卡顿）。",
            _ => usesColor ? "改动会立即作用到任务栏。" : "",
        };

        // 预览：颜色、透明度与设置完全一致
        var a = (byte)Math.Round(_alpha.Value * 255 / 100);
        var c = Color.FromRgb((byte)(_rgb >> 16), (byte)(_rgb >> 8), (byte)_rgb);
        _stripBlur.Visibility = mode is TaskbarMode.Acrylic or TaskbarMode.Blur ? Visibility.Visible : Visibility.Collapsed;
        _stripTint.Fill = mode switch
        {
            TaskbarMode.Clear => Brushes.Transparent,
            TaskbarMode.Opaque => new SolidColorBrush(c),
            TaskbarMode.Default => new SolidColorBrush(Color.FromArgb(0xE6, 0x20, 0x20, 0x20)),
            TaskbarMode.Acrylic => new SolidColorBrush(Color.FromArgb(Math.Max(a, (byte)1), c.R, c.G, c.B)),
            _ => new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)),
        };
        _previewLabel.Text = mode == TaskbarMode.Default
            ? "预览：系统默认外观（示意）"
            : $"预览：{TaskbarService.ModeText(mode)}" + (usesColor && mode != TaskbarMode.Opaque ? $" · 不透明度 {_alpha.Value:0}%" : "") + (mode is TaskbarMode.Acrylic or TaskbarMode.Blur ? " · 模糊强度由系统决定，此处为示意" : "");
    }

    private void UpdateState()
    {
        var running = TaskbarService.IsRunning;
        var mode = TaskbarService.DesktopMode;
        var st = TaskbarEngine.Status;
        if (_shownRunning != running || _stateTile.Child == null)
        {
            _shownRunning = running;
            _stateTile.Child = running ? SymbolTile(SymbolRegular.CheckmarkCircle24, Palette.Success) : SymbolTile(SymbolRegular.Info24, Palette.Brand);
        }
        _stopBtn.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        if (running)
        {
            _stateTitle.Text = $"正在保持：{TaskbarService.ModeText(mode)}";
            var parts = new List<string> { st.TaskbarCount > 0 ? $"已接管 {st.TaskbarCount} 条任务栏" : "正在查找任务栏…" };
            if (st.MaximizedMonitors > 0) parts.Add($"{st.MaximizedMonitors} 块屏幕有最大化窗口");
            if (st.StartOpen) parts.Add("开始菜单 / 搜索已打开");
            parts.Add("关闭主窗口会缩到托盘继续保持");
            _stateSub.Text = string.Join(" · ", parts);
        }
        else
        {
            _stateTitle.Text = "未启用（系统默认外观）";
            _stateSub.Text = "在下方选择一种效果即可开始。效果需要本程序在后台运行（托盘图标）。";
        }
    }

    private bool? _shownRunning;

    /// <summary>兼容提示：只在真的有问题时出现（打开页面和切换效果时刷新，不随每秒的状态刷新重建）。</summary>
    private void UpdateNotices()
    {
        var mode = TaskbarService.DesktopMode;
        // 兼容提示：只在真的有问题时出现
        _notices.Children.Clear();
        // v1.10.0：如实显示检测到的系统版本与所用方式
        _notices.Children.Add(Info("检测到 " + TaskbarCompat.VersionText, TaskbarCompat.MethodText,
            TaskbarCompat.IsXamlTaskbar ? InfoBarSeverity.Warning : InfoBarSeverity.Informational));
        if (TaskbarService.SystemTransparencyEnabled == false && mode is TaskbarMode.Acrylic or TaskbarMode.Blur)
            _notices.Children.Add(Info("系统「透明效果」已关闭", "亚克力和毛玻璃需要打开它才会生效，可在本页最下方打开；或者改用「半透明纯色」。", InfoBarSeverity.Warning));
        foreach (FrameworkElement n in _notices.Children) n.Margin = new Thickness(0, Sp.S2, 0, 0);
    }

    // ───────────── TranslucentTB（Windows 11 22H2+） ─────────────

    private readonly ContentControl _ttbHost = Host();
    private readonly OperationConsole _ttbConsole = new() { CollapsibleLog = true };

    private void BuildTranslucentTbSection()
    {
        Add(Section("用 TranslucentTB 实现（推荐）"));
        Add(_ttbHost);
        Add(_ttbConsole);
        TranslucentTbService.Changed += RenderTranslucentTb;
        RenderTranslucentTb();
    }

    private void RenderTranslucentTb()
    {
        var installed = TranslucentTbService.IsInstalled;
        var running = installed && TranslucentTbService.IsRunning;
        var title = Text(!installed ? "TranslucentTB 未安装" : running ? "TranslucentTB 正在运行" : "TranslucentTB 已安装，未运行", Fs.Body, true);
        var ver = TranslucentTbService.InstalledVersion;
        var desc = Caption("开源免费（GPL-3.0）的任务栏美化工具，在资源管理器内实现全透明 / 亚克力 / 毛玻璃，支持 Windows 11 24H2。" +
                           "点「一键安装」会从它的官方 GitHub 下载最新正式版便携包并校验 SHA-256，解压到本程序数据目录，不需要应用商店；本程序不内置、不修改它的文件。" +
                           (installed ? $"\n已安装{(ver != null ? " " + ver : "")}：{TranslucentTbService.Dir}。效果在它的托盘图标菜单里调整。" : ""));
        var buttons = new WrapPanel();
        void AddBtn(FrameworkElement b) { b.Margin = new Thickness(0, 8, 8, 0); buttons.Children.Add(b); }
        if (!installed)
            AddBtn(Btn("一键安装（官方 GitHub）", Glyphs.Download, InstallTtbAsync, BtnKind.Primary));
        else
        {
            if (running) AddBtn(Btn("停止", Glyphs.Pause, async () => { await TranslucentTbService.StopAsync(); RenderTranslucentTb(); }, BtnKind.Secondary));
            else AddBtn(Btn("启动", Glyphs.Play, async () => { await TranslucentTbService.StartAsync(); await Task.Delay(1500); RenderTranslucentTb(); }, BtnKind.Primary));
            AddBtn(Btn("更新到最新版", Glyphs.Refresh, InstallTtbAsync, BtnKind.Subtle));
            AddBtn(Btn("卸载", Glyphs.Delete, UninstallTtbAsync, BtnKind.Subtle));
            var auto = new Wpf.Ui.Controls.ToggleSwitch { Content = "开机自启", IsChecked = TranslucentTbService.AutoStart, VerticalAlignment = VerticalAlignment.Center };
            auto.Click += async (_, _) =>
            {
                try { await TranslucentTbService.SetAutoStartAsync(auto.IsChecked == true); Shell.Toast.Success("TranslucentTB", auto.IsChecked == true ? "已设为开机自启（可在操作历史撤销）" : "已关闭开机自启"); }
                catch (Exception e) { Shell.ShowError("TranslucentTB 开机自启", e); auto.IsChecked = TranslucentTbService.AutoStart; }
            };
            AddBtn(auto);
        }
        AddBtn(Btn("官方 GitHub", Glyphs.OpenInNewWindow, () => { ProcessRunner.ShellOpen(TranslucentTbService.RepoUrl); return Task.CompletedTask; }, BtnKind.Subtle));
        _ttbHost.Content = Card(Stack(title, desc, buttons), padding: new Thickness(Sp.S4, Sp.S3, Sp.S4, Sp.S3));
    }

    private async Task InstallTtbAsync()
    {
        if (_ttbConsole.IsRunning) return;
        if (!await Shell.Dialogs.ConfirmAsync("安装 TranslucentTB",
                "将从 TranslucentTB 官方 GitHub（github.com/TranslucentTB/TranslucentTB）下载最新正式版便携包（约 2 MB），按 GitHub 提供的 SHA-256 校验后解压到：\n" + TranslucentTbService.Dir +
                "\n\n如果缺少运行所需的 VCLibs / UI.Xaml 框架包或 VC++ 运行库，会一并从官方地址下载安装（同样校验）。\n可以在「操作历史」里撤销（卸载）。", "安装")) return;
        var ct = _ttbConsole.Begin("安装 TranslucentTB");
        try
        {
            var msg = await TranslucentTbService.InstallAsync(_ttbConsole.Append, ct);
            _ttbConsole.End(true, "完成");
            Shell.Toast.Success("TranslucentTB", msg);
        }
        catch (Exception e)
        {
            _ttbConsole.End(false, e.Message);
            Shell.ShowError("安装 TranslucentTB", e);
        }
        RenderTranslucentTb();
    }

    private async Task UninstallTtbAsync()
    {
        if (!await Shell.Dialogs.ConfirmAsync("卸载 TranslucentTB", "将结束 TranslucentTB，删除开机自启项和 " + TranslucentTbService.Dir + "，任务栏恢复系统外观。", "卸载", danger: true)) return;
        var entry = Tweaks.HistoryService.Entries.FirstOrDefault(e => e.Kind == TranslucentTbService.HistoryKind);
        try
        {
            if (entry != null) await Tweaks.HistoryService.UndoAsync(entry);
            else
            {
                await TranslucentTbService.StopAsync();
                if (TranslucentTbService.AutoStart) await TranslucentTbService.SetAutoStartAsync(false);
                if (Directory.Exists(TranslucentTbService.Dir)) Directory.Delete(TranslucentTbService.Dir, true);
                Tweaks.HistoryService.Add(new Tweaks.HistoryEntry { Kind = "oneway", Title = "卸载 TranslucentTB", FromLabel = "已安装", ToLabel = "已删除" });
            }
            Shell.Toast.Success("TranslucentTB", "已卸载，任务栏已恢复系统外观。");
        }
        catch (Exception e) { Shell.ShowError("卸载 TranslucentTB", e); }
        RenderTranslucentTb();
    }

    // ───────────── 注册表增强（只对 Windows 10 有效） ─────────────

    private void BuildRegistrySection()
    {
        Add(Section("系统任务栏透明度（注册表）"));
        if (!TaskbarCompat.RegistryTweaksSupported)
        {
            Add(Caption(TaskbarCompat.IsWin11
                ? "Windows 11 上 TaskbarAcrylicOpacity、UseOLEDTaskbarTransparency 等注册表值都没有可见效果（独立测试在 Windows 11 24H2 上逐一验证过），所以这里不提供。想要更通透，只能打开上面的系统「透明效果」。"
                : "需要 Windows 10 1803 及以上。"));
            return;
        }
        var opacity = new ComboBox { MinWidth = 200 };
        foreach (var (v, t) in new (int?, string)[] { (null, "系统默认"), (0, "0 · 全透明"), (2, "2 · 很透"), (5, "5 · 半透明"), (8, "8 · 较实"), (10, "10 · 不透明") })
            opacity.Items.Add(new ComboBoxItem { Content = t, Tag = v });
        var cur = TaskbarCompat.AcrylicOpacity;
        opacity.SelectedItem = opacity.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int?)i.Tag == cur) ?? opacity.Items[0];
        opacity.SelectionChanged += async (_, _) =>
        {
            if (opacity.SelectedItem is not ComboBoxItem it) return;
            try
            {
                TaskbarCompat.SetRegistry(TaskbarCompat.AdvancedHkcu, TaskbarCompat.OpacityName, (int?)it.Tag, "系统任务栏透明度（TaskbarAcrylicOpacity）", (string)it.Content);
                await AskRestartExplorerAsync();
            }
            catch (Exception e) { Shell.ShowError("系统任务栏透明度", e); }
        };
        Add(SettingRow(Glyphs.Taskbar, "系统亚克力任务栏的透明度",
            "调节 Windows 10 自己画的亚克力任务栏（TaskbarAcrylicOpacity，0 全透明 – 10 不透明）。只在上面选「系统默认」、并且系统「透明效果」打开时看得到；需要重启资源管理器。可在操作历史中撤销。", opacity));

        var oled = new Wpf.Ui.Controls.ToggleSwitch { IsChecked = TaskbarCompat.OledTransparency, IsEnabled = SystemActions.IsAdmin() };
        oled.Click += async (_, _) =>
        {
            try
            {
                var on = oled.IsChecked == true;
                TaskbarCompat.SetRegistry(TaskbarCompat.AdvancedHklm, TaskbarCompat.OledName, on ? 1 : null, "任务栏增强透明（UseOLEDTaskbarTransparency）", on ? "开启" : "系统默认");
                await AskRestartExplorerAsync();
            }
            catch (Exception e) { oled.IsChecked = TaskbarCompat.OledTransparency; Shell.ShowError("任务栏增强透明", e); }
        };
        Add(SettingRow(Glyphs.Taskbar, "增强透明（所有用户）",
            "UseOLEDTaskbarTransparency：让系统任务栏比默认更透一些（效果较轻微）。写在本机范围，需要管理员权限；需要重启资源管理器。可在操作历史中撤销。" + (SystemActions.IsAdmin() ? "" : "（当前未以管理员身份运行，不可修改）"), oled));
    }

    private static async Task AskRestartExplorerAsync()
    {
        if (await Shell.Dialogs.ConfirmAsync("重启资源管理器", "这项设置要重启资源管理器才会生效。\n\n重启时桌面图标和任务栏会消失几秒再出现，已经打开的程序和窗口不受影响。现在重启吗？", "现在重启", "稍后"))
        {
            try { await SystemActions.RestartExplorerAsync(); Shell.Toast.Success("资源管理器", "已重启，设置已生效。"); }
            catch (Exception e) { Shell.ShowError("重启资源管理器", e); }
        }
        else Shell.Toast.Info("任务栏", "已保存，下次重启资源管理器或注销后生效。");
    }

    private async Task ToggleAutostartAsync()
    {
        if (_suppress) return;
        var on = _autostart.IsChecked == true;
        _autostart.IsEnabled = false;
        try
        {
            await TaskbarService.SetAutoStartAsync(on);
            Shell.Toast.Success("开机自动启动", on ? "已开启：登录后会自动在托盘运行" : "已关闭");
        }
        catch (Exception e)
        {
            Shell.ShowError("开机自动启动", e);
        }
        var now = await Task.Run(TaskbarService.IsAutoStartEnabledSync);
        _suppress = true;
        _autostart.IsChecked = now;
        _suppress = false;
        _autostart.IsEnabled = true;
    }
}

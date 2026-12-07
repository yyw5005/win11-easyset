using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using YiWeiPCToolbox.Controls;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace YiWeiPCToolbox.Views;

/// <summary>
/// v1.8.0 字号令牌（与 Themes/Tokens.xaml 一致）。代码里拼的页面一律用这些常量，不再写 11 / 15 / 22 / 26 这类散值。
/// 阶梯只有：12 / 13 / 14 / 16 / 20 / 28 / 36。
/// </summary>
public static class Fs
{
    /// <summary>说明、标签、时间（最小字号）。</summary>
    public const double Caption = 12;
    /// <summary>次要正文、表单标签、副标题。</summary>
    public const double BodySmall = 13;
    /// <summary>正文、卡片标题、列表行标题。</summary>
    public const double Body = 14;
    /// <summary>分组标题、卡片内的重点数值。</summary>
    public const double Subtitle = 16;
    /// <summary>结果标题（「发现 3 个问题」这类一句话结论）。</summary>
    public const double Title = 20;
    /// <summary>统计块大数字、页面标题。</summary>
    public const double Stat = 28;
    /// <summary>首页主视觉大字。</summary>
    public const double Display = 36;
}

/// <summary>v1.8.0 间距令牌（4px 基准，与 Tokens.xaml 的 Space1..7 一致）。</summary>
public static class Sp
{
    public const double S1 = 4, S2 = 8, S3 = 12, S4 = 16, S5 = 24, S6 = 32, S7 = 48;
}

/// <summary>v1.8.0 按钮层级：主要（每块区域最多一个）、次要、危险（删除 / 卸载 / 结束进程）、轻量（工具栏里的辅助操作）。</summary>
public enum BtnKind { Secondary, Primary, Danger, Subtle }

/// <summary>
/// v1.1 新页面使用的界面构建工具：卡片、按钮、标题、统计块、进度条等，
/// 统一 8px 栅格间距与主题资源，保证所有新页面风格一致。
/// </summary>
public static class UiKit
{
    /// <summary>
    /// 是否播放界面动效。Windows「设置 → 辅助功能 → 视觉效果 → 动画效果」关闭时返回 false，
    /// 此时淡入、悬停上浮等动画全部跳过，直接显示最终状态（对应设计规范中的「减少动态效果」）。
    /// </summary>
    public static bool MotionEnabled
    {
        get
        {
            try { return SystemParameters.ClientAreaAnimation; }
            catch { return true; }
        }
    }


    public static FontIcon Icon(string glyph, double size = 16) =>
        new() { Glyph = glyph, FontSize = size, FontFamily = new FontFamily(Glyphs.FontFamily) };

    public static Button Btn(string text, string? glyph = null, Func<Task>? onClick = null, bool primary = false, bool danger = false) =>
        Btn(text, glyph, onClick, danger ? BtnKind.Danger : primary ? BtnKind.Primary : BtnKind.Secondary);

    /// <summary>
    /// 统一按钮（v1.8.0）：高 32、图标 14、图标与文字间距由 WPF-UI 控制；点击期间自动禁用，异常统一提示。
    /// 层级：Primary 品牌蓝实底，Secondary 卡片底 + 细边框，Danger 红色实底，Subtle 透明底（悬停才显示底色）。
    /// </summary>
    public static Button Btn(string text, string? glyph, Func<Task>? onClick, BtnKind kind)
    {
        var b = new Button
        {
            Content = text,
            Margin = new Thickness(0, 0, Sp.S2, 0),
            MinHeight = 32,
            VerticalAlignment = VerticalAlignment.Center,
            Appearance = kind switch
            {
                BtnKind.Primary => ControlAppearance.Primary,
                BtnKind.Danger => ControlAppearance.Danger,
                BtnKind.Subtle => ControlAppearance.Transparent,
                _ => ControlAppearance.Secondary,
            },
        };
        if (glyph != null) b.Icon = Icon(glyph, 14);
        if (onClick != null)
        {
            b.Click += async (_, _) =>
            {
                if (!b.IsEnabled) return;
                b.IsEnabled = false;
                // v1.10.0：执行超过 150ms 时按钮里显示转圈（防重复点击 + 让人知道在干活），结束后恢复原样
                var original = b.Content;
                var originalIcon = b.Icon;
                var spinning = false;
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    if (b.IsEnabled) return;
                    spinning = true;
                    var ring = new ProgressRing { Width = 14, Height = 14, IsIndeterminate = true, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                    var label = new TextBlock { Text = original as string ?? "", VerticalAlignment = VerticalAlignment.Center };
                    var row = new StackPanel { Orientation = Orientation.Horizontal };
                    row.Children.Add(ring);
                    row.Children.Add(label);
                    b.Icon = null;
                    b.Content = row;
                };
                if (original is string) timer.Start();
                try { await onClick(); }
                catch (Exception e) { Shell.ShowError(text, e); }
                finally
                {
                    timer.Stop();
                    if (spinning) { if (b.Content is StackPanel) b.Content = original; b.Icon = originalIcon; }
                    b.IsEnabled = true;
                }
            };
        }
        return b;
    }

    public static Button Btn(string text, string? glyph, Action onClick, bool primary = false) =>
        Btn(text, glyph, () => { onClick(); return Task.CompletedTask; }, primary);

    public static Border Card(UIElement child, Thickness? margin = null, Thickness? padding = null)
    {
        var b = new Border { Child = child, Margin = margin ?? new Thickness(0, 0, 0, 8) };
        b.SetResourceReference(FrameworkElement.StyleProperty, "CardBorder");
        if (padding != null) b.Padding = padding.Value;
        return b;
    }

    public static TextBlock Text(string text, double size = 14, bool bold = false, string brush = "TextFillColorPrimaryBrush", bool wrap = true)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        };
        // v1.8.0：多行中文正文 / 说明统一行高（正文 22、说明 18），避免换行后挤在一起；单行文字不设，保证垂直居中
        if (wrap && size <= Fs.Body)
        {
            t.LineHeight = size <= Fs.Caption ? 18 : size <= Fs.BodySmall ? 20 : 22;
            t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        }
        // 长文字单行截断时，悬停显示全文
        if (!wrap) t.ToolTip = text.Length > 24 ? text : null;
        if (size >= Fs.Title) t.SetResourceReference(TextBlock.FontFamilyProperty, "NumberFont");
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    public static TextBlock Caption(string text, bool wrap = true) => Text(text, Fs.Caption, false, "TextFillColorSecondaryBrush", wrap);

    /// <summary>给元素加左侧间距（图标与文字之间统一 12px），代替在文字前面塞空格。</summary>
    public static T Gap<T>(T e, double left = Sp.S3) where T : FrameworkElement
    {
        e.Margin = new Thickness(left, e.Margin.Top, e.Margin.Right, e.Margin.Bottom);
        e.VerticalAlignment = VerticalAlignment.Center;
        return e;
    }

    /// <summary>一行「状态图标 + 一句话」的结果卡片（如「驱动都是最新的」）。</summary>
    public static Border ResultLine(SymbolRegular symbol, Color color, string text, string? sub = null)
    {
        var body = sub == null ? (FrameworkElement)Text(text, Fs.Body) : Stack(Text(text, Fs.Body, true), Caption(sub));
        return Card(Row(SymbolTile(symbol, color), Gap(body)), padding: new Thickness(Sp.S4, Sp.S3, Sp.S4, Sp.S3));
    }

    public static TextBlock Section(string text)
    {
        var t = new TextBlock { Text = text };
        t.SetResourceReference(FrameworkElement.StyleProperty, "SectionTitle");
        return t;
    }

    /// <summary>单个图标（v1.5.1：有对应 Fluent UI System Icons 时用它，Win10 上不会显示成方框）。</summary>
    public static FrameworkElement Glyph(string glyph, double size = 16, string brush = "AccentTextFillColorPrimaryBrush") =>
        FluentIcons.Create(glyph, size, brush);

    /// <summary>
    /// 表单字段（v1.5.1 版式规范）：标签在左、控件在右，两者垂直居中，间距 8px，控件高 32。
    /// 所有「标签 + 下拉框 / 输入框」的横排都用它，避免标签贴顶。
    /// </summary>
    public static StackPanel FormField(string label, FrameworkElement control)
    {
        var l = Text(label, Fs.BodySmall, false, "TextFillColorSecondaryBrush", false);
        l.VerticalAlignment = VerticalAlignment.Center;
        l.Margin = new Thickness(0, 0, Sp.S2, 0);
        control.VerticalAlignment = VerticalAlignment.Center;
        if (control is Control c && double.IsNaN(c.Height)) c.MinHeight = 32;
        var p = Row(l, control);
        p.VerticalAlignment = VerticalAlignment.Center;
        return p;
    }

    /// <summary>卡片网格（v1.5.1 版式模板「卡片网格」）：按宽度自动分列、铺满整行。</summary>
    public static AdaptiveGrid CardGrid(double minItemWidth = 260, int maxColumns = 6) =>
        new() { MinItemWidth = minItemWidth, MaxColumns = maxColumns, Margin = new Thickness(-4, 0, -4, 0) };

    /// <summary>圆角图标块（36×36）。</summary>
    public static Border IconTile(string glyph, double size = 36)
    {
        // v1.5.1：统一用 Fluent UI System Icons（线性、同一线宽），浅品牌蓝圆角底，圆角 = 尺寸的 28%
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(TileRadius(size)), Child = FluentIcons.Create(glyph, Math.Round(size * 0.5)), VerticalAlignment = VerticalAlignment.Center, Background = Palette.Tint(Palette.Brand) };
    }

    /// <summary>图标块圆角：边长 × 0.28，取偶数（36 → 10、52 → 14），所有图标块同一比例。</summary>
    public static double TileRadius(double size) => Math.Max(4, Math.Round(size * 0.28 / 2) * 2);

    public static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static StackPanel Stack(params UIElement[] children)
    {
        var p = new StackPanel();
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static WrapPanel Wrap(params UIElement[] children)
    {
        var p = new WrapPanel();
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    /// <summary>左：图标+标题+说明，右：操作区 的标准设置行卡片。</summary>
    public static Border SettingRow(string glyph, string title, string desc, UIElement? right, out TextBlock descBlock)
    {
        var g = new System.Windows.Controls.Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(IconTile(glyph));
        descBlock = Caption(desc);
        descBlock.Margin = new Thickness(0, 2, 0, 0);
        if (desc.Length == 0) descBlock.Visibility = Visibility.Collapsed;
        var mid = Stack(Text(title, Fs.Body, true), descBlock);
        mid.Margin = new Thickness(Sp.S4, 0, Sp.S4, 0);
        mid.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Controls.Grid.SetColumn(mid, 1);
        g.Children.Add(mid);
        if (right != null)
        {
            if (right is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            System.Windows.Controls.Grid.SetColumn(right, 2);
            g.Children.Add(right);
        }
        g.MinHeight = 40;
        return Card(g, padding: new Thickness(Sp.S4, Sp.S3, Sp.S4, Sp.S3));
    }

    public static Border SettingRow(string glyph, string title, string desc, UIElement? right) => SettingRow(glyph, title, desc, right, out _);

    /// <summary>统计块：小标题 + 大数字 + 说明。</summary>
    public static Border Stat(string caption, out TextBlock value, out TextBlock sub, string glyph = "")
    {
        value = Text("未检测", Fs.Stat, true, wrap: false); // v1.11.0：不再用「—」占位（看不出是没读到还是没检测）
        value.Margin = new Thickness(0, Sp.S1, 0, 0);
        sub = Caption("");
        var head = Row(glyph.Length > 0 ? Glyph(glyph, 14) : new TextBlock(), Caption(caption, false));
        head.VerticalAlignment = VerticalAlignment.Center;
        if (glyph.Length > 0) ((FrameworkElement)head.Children[0]).Margin = new Thickness(0, 0, Sp.S2, 0);
        return Card(Stack(head, value, sub), new Thickness(Sp.S1), new Thickness(Sp.S4, Sp.S3, Sp.S4, Sp.S3));
    }

    /// <summary>用量条（0~100）。</summary>
    public static System.Windows.Controls.Grid UsageBar(double percent, bool warn = false, double height = 6)
    {
        var g = new System.Windows.Controls.Grid { Height = height, Margin = new Thickness(0, 6, 0, 0) };
        var track = new Border { CornerRadius = new CornerRadius(height / 2) };
        track.SetResourceReference(Border.BackgroundProperty, "ControlStrongFillColorDisabledBrush");
        g.Children.Add(track);
        var fill = new Border { CornerRadius = new CornerRadius(height / 2), HorizontalAlignment = HorizontalAlignment.Left };
        fill.SetResourceReference(Border.BackgroundProperty, warn ? "SystemFillColorCriticalBrush" : "AccentFillColorDefaultBrush");
        g.Children.Add(fill);
        var p = Math.Clamp(percent, 0, 100);
        g.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * p / 100;
        return g;
    }

    public static UniformGrid Cols(int columns, params UIElement[] children)
    {
        var g = new UniformGrid { Columns = columns, Margin = new Thickness(-4, 0, -4, 8) };
        foreach (var c in children) g.Children.Add(c);
        return g;
    }

    public static TextBox Search(string placeholder, Action<string> onChanged)
    {
        var t = new TextBox { PlaceholderText = placeholder, Icon = Icon(Glyphs.Search, 14), Margin = new Thickness(0, 0, 0, Sp.S3), MinHeight = 32 };
        t.TextChanged += (_, _) => onChanged(t.Text ?? "");
        return t;
    }

    public static InfoBar Info(string title, string message, InfoBarSeverity sev = InfoBarSeverity.Informational) =>
        new() { Title = title, Message = message, Severity = sev, IsOpen = true, IsClosable = false, Margin = new Thickness(0, 0, 0, 16) };

    /// <summary>
    /// 内容出现：只做 150ms 透明度过渡，不做位移（避免「每块都滑入」的廉价感）；系统关闭动画时直接显示。
    /// </summary>
    public static void FadeIn(UIElement e, double ms = 150)
    {
        if (!MotionEnabled) { e.Opacity = 1; return; }
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>
    /// v1.10.0「修好就消失」：问题项淡出并收起高度（下方的项自然上移），结束后从父容器移除再回调。
    /// 系统关闭动画时直接移除。用于所有问题列表：修复 / 启用 / 清理 / 卸载成功后调用。
    /// </summary>
    public static void RemoveAnimated(FrameworkElement e, Action? done = null)
    {
        CollapseThen(e, () =>
        {
            switch (VisualTreeHelper.GetParent(e) ?? e.Parent)
            {
                case Panel p: p.Children.Remove(e); break;
                case Decorator d: d.Child = null; break;
                case ContentControl c: c.Content = null; break;
            }
            done?.Invoke();
        });
    }

    /// <summary>
    /// v1.11.0：只做「淡出 + 收起高度」动画，结束后回调，不动父容器。用于数据绑定的列表（ItemsControl）：
    /// 动画结束后由回调从数据集合里删掉这一项（直接改生成的容器会和绑定冲突）。系统关闭动画时立即回调。
    /// </summary>
    public static void CollapseThen(FrameworkElement e, Action done)
    {
        if (!MotionEnabled || !e.IsLoaded || e.ActualHeight <= 0) { done(); return; }
        e.IsHitTestVisible = false;
        var h = e.ActualHeight;
        var m = e.Margin;
        var dur = TimeSpan.FromMilliseconds(260);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)));
        var collapse = new DoubleAnimation(h, 0, dur) { BeginTime = TimeSpan.FromMilliseconds(120), EasingFunction = ease };
        var fired = false;
        collapse.Completed += (_, _) => { if (fired) return; fired = true; done(); };
        e.BeginAnimation(FrameworkElement.MaxHeightProperty, collapse);
        e.BeginAnimation(FrameworkElement.MarginProperty, new ThicknessAnimation(m, new Thickness(m.Left, 0, m.Right, 0), dur) { BeginTime = TimeSpan.FromMilliseconds(120), EasingFunction = ease });
    }

    /// <summary>ItemsControl 里某个数据项对应的容器（找不到返回 null）。</summary>
    public static FrameworkElement? ContainerOf(ItemsControl list, object item) => list.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;

    public static string Bytes(double b) => Services.SystemInfoService.FormatBytes(b);

    /// <summary>图标块：主题色浅底 + 主题色图标（状态图标用对应语义色）。</summary>
    public static Border SymbolTile(SymbolRegular symbol, Color color, double size = 36)
    {
        var icon = new SymbolIcon { Symbol = symbol, FontSize = size * 0.5, Filled = false };
        if (color == Palette.Brand) icon.SetResourceReference(Control.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        else icon.Foreground = Palette.Brush(color);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(TileRadius(size)), Background = Palette.Tint(color),
            Child = icon, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>文字首字母图标块（软件列表等）：统一主题色浅底。</summary>
    public static Border LetterTile(string text, double size = 36)
    {
        var t = new TextBlock { Text = text.Length > 0 ? text[..1].ToUpperInvariant() : "?", FontWeight = FontWeights.SemiBold, FontSize = size * 0.42, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(TileRadius(size)), Background = Palette.Tint(Palette.Brand), Child = t, VerticalAlignment = VerticalAlignment.Center, ToolTip = text };
    }

    /// <summary>
    /// 可点击卡片的悬停反馈（v1.5）：边框变为品牌蓝，卡片抬升 3px 并出现极淡投影；系统关闭动画时只变边框和投影。
    /// </summary>
    public static T HoverLift<T>(T element) where T : FrameworkElement
    {
        Motion.SetHoverLift(element, true);
        element.MouseEnter += (_, _) => { if (element is Border b) b.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush"); };
        element.MouseLeave += (_, _) => { if (element is Border b && !b.IsKeyboardFocusWithin) b.SetResourceReference(Border.BorderBrushProperty, "GlassCardStroke"); };
        return element;
    }

    /// <summary>
    /// 把卡片变成可点击、可用键盘操作的入口：鼠标点击、Tab 聚焦后按 Enter / 空格都会触发；
    /// 聚焦时显示品牌蓝焦点框；读屏软件读出 name。
    /// </summary>
    public static Border Clickable(Border card, Action onClick, string name)
    {
        card.Cursor = System.Windows.Input.Cursors.Hand;
        card.Focusable = true;
        card.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, "BrandFocusVisual");
        System.Windows.Automation.AutomationProperties.SetName(card, name);
        card.MouseLeftButtonUp += (_, _) => onClick();
        card.KeyDown += (_, e) =>
        {
            if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space) { e.Handled = true; onClick(); }
        };
        return HoverLift(card);
    }

    public static Pill MakePill(string text, PillTone tone) => new() { Text = text, Tone = tone, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
}

/// <summary>
/// 全局单一主题色（v1.3）：整个程序只用一种品牌蓝（取自程序图标），所有分类图标都是同一种蓝色浅底 + 蓝色图标；
/// 只有表示状态时才使用语义色：绿色 = 正常 / 成功，橙色 = 警告，红色 = 危险 / 出错。
/// 旧的分类字段保留名字以减少改动，但都指向品牌蓝（或对应的语义色）。
/// </summary>
public static class Palette
{
    public static readonly Color Brand = Color.FromRgb(0x25, 0x63, 0xEB);
    public static readonly Color Success = Color.FromRgb(0x16, 0xA3, 0x4A);
    public static readonly Color Warning = Color.FromRgb(0xD9, 0x77, 0x06);
    public static readonly Color Danger = Color.FromRgb(0xDC, 0x26, 0x26);

    public static readonly Color Home = Brand, SystemSet = Brand, Software = Brand, Driver = Brand, Clean = Brand,
        Disk = Brand, Network = Brand, Personal = Brand, Toolbox = Brand, Settings = Brand;
    /// <summary>「正常 / 已是最新」状态。</summary>
    public static readonly Color Health = Success;
    /// <summary>「有问题的设备」等出错状态。</summary>
    public static readonly Color Hardware = Danger;

    public static readonly Color[] All = { Brand };

    /// <summary>旧接口：现在返回纯品牌色（不再做多色渐变）。</summary>
    public static Brush Gradient(Color c) => Brush(c);

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>浅色底：同一颜色 12% 不透明，深浅色主题下都能看清。</summary>
    public static SolidColorBrush Tint(Color c) => Brush(Color.FromArgb(0x1F, c.R, c.G, c.B));
}

/// <summary>v1.1 新工具页的基类：统一的页边距、标题区、首次显示时加载。</summary>
public abstract class ToolPage : Page
{
    protected StackPanel Root { get; }
    protected PageHeader Header { get; }
    private bool _loadedOnce;

    protected ToolPage(string title, string glyph, string subtitle, UIElement? actions = null)
    {
        Title = title;
        Root = new StackPanel();
        Root.SetResourceReference(StyleProperty, "PageContent");
        Header = new PageHeader { Glyph = glyph, Title = title, Subtitle = subtitle, Content = actions };
        Root.Children.Add(Header);
        Content = Root;
        Loaded += async (_, _) =>
        {
            if (_loadedOnce) { await OnReshownAsync(); return; }
            _loadedOnce = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { await OnFirstShownAsync(); }
            catch (Exception e) { Shell.ShowError(title, e); }
            YiWeiPCToolbox.Core.Smoke.PageLoaded(GetType().Name, sw.Elapsed);
        };
    }

    protected void Add(UIElement e) => Root.Children.Add(e);

    protected virtual Task OnFirstShownAsync() => Task.CompletedTask;
    protected virtual Task OnReshownAsync() => Task.CompletedTask;

    protected static ContentControl Host(UIElement? initial = null) => new() { Content = initial };
}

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

    public static Button Btn(string text, string? glyph = null, Func<Task>? onClick = null, bool primary = false, bool danger = false)
    {
        var b = new Button
        {
            Content = text,
            Margin = new Thickness(0, 0, 8, 0),
            Appearance = danger ? ControlAppearance.Danger : primary ? ControlAppearance.Primary : ControlAppearance.Secondary,
        };
        if (glyph != null) b.Icon = Icon(glyph);
        if (onClick != null)
        {
            b.Click += async (_, _) =>
            {
                b.IsEnabled = false;
                try { await onClick(); }
                catch (Exception e) { Shell.ShowError(text, e); }
                finally { b.IsEnabled = true; }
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
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    public static TextBlock Caption(string text, bool wrap = true) => Text(text, 12, false, "TextFillColorSecondaryBrush", wrap);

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
        var l = Text(label, 13, false, "TextFillColorSecondaryBrush", false);
        l.VerticalAlignment = VerticalAlignment.Center;
        l.Margin = new Thickness(0, 0, 8, 0);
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
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(Math.Round(size * 0.28)), Child = FluentIcons.Create(glyph, size * 0.5), VerticalAlignment = VerticalAlignment.Center, Background = Palette.Tint(Palette.Brand) };
    }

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
        var mid = Stack(Text(title, 14, true), descBlock);
        mid.Margin = new Thickness(16, 0, 16, 0);
        mid.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Controls.Grid.SetColumn(mid, 1);
        g.Children.Add(mid);
        if (right != null)
        {
            if (right is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            System.Windows.Controls.Grid.SetColumn(right, 2);
            g.Children.Add(right);
        }
        return Card(g, padding: new Thickness(16, 12, 16, 12));
    }

    public static Border SettingRow(string glyph, string title, string desc, UIElement? right) => SettingRow(glyph, title, desc, right, out _);

    /// <summary>统计块：小标题 + 大数字 + 说明。</summary>
    public static Border Stat(string caption, out TextBlock value, out TextBlock sub, string glyph = "")
    {
        value = Text("—", 26, true);
        sub = Caption("");
        var head = Row(glyph.Length > 0 ? Glyph(glyph, 14) : new TextBlock(), Caption(caption));
        head.VerticalAlignment = VerticalAlignment.Center;
        if (glyph.Length > 0) ((FrameworkElement)head.Children[0]).Margin = new Thickness(0, 0, 8, 0);
        return Card(Stack(head, value, sub), new Thickness(4));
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
        var t = new TextBox { PlaceholderText = placeholder, Icon = Icon(Glyphs.Filter), Margin = new Thickness(0, 0, 0, 12) };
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

    public static string Bytes(double b) => Services.SystemInfoService.FormatBytes(b);

    /// <summary>图标块：主题色浅底 + 主题色图标（状态图标用对应语义色）。</summary>
    public static Border SymbolTile(SymbolRegular symbol, Color color, double size = 36)
    {
        var icon = new SymbolIcon { Symbol = symbol, FontSize = size * 0.5, Filled = false };
        if (color == Palette.Brand) icon.SetResourceReference(Control.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        else icon.Foreground = Palette.Brush(color);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(8), Background = Palette.Tint(color),
            Child = icon, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>文字首字母图标块（软件列表等）：统一主题色浅底。</summary>
    public static Border LetterTile(string text, double size = 36)
    {
        var t = new TextBlock { Text = text.Length > 0 ? text[..1].ToUpperInvariant() : "?", FontWeight = FontWeights.SemiBold, FontSize = size * 0.42, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(8), Background = Palette.Tint(Palette.Brand), Child = t, VerticalAlignment = VerticalAlignment.Center, ToolTip = text };
    }

    /// <summary>
    /// 可点击卡片的悬停反馈（v1.5）：边框变为品牌蓝，卡片抬升 3px 并出现极淡投影；系统关闭动画时只变边框和投影。
    /// </summary>
    public static T HoverLift<T>(T element) where T : FrameworkElement
    {
        Motion.SetHoverLift(element, true);
        element.MouseEnter += (_, _) => { if (element is Border b) b.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush"); };
        element.MouseLeave += (_, _) => { if (element is Border b && !b.IsKeyboardFocusWithin) b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush"); };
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
            try { await OnFirstShownAsync(); }
            catch (Exception e) { Shell.ShowError(title, e); }
        };
    }

    protected void Add(UIElement e) => Root.Children.Add(e);

    protected virtual Task OnFirstShownAsync() => Task.CompletedTask;
    protected virtual Task OnReshownAsync() => Task.CompletedTask;

    protected static ContentControl Host(UIElement? initial = null) => new() { Content = initial };
}

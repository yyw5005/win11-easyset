using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Win11EasySet.Controls;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Win11EasySet.Views;

/// <summary>
/// v1.1 新页面使用的界面构建工具：卡片、按钮、标题、统计块、进度条等，
/// 统一 8px 栅格间距与主题资源，保证所有新页面风格一致。
/// </summary>
public static class UiKit
{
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

    public static TextBlock Glyph(string glyph, double size = 16, string brush = "AccentTextFillColorPrimaryBrush")
    {
        var t = new TextBlock { Text = glyph, FontSize = size, FontFamily = new FontFamily(Glyphs.FontFamily), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    /// <summary>圆角图标块（36×36）。</summary>
    public static Border IconTile(string glyph, double size = 36)
    {
        var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(8), Child = Glyph(glyph, size * 0.45), VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        return b;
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

    /// <summary>内容淡入（列表加载完成时使用，过渡更柔和）。</summary>
    public static void FadeIn(UIElement e, double ms = 220)
    {
        e.Opacity = 0;
        // 与 HoverLift 共用同一个位移变换，避免互相覆盖
        var tt = e.RenderTransform as TranslateTransform ?? new TranslateTransform();
        e.RenderTransform = tt;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease });
    }

    public static string Bytes(double b) => Services.SystemInfoService.FormatBytes(b);

    /// <summary>彩色图标块：分类色渐变背景 + 白色 Fluent 图标。</summary>
    public static Border SymbolTile(SymbolRegular symbol, Color color, double size = 36)
    {
        var icon = new SymbolIcon { Symbol = symbol, FontSize = size * 0.5, Foreground = Brushes.White, Filled = false };
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.26), Background = Palette.Gradient(color),
            Child = icon, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>文字首字母图标块（软件列表等），颜色按文字稳定取色。</summary>
    public static Border LetterTile(string text, double size = 36)
    {
        var colors = Palette.All;
        var h = 0;
        foreach (var ch in text) h = h * 31 + ch;
        var c = colors[Math.Abs(h) % colors.Length];
        var t = new TextBlock { Text = text.Length > 0 ? text[..1].ToUpperInvariant() : "?", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = size * 0.42, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.26), Background = Palette.Gradient(c), Child = t, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>鼠标悬停时卡片轻微上浮并加深边框，移开后恢复。</summary>
    public static T HoverLift<T>(T element) where T : FrameworkElement
    {
        var tt = element.RenderTransform as TranslateTransform ?? new TranslateTransform();
        element.RenderTransform = tt;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.MouseEnter += (_, _) =>
        {
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-2, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            if (element is Border b) b.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
        };
        element.MouseLeave += (_, _) =>
        {
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            if (element is Border b) b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        };
        return element;
    }

    public static Pill MakePill(string text, PillTone tone) => new() { Text = text, Tone = tone, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
}

/// <summary>功能分类配色：导航图标、页面标题、首页分类卡片统一使用。</summary>
public static class Palette
{
    public static readonly Color Home = Color.FromRgb(0x3B, 0x82, 0xF6);
    public static readonly Color Health = Color.FromRgb(0x10, 0xB9, 0x81);
    public static readonly Color SystemSet = Color.FromRgb(0x63, 0x66, 0xF1);
    public static readonly Color Software = Color.FromRgb(0xF5, 0x9E, 0x0B);
    public static readonly Color Driver = Color.FromRgb(0x8B, 0x5C, 0xF6);
    public static readonly Color Clean = Color.FromRgb(0x14, 0xB8, 0xA6);
    public static readonly Color Disk = Color.FromRgb(0x0E, 0xA5, 0xE9);
    public static readonly Color Network = Color.FromRgb(0x06, 0xB6, 0xD4);
    public static readonly Color Personal = Color.FromRgb(0xEC, 0x48, 0x99);
    public static readonly Color Hardware = Color.FromRgb(0xEF, 0x44, 0x44);
    public static readonly Color Toolbox = Color.FromRgb(0xF9, 0x73, 0x16);
    public static readonly Color Settings = Color.FromRgb(0x64, 0x74, 0x8B);

    public static readonly Color[] All = { Home, Health, SystemSet, Software, Driver, Clean, Disk, Network, Personal, Hardware, Toolbox };

    public static LinearGradientBrush Gradient(Color c)
    {
        Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        var light = Mix(c, Colors.White, 0.18);
        var dark = Mix(c, Colors.Black, 0.12);
        var g = new LinearGradientBrush(light, dark, new Point(0, 0), new Point(1, 1));
        g.Freeze();
        return g;
    }

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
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

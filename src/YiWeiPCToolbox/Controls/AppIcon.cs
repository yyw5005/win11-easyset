using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Views;

namespace YiWeiPCToolbox.Controls;

/// <summary>
/// 软件图标：先显示首字方块，控件真正显示后在后台读取真实图标（本机 → 在线），读到了再替换；读不到就保持首字方块。
/// 用法：&lt;c:AppIcon Source="{Binding IconSrc}" Text="{Binding Name}" Size="36" /&gt;
/// </summary>
public sealed class AppIcon : Grid
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(IconSource), typeof(AppIcon),
        new PropertyMetadata(null, (d, _) => ((AppIcon)d).Request()));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(AppIcon),
        new PropertyMetadata("", (d, _) => ((AppIcon)d).UpdateLetter()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(AppIcon),
        new PropertyMetadata(36.0, (d, _) => ((AppIcon)d).UpdateSize()));

    public IconSource? Source { get => (IconSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    private readonly Border _letterBox;
    private readonly TextBlock _letter;
    private readonly Image _image;
    private int _generation;

    public AppIcon()
    {
        VerticalAlignment = VerticalAlignment.Center;
        _letter = new TextBlock { FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _letter.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        _letterBox = new Border { CornerRadius = new CornerRadius(8), Background = Palette.Tint(Palette.Brand), Child = _letter };
        _image = new Image { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed, SnapsToDevicePixels = true };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Children.Add(_letterBox);
        Children.Add(_image);
        UpdateSize();
        Loaded += (_, _) => Request();
    }

    private void UpdateSize()
    {
        Width = Height = Size;
        _letter.FontSize = Size * 0.42;
        _letterBox.CornerRadius = new CornerRadius(Size >= 40 ? 10 : 8);
        _image.Width = _image.Height = Math.Round(Size * 0.82);
    }

    private void UpdateLetter()
    {
        var t = (Text ?? "").Trim();
        _letter.Text = t.Length > 0 ? t[..1].ToUpperInvariant() : "?";
        ToolTip ??= null;
    }

    private void Show(ImageSource? img)
    {
        if (img == null)
        {
            _image.Source = null;
            _image.Visibility = Visibility.Collapsed;
            _letterBox.Visibility = Visibility.Visible;
            return;
        }
        _image.Source = img;
        _image.Visibility = Visibility.Visible;
        _letterBox.Visibility = Visibility.Collapsed;
    }

    private async void Request()
    {
        var gen = ++_generation;
        var src = Source;
        if (src == null || src.IsEmpty) { Show(null); return; }
        if (AppIconService.TryGetCached(src, out var cached)) { Show(cached); return; }
        Show(null);
        if (!IsLoaded) return; // 等真正显示时再取，列表滚动时只为可见项读取
        try
        {
            var img = await AppIconService.GetAsync(src);
            if (gen == _generation) Show(img);
        }
        catch { /* 保持首字方块 */ }
    }
}

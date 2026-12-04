using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace YiWeiPCToolbox.Controls;

/// <summary>加载骨架屏：带流光动画的占位块。</summary>
public sealed class Skeleton : Grid
{
    private readonly Border _shine;
    private readonly TranslateTransform _move = new();

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(Skeleton), new PropertyMetadata(new CornerRadius(4), OnCorner));

    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }

    private readonly Border _base;

    public Skeleton()
    {
        ClipToBounds = true;
        _base = new Border { CornerRadius = new CornerRadius(4) };
        _base.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            RelativeTransform = _move,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.3),
                new GradientStop(Color.FromArgb(60, 255, 255, 255), 0.5),
                new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.7),
            },
        };
        _shine = new Border { Background = brush, CornerRadius = new CornerRadius(4) };
        Children.Add(_base);
        Children.Add(_shine);
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => _move.BeginAnimation(TranslateTransform.XProperty, null);
    }

    private static void OnCorner(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var s = (Skeleton)d;
        s._base.CornerRadius = (CornerRadius)e.NewValue;
        s._shine.CornerRadius = (CornerRadius)e.NewValue;
    }

    private void Start()
    {
        var anim = new DoubleAnimation(-1, 1, TimeSpan.FromSeconds(1.4))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        _move.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    /// <summary>生成一组「卡片骨架」，用于列表加载时占位。</summary>
    public static UIElement CardList(int count = 5, double height = 72)
    {
        var panel = new StackPanel();
        for (var i = 0; i < count; i++)
        {
            var card = new Border
            {
                Height = height,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16),
                Margin = new Thickness(0, 0, 0, 8),
                BorderThickness = new Thickness(1),
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            var icon = new Skeleton { Width = 24, Height = 24, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left };
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(new Skeleton { Height = 14, Width = 180 + (i % 3) * 60, HorizontalAlignment = HorizontalAlignment.Left });
            lines.Children.Add(new Skeleton { Height = 10, Width = 320 + (i % 2) * 80, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left });
            var sw = new Skeleton { Width = 40, Height = 20, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Right };
            SetColumn(lines, 1);
            SetColumn(sw, 2);
            g.Children.Add(icon);
            g.Children.Add(lines);
            g.Children.Add(sw);
            card.Child = g;
            panel.Children.Add(card);
        }
        return panel;
    }
}

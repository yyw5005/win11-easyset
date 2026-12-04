using System.Windows;
using System.Windows.Controls;

namespace YiWeiPCToolbox.Controls;

/// <summary>
/// 自适应网格：按可用宽度自动决定列数（每列不小于 MinItemWidth），子项拉伸铺满整行，不在右侧留空白。
/// 每行高度取该行最高的子项。用作 ItemsControl 的 ItemsPanel。
/// </summary>
public sealed class AdaptiveGrid : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(280.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(AdaptiveGrid),
        new FrameworkPropertyMetadata(6, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    private int Columns(double width)
    {
        if (double.IsInfinity(width) || width <= 0) return 1;
        return Math.Max(1, Math.Min(MaxColumns, (int)(width / Math.Max(1, MinItemWidth))));
    }

    protected override Size MeasureOverride(Size available)
    {
        var cols = Columns(available.Width);
        var colW = double.IsInfinity(available.Width) ? MinItemWidth : available.Width / cols;
        double total = 0, rowH = 0;
        var i = 0;
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(colW, double.PositiveInfinity));
            rowH = Math.Max(rowH, c.DesiredSize.Height);
            if (++i % cols == 0) { total += rowH; rowH = 0; }
        }
        total += rowH;
        return new Size(double.IsInfinity(available.Width) ? colW * Math.Min(cols, Math.Max(1, InternalChildren.Count)) : available.Width, total);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var cols = Columns(final.Width);
        var colW = final.Width / cols;
        double y = 0;
        var kids = InternalChildren.Cast<UIElement>().ToList();
        for (var r = 0; r < kids.Count; r += cols)
        {
            var row = kids.Skip(r).Take(cols).ToList();
            var h = row.Max(c => c.DesiredSize.Height);
            for (var k = 0; k < row.Count; k++) row[k].Arrange(new Rect(k * colW, y, colW, h));
            y += h;
        }
        return final;
    }
}

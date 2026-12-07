using System.Windows;
using System.Windows.Controls;

namespace YiWeiPCToolbox.Controls.Glass;

/// <summary>
/// v1.9.0 选中透镜：一块玻璃在一组选项之间滑动（顶部模块栏、二级导航、分段按钮）。
/// 放在选项下面的一层 Canvas 里（文字在透镜上方，始终清晰）。四条边各用一个弹簧：
/// 前进方向的边弹簧更快、后面的边更慢，移动时透镜会被自然地拉长，停下时收回——像一滴液态玻璃流过去。
/// 只有切换选中项时才运动；静止时不做任何逐帧工作。窗口缩放导致目标位置变化时直接对齐（不动画）。
/// </summary>
public sealed class GlassLens
{
    private readonly Canvas _layer;
    private readonly GlassSurface _glass;
    private readonly Spring _left, _top, _right, _bottom;
    private FrameworkElement? _target;
    private bool _placed;
    private Rect _lastTargetRect = Rect.Empty;

    /// <summary>透镜相对目标的内缩（正数 = 比目标小一圈）。</summary>
    public Thickness Inset { get; set; } = new(0);

    public GlassSurface Surface => _glass;

    public GlassLens(Canvas layer, GlassKind kind, double cornerRadius)
    {
        _layer = layer;
        _layer.IsHitTestVisible = false;
        _glass = new GlassSurface { Kind = kind, CornerRadius = cornerRadius, Elevation = 1, PointerGlow = false, Visibility = Visibility.Collapsed };
        _layer.Children.Add(_glass);
        _left = new Spring(0, _ => Apply(), 0.62, 0.34) { Epsilon = 0.25 };
        _top = new Spring(0, _ => Apply(), 0.62, 0.34) { Epsilon = 0.25 };
        _right = new Spring(0, _ => Apply(), 0.62, 0.34) { Epsilon = 0.25 };
        _bottom = new Spring(0, _ => Apply(), 0.62, 0.34) { Epsilon = 0.25 };
        _layer.LayoutUpdated += (_, _) => FollowLayout();
    }

    /// <summary>移动到目标元素（null 隐藏透镜）。</summary>
    public void MoveTo(FrameworkElement? target, bool animate = true)
    {
        _target = target;
        if (target == null || !target.IsVisible)
        {
            _glass.Visibility = Visibility.Collapsed;
            _placed = false;
            return;
        }
        if (!TryGetRect(target, out var rect))
        {
            // 还没布局：布局完成后再放
            target.Dispatcher.BeginInvoke(() => { if (ReferenceEquals(_target, target)) MoveTo(target, false); }, System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        _lastTargetRect = rect;
        _glass.Visibility = Visibility.Visible;
        if (!_placed || !animate || !GlassFx.MotionOn)
        {
            _placed = true;
            _left.Snap(rect.Left); _top.Snap(rect.Top); _right.Snap(rect.Right); _bottom.Snap(rect.Bottom);
            return;
        }
        // 前进方向的边更快（周期短），后面的边更慢 → 移动中拉长，停下回弹
        const double fast = 0.26, slow = 0.42;
        var right = rect.Left > _left.Target;
        var down = rect.Top > _top.Target;
        _left.Period = right ? slow : fast;
        _right.Period = right ? fast : slow;
        _top.Period = down ? slow : fast;
        _bottom.Period = down ? fast : slow;
        _left.To(rect.Left); _top.To(rect.Top); _right.To(rect.Right); _bottom.To(rect.Bottom);
    }

    private bool TryGetRect(FrameworkElement target, out Rect rect)
    {
        rect = Rect.Empty;
        try
        {
            if (target.ActualWidth <= 0 || !_layer.IsVisible) return false;
            var p = target.TransformToVisual(_layer).Transform(new Point(0, 0));
            rect = new Rect(p.X + Inset.Left, p.Y + Inset.Top,
                Math.Max(0, target.ActualWidth - Inset.Left - Inset.Right), Math.Max(0, target.ActualHeight - Inset.Top - Inset.Bottom));
            return true;
        }
        catch { return false; }
    }

    /// <summary>布局变化（窗口缩放、导航栏宽度变化）时，静止的透镜直接贴到目标的新位置。</summary>
    private void FollowLayout()
    {
        if (_target == null || !_placed || _left.IsMoving || _right.IsMoving || _top.IsMoving || _bottom.IsMoving) return;
        if (!TryGetRect(_target, out var rect) || rect == _lastTargetRect) return;
        _lastTargetRect = rect;
        _left.Snap(rect.Left); _top.Snap(rect.Top); _right.Snap(rect.Right); _bottom.Snap(rect.Bottom);
    }

    private void Apply()
    {
        var l = _left.Value;
        var t = _top.Value;
        var w = Math.Max(0, _right.Value - l);
        var h = Math.Max(0, _bottom.Value - t);
        Canvas.SetLeft(_glass, l);
        Canvas.SetTop(_glass, t);
        _glass.Width = w;
        _glass.Height = h;
    }
}

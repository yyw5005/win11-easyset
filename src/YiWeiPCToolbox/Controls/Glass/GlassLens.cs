using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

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
        _layer.SizeChanged += (_, _) => FollowLayout(force: true);
        // v1.9.1：弹簧停稳后再核对一次（移动途中发生的布局变化会被跳过，停稳后补上）
        foreach (var sp in new[] { _left, _top, _right, _bottom }) sp.Settled += () => FollowLayout(force: true);
        _layer.Loaded += (_, _) =>
        {
            if (PresentationSource.FromVisual(_layer) is System.Windows.Interop.HwndSource src && src.RootVisual is FrameworkElement root && root is Window w)
            {
                w.DpiChanged -= OnDpiChanged;
                w.DpiChanged += OnDpiChanged;
                w.StateChanged -= OnWindowStateChanged;
                w.StateChanged += OnWindowStateChanged;
            }
        };
    }

    private void OnDpiChanged(object sender, DpiChangedEventArgs e) => ResyncLater();
    private void OnWindowStateChanged(object? sender, EventArgs e) => ResyncLater();

    /// <summary>窗口最大化 / 还原、DPI 变化后，等布局完成再贴一次（不动画）。</summary>
    private void ResyncLater() =>
        _layer.Dispatcher.BeginInvoke(() => FollowLayout(force: true), System.Windows.Threading.DispatcherPriority.Loaded);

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

    /// <summary>
    /// v1.9.1：目标在透镜层坐标系里的「布局位置」。
    /// 以前用 TransformToVisual，它会把目标自己（以及祖先）的 RenderTransform 算进去：按钮按下时的弹簧缩放、悬停上移 2px、
    /// 页面切换的缩放过渡都会让透镜偏几像素，而且这些变换结束时不触发布局，透镜就一直歪着。
    /// 现在只累加布局偏移（VisualTreeHelper.GetOffset，不含 RenderTransform），再按设备像素取整，125% / 150% 缩放下边缘不发虚。
    /// </summary>
    private bool TryGetRect(FrameworkElement target, out Rect rect)
    {
        rect = Rect.Empty;
        try
        {
            if (target.ActualWidth <= 0 || !_layer.IsVisible || !target.IsVisible) return false;
            if (!TryLayoutOffset(target, _layer, out var p)) return false;
            var dpi = VisualTreeHelper.GetDpi(_layer);
            double SnapX(double v) => Math.Round(v * dpi.DpiScaleX) / dpi.DpiScaleX;
            double SnapY(double v) => Math.Round(v * dpi.DpiScaleY) / dpi.DpiScaleY;
            var l = SnapX(p.X + Inset.Left);
            var t = SnapY(p.Y + Inset.Top);
            var r = SnapX(p.X + target.ActualWidth - Inset.Right);
            var b = SnapY(p.Y + target.ActualHeight - Inset.Bottom);
            rect = new Rect(l, t, Math.Max(0, r - l), Math.Max(0, b - t));
            return true;
        }
        catch { return false; }
    }

    /// <summary>target 相对 layer 的布局偏移（经过两者的最近公共祖先，忽略所有 RenderTransform）。</summary>
    internal static bool TryLayoutOffset(Visual target, Visual layer, out Point offset)
    {
        offset = default;
        var chain = new Dictionary<DependencyObject, Vector>();
        var acc = new Vector();
        DependencyObject? d = target;
        while (d is Visual v)
        {
            chain[d] = acc;
            acc += VisualTreeHelper.GetOffset(v);
            d = VisualTreeHelper.GetParent(d);
        }
        var lacc = new Vector();
        d = layer;
        while (d is Visual v)
        {
            if (chain.TryGetValue(d, out var tacc))
            {
                var diff = tacc - lacc;
                offset = new Point(diff.X, diff.Y);
                return true;
            }
            lacc += VisualTreeHelper.GetOffset(v);
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    /// <summary>布局变化（窗口缩放、导航栏宽度变化）时，静止的透镜直接贴到目标的新位置。</summary>
    private void FollowLayout(bool force = false)
    {
        if (_target == null || !_placed || _left.IsMoving || _right.IsMoving || _top.IsMoving || _bottom.IsMoving) return;
        if (!TryGetRect(_target, out var rect)) return;
        if (rect == _lastTargetRect && !force) return;
        if (rect == _lastTargetRect && Math.Abs(_left.Value - rect.Left) < 0.01 && Math.Abs(_top.Value - rect.Top) < 0.01 &&
            Math.Abs(_right.Value - rect.Right) < 0.01 && Math.Abs(_bottom.Value - rect.Bottom) < 0.01) return;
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

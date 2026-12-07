using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace YiWeiPCToolbox.Views;

/// <summary>
/// v1.10.0 全局交互规范（程序启动时安装一次，对所有页面生效）：
/// • 悬停提示统一 500ms 后出现、显示 8 秒，鼠标移到相邻控件时 200ms 内切换（不会一路弹个不停）；
/// • 嵌套滚动：页面里的列表 / 文本框滚到头以后，鼠标滚轮交给外层页面继续滚（以前会卡在内层不动）；
/// • 文本框获得键盘焦点时全选内容（搜索框直接输入就能替换旧关键词）。
/// </summary>
public static class InteractionKit
{
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        ToolTipService.InitialShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(500));
        ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(8000));
        ToolTipService.BetweenShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(200));
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnPreviewMouseWheel));
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnTextBoxFocus));
    }

    /// <summary>内层滚动区已经到顶 / 到底（或根本不能滚）时，把这次滚轮转给外层的滚动区。</summary>
    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not ScrollViewer sv) return;
        // 预览事件从外往里传：只让离鼠标最近的那一层滚动区来判断，外层不要抢先接管
        if (e.OriginalSource is DependencyObject src && NearestScrollViewer(src) != sv) return;
        var canScroll = sv.ScrollableHeight > 0 && sv.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled;
        var atTop = sv.VerticalOffset <= 0;
        var atBottom = sv.VerticalOffset >= sv.ScrollableHeight - 0.5;
        if (canScroll && !(e.Delta > 0 && atTop) && !(e.Delta < 0 && atBottom)) return;
        var parent = FindParentScrollViewer(sv);
        if (parent == null) return;
        e.Handled = true;
        parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = sv });
    }

    private static ScrollViewer? NearestScrollViewer(DependencyObject d)
    {
        DependencyObject? p = d;
        while (p != null)
        {
            if (p is ScrollViewer s) return s;
            p = p is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p);
        }
        return null;
    }

    private static ScrollViewer? FindParentScrollViewer(DependencyObject d)
    {
        var p = VisualTreeHelper.GetParent(d);
        while (p != null)
        {
            if (p is ScrollViewer s) return s;
            p = VisualTreeHelper.GetParent(p);
        }
        return null;
    }

    private static void OnTextBoxFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { IsReadOnly: false, AcceptsReturn: false } tb && e.KeyboardDevice.IsKeyDown(Key.Tab))
            tb.SelectAll();
    }
}

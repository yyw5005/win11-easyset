using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace YiWeiPCToolbox.Controls.Glass;

/// <summary>
/// v1.9.0 一体玻璃按钮组 / 分段选择器：几个选项共用一整块玻璃，选中项是一块在它们之间滑动的玻璃透镜。
/// • 选择模式（默认）：点哪个，透镜滑到哪个，触发 <see cref="SelectionChanged"/>；
/// • 操作模式（<see cref="ActionMode"/> = true）：用于「一组相关操作」，透镜跟随鼠标指向的按钮，移开后隐藏，点击执行对应操作。
/// 键盘：Tab 进入，←/→ 切换，Enter / 空格确认。读屏：每个选项都是按钮并带名称。
/// </summary>
public sealed class GlassSegmented : GlassSurface
{
    private readonly Canvas _lensLayer = new();
    private readonly UniformGrid _items = new() { Rows = 1 };
    private readonly GlassLens _lens;
    private readonly List<Button> _buttons = new();
    private int _selected = -1;

    public event Action<int>? SelectionChanged;

    public bool ActionMode { get; }

    public int SelectedIndex
    {
        get => _selected;
        set => Select(value, false, false);
    }

    public GlassSegmented(IEnumerable<string> labels, bool actionMode = false, double height = 36)
    {
        ActionMode = actionMode;
        Kind = GlassKind.Clear;
        CornerRadius = height / 2;
        Elevation = 0;
        PointerGlow = false;
        Height = height;
        HorizontalAlignment = HorizontalAlignment.Left;
        _lens = new GlassLens(_lensLayer, GlassKind.Clear, (height - 6) / 2) { Inset = new Thickness(3) };
        _lens.Surface.SetResourceReference(GlassSurface.BackgroundProperty, "GlassLensFill");
        Children.Add(_lensLayer);
        Children.Add(_items);
        var i = 0;
        foreach (var label in labels)
        {
            var index = i++;
            var b = new Button
            {
                Content = label, MinWidth = 72, Padding = new Thickness(16, 0, 16, 0), Cursor = Cursors.Hand,
                FontSize = 13, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            };
            b.SetResourceReference(StyleProperty, "GlassSegmentButton");
            AutomationProperties.SetName(b, label);
            b.Click += (_, _) =>
            {
                if (ActionMode) Activated?.Invoke(index);
                else Select(index, true, true);
            };
            if (ActionMode)
            {
                b.MouseEnter += (_, _) => _lens.MoveTo(b);
                b.GotKeyboardFocus += (_, _) => _lens.MoveTo(b);
            }
            b.PreviewKeyDown += (_, e) => OnKey(index, e);
            _buttons.Add(b);
            _items.Children.Add(b);
        }
        if (ActionMode)
        {
            MouseLeave += (_, _) => { if (!IsKeyboardFocusWithin) _lens.MoveTo(null); };
            LostKeyboardFocus += (_, _) => { if (!IsMouseOver && !IsKeyboardFocusWithin) _lens.MoveTo(null); };
        }
        Loaded += (_, _) => { if (_selected >= 0) _lens.MoveTo(_buttons[_selected], false); };
    }

    /// <summary>操作模式下点击某个按钮。</summary>
    public event Action<int>? Activated;

    private void OnKey(int index, KeyEventArgs e)
    {
        var next = e.Key switch { Key.Left => index - 1, Key.Right => index + 1, _ => -1 };
        if (next < 0 || next >= _buttons.Count) return;
        e.Handled = true;
        _buttons[next].Focus();
        if (!ActionMode) Select(next, true, true);
    }

    private void Select(int index, bool animate, bool raise)
    {
        if (index < 0 || index >= _buttons.Count) return;
        var changed = index != _selected;
        _selected = index;
        for (var i = 0; i < _buttons.Count; i++)
        {
            _buttons[i].FontWeight = i == index ? FontWeights.SemiBold : FontWeights.Normal;
            _buttons[i].SetResourceReference(Control.ForegroundProperty, i == index ? "TextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
        }
        if (!ActionMode) _lens.MoveTo(_buttons[index], animate && IsLoaded);
        if (changed && raise) SelectionChanged?.Invoke(index);
    }
}

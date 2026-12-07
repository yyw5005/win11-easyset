using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace YiWeiPCToolbox.Controls;

/// <summary>
/// 长时间操作的实时输出控制台：标题 + 状态 + 进度条 + 等宽字体日志区 + 复制 / 清空 / 取消。
/// Append 可在任意线程调用，内部按 120ms 批量刷新，避免大量输出卡住界面。
/// DISM 一类工具用 \r 刷新的进度行会被合并成一行，并解析出百分比显示在进度条上。
/// </summary>
public sealed partial class OperationConsole : Border
{
    private static readonly Regex PercentRx = new(@"(\d{1,3}(?:[.,]\d+)?)\s*%", RegexOptions.Compiled);

    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressRing _ring = new() { Width = 16, Height = 16, IsIndeterminate = true, Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBlock _doneIcon = new() { FontSize = 16, Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
    private readonly ProgressBar _bar = new() { Height = 3, Margin = new Thickness(0, 10, 0, 0), Minimum = 0, Maximum = 100, IsIndeterminate = true };
    private readonly TextBox _text = new()
    {
        IsReadOnly = true,
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"),
        FontSize = 12,
        TextWrapping = TextWrapping.NoWrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(12, 8, 12, 8),
        Height = 240,
        Margin = new Thickness(0, 10, 0, 0),
    };
    private readonly Wpf.Ui.Controls.Button _cancel = new() { Content = "取消", Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly List<string> _lines = new();
    private readonly object _gate = new();
    private readonly DispatcherTimer _flush = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _dirty, _lastWasProgress;
    private double? _percent;
    private CancellationTokenSource? _cts;
    private DateTime _startedAt;

    public bool IsRunning { get; private set; }

    /// <summary>v1.11.0：日志默认折叠（只显示标题与状态，点「展开日志」才显示详细输出）。</summary>
    public bool CollapsibleLog
    {
        get => _collapsible;
        set { _collapsible = value; _toggle.Visibility = value ? Visibility.Visible : Visibility.Collapsed; SetLogOpen(!value); }
    }
    private bool _collapsible;
    private readonly Wpf.Ui.Controls.Button _toggle = new() { Content = "展开日志", Appearance = ControlAppearance.Transparent, Visibility = Visibility.Collapsed };

    /// <summary>v1.11.0：结束时状态栏只写「完成 / 未完成 · 用时」，详细原因由调用方显示在对应卡片里（避免同一句话出现两遍）。</summary>
    public bool CompactEnd { get; set; }

    private void SetLogOpen(bool open)
    {
        _text.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _toggle.Content = open ? "收起日志" : "展开日志";
    }

    public static readonly DependencyProperty ConsoleHeightProperty = DependencyProperty.Register(
        nameof(ConsoleHeight), typeof(double), typeof(OperationConsole), new PropertyMetadata(240d, (d, e) => ((OperationConsole)d)._text.Height = (double)e.NewValue));

    public double ConsoleHeight { get => (double)GetValue(ConsoleHeightProperty); set => SetValue(ConsoleHeightProperty, value); }

    public OperationConsole()
    {
        Visibility = Visibility.Collapsed;
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(16, 12, 16, 12);
        Margin = new Thickness(0, 0, 0, 16);
        SetResourceReference(BackgroundProperty, "GlassCardFill");
        SetResourceReference(BorderBrushProperty, "GlassCardStroke");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _text.SetResourceReference(TextBox.BackgroundProperty, "ControlFillColorSecondaryBrush");
        _text.SetResourceReference(TextBox.ForegroundProperty, "TextFillColorPrimaryBrush");
        _doneIcon.FontFamily = new FontFamily(YiWeiPCToolbox.Glyphs.FontFamily);

        var copy = new Wpf.Ui.Controls.Button { Content = "复制", Appearance = ControlAppearance.Transparent };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(_text.Text); Views.ToastService.Quick("已复制输出内容"); }
            catch { /* 剪贴板被占用时忽略 */ }
        };
        var clear = new Wpf.Ui.Controls.Button { Content = "收起", Appearance = ControlAppearance.Transparent, Margin = new Thickness(4, 0, 0, 0) };
        clear.Click += (_, _) => { if (!IsRunning) Visibility = Visibility.Collapsed; };
        _cancel.Click += (_, _) =>
        {
            _cts?.Cancel();
            _cancel.IsEnabled = false;
            _status.Text = "正在取消…";
        };

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(_ring);
        left.Children.Add(_doneIcon);
        left.Children.Add(_title);
        head.Children.Add(left);
        Grid.SetColumn(_status, 1);
        head.Children.Add(_status);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        _toggle.Click += (_, _) => SetLogOpen(_text.Visibility != Visibility.Visible);
        right.Children.Add(_toggle);
        right.Children.Add(copy);
        right.Children.Add(clear);
        right.Children.Add(_cancel);
        Grid.SetColumn(right, 2);
        head.Children.Add(right);

        var root = new StackPanel();
        root.Children.Add(head);
        root.Children.Add(_bar);
        root.Children.Add(_text);
        Child = root;

        _flush.Tick += (_, _) => Flush();
        _clock.Tick += (_, _) => UpdateElapsed();
    }

    /// <summary>开始一个新操作。返回的令牌在用户点「取消」时触发（canCancel=false 时不显示取消按钮）。</summary>
    public CancellationToken Begin(string title, bool canCancel = true, bool reveal = true)
    {
        lock (_gate)
        {
            _lines.Clear();
            _lastWasProgress = false;
            _percent = null;
            _dirty = true;
        }
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        IsRunning = true;
        _startedAt = DateTime.Now;
        _title.Text = title;
        _status.Text = "运行中…";
        _ring.Visibility = Visibility.Visible;
        _doneIcon.Visibility = Visibility.Collapsed;
        _bar.Visibility = Visibility.Visible;
        _bar.IsIndeterminate = true;
        _cancel.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
        _cancel.IsEnabled = true;
        Visibility = Visibility.Visible;
        _flush.Start();
        _clock.Start();
        Flush();
        // v1.11.0：页面打开时自动开始的后台检查不滚动页面（之前软件更新页一打开就跳到输出框，页头被滚走）
        if (reveal) BringIntoView();
        return _cts.Token;
    }

    /// <summary>追加一行输出（任意线程）。</summary>
    public void Append(string? line)
    {
        if (line == null) return;
        var trimmed = line.TrimEnd();
        if (trimmed.Length == 0) return;
        var isProgress = trimmed.TrimStart().StartsWith('[') && trimmed.Contains('%');
        lock (_gate)
        {
            if (isProgress && _lastWasProgress && _lines.Count > 0) _lines[^1] = trimmed;
            else _lines.Add(trimmed);
            if (_lines.Count > 3000) _lines.RemoveRange(0, _lines.Count - 3000);
            _lastWasProgress = isProgress;
            if (isProgress)
            {
                var m = PercentRx.Match(trimmed);
                if (m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var p))
                    _percent = Math.Clamp(p, 0, 100);
            }
            _dirty = true;
        }
    }

    /// <summary>结束操作，显示成功 / 失败状态。</summary>
    public void End(bool ok, string message)
    {
        Dispatcher.BeginInvoke(() =>
        {
            IsRunning = false;
            Flush();
            _flush.Stop();
            _clock.Stop();
            _ring.Visibility = Visibility.Collapsed;
            _doneIcon.Visibility = Visibility.Visible;
            _doneIcon.Text = ok ? YiWeiPCToolbox.Glyphs.Completed : YiWeiPCToolbox.Glyphs.Error;
            _doneIcon.SetResourceReference(TextBlock.ForegroundProperty, ok ? "SystemFillColorSuccessBrush" : "SystemFillColorCriticalBrush");
            _bar.IsIndeterminate = false;
            _bar.Value = ok ? 100 : _bar.Value;
            _bar.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
            _cancel.Visibility = Visibility.Collapsed;
            _status.Text = CompactEnd ? $"{(ok ? "已完成" : "未完成，原因见上方")} · 用时 {Elapsed()}" : $"{message} · 用时 {Elapsed()}";
        });
    }

    private string Elapsed()
    {
        var t = DateTime.Now - _startedAt;
        return t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} 分 {t.Seconds} 秒" : $"{Math.Max(1, t.Seconds)} 秒";
    }

    private void UpdateElapsed()
    {
        if (IsRunning) _status.Text = $"运行中 · 已用时 {Elapsed()}";
    }

    private void Flush()
    {
        string text;
        double? pct;
        lock (_gate)
        {
            if (!_dirty) return;
            _dirty = false;
            text = string.Join(Environment.NewLine, _lines);
            pct = _percent;
        }
        _text.Text = text;
        _text.ScrollToEnd();
        if (pct is { } p && IsRunning)
        {
            _bar.IsIndeterminate = false;
            _bar.Value = p;
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using YiWeiPCToolbox.Controls.Glass;

namespace YiWeiPCToolbox.Views;

/// <summary>
/// Toast 通知（基于 WPF-UI InfoBar），可附带一个操作按钮。
/// v1.9.0：放在窗口底部居中，装在一块磨砂玻璃里（<see cref="GlassSurface"/>，浮层阴影），从底部弹簧弹起、落下淡出；
/// 最新的一条在最下面，最多同时 4 条。系统关闭动画 / 简洁模式时直接出现、直接消失。
/// </summary>
public sealed class ToastService
{
    private Panel? _host;

    public void Attach(Panel host) => _host = host;

    /// <summary>简短的成功提示（供控件内部使用）。</summary>
    public static void Quick(string message) => Shell.Toast.Success("提示", message);

    public void Success(string title, string message, string? actionText = null, Func<Task>? action = null) =>
        Show(title, message, InfoBarSeverity.Success, actionText, action);

    public void Info(string title, string message, string? actionText = null, Func<Task>? action = null) =>
        Show(title, message, InfoBarSeverity.Informational, actionText, action);

    public void Warning(string title, string message, string? actionText = null, Func<Task>? action = null) =>
        Show(title, message, InfoBarSeverity.Warning, actionText, action, 6000);

    public void Error(string title, string message, string? actionText = null, Func<Task>? action = null) =>
        Show(title, message, InfoBarSeverity.Error, actionText, action, 7000);

    public void Show(string title, string message, InfoBarSeverity severity, string? actionText = null,
        Func<Task>? action = null, int durationMs = 5000)
    {
        if (_host == null) return;
        if (!_host.Dispatcher.CheckAccess())
        {
            _host.Dispatcher.BeginInvoke(() => Show(title, message, severity, actionText, action, durationMs));
            return;
        }

        // v1.11.0：提示要小、不挡按钮——正文最多约 2 行（完整内容放在悬停提示与日志里），几秒后自动消失
        var full = message;
        if (message.Length > 70) message = message[..68].TrimEnd('，', '。', '；', ' ') + "…";
        var bar = new InfoBar
        {
            Title = title,
            Message = message,
            ToolTip = full.Length > message.Length ? full : null,
            Severity = severity,
            IsOpen = true,
            IsClosable = true,
            Margin = new Thickness(0),
        };

        // 磨砂玻璃外壳：文字（InfoBar）在玻璃层之上，不进任何 Effect；玻璃模式下 InfoBar 自身底色透明，露出玻璃
        var container = new GlassSurface
        {
            Width = 380,
            Kind = GlassKind.Frosted,
            CornerRadius = 16,
            Elevation = 2,
            Margin = new Thickness(0, 8, 0, 0),
        };
        if (GlassFx.Enabled)
        {
            bar.Background = Brushes.Transparent;
            bar.BorderBrush = Brushes.Transparent;
        }
        bar.Margin = new Thickness(2);
        container.Children.Add(bar);

        if (actionText != null && action != null)
        {
            var btn = new Wpf.Ui.Controls.Button
            {
                Content = actionText,
                Appearance = ControlAppearance.Primary,
                Margin = new Thickness(0, 0, 0, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            btn.Click += async (_, _) =>
            {
                btn.IsEnabled = false;
                Dismiss(container);
                try { await action(); }
                catch (Exception e) { Shell.ShowError(title, e); }
            };
            bar.Content = btn;
            durationMs = Math.Max(durationMs, 7000);
        }

        var dpd = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(InfoBar.IsOpenProperty, typeof(InfoBar));
        dpd.AddValueChanged(bar, (_, _) =>
        {
            if (!bar.IsOpen) Remove(container);
        });

        _host.Children.Add(container);
        while (_host.Children.Count > 4) Remove((FrameworkElement)_host.Children[0]);
        GlassInteraction.Rise(container, fromY: 40, fromScale: 0.9, ms: 600, damping: 0.58);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(durationMs) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (container.IsMouseOver)
            {
                timer.Interval = TimeSpan.FromSeconds(2);
                timer.Start();
                return;
            }
            Dismiss(container);
        };
        timer.Start();
    }

    private void Dismiss(FrameworkElement container)
    {
        if (container.Tag is "closing") return;
        container.Tag = "closing";
        GlassInteraction.Sink(container, () => Remove(container), toY: 24, toScale: 0.94, ms: 220);
    }

    private void Remove(FrameworkElement container)
    {
        if (_host != null && _host.Children.Contains(container)) _host.Children.Remove(container);
    }
}

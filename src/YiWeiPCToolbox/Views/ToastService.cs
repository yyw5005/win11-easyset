using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace YiWeiPCToolbox.Views;

/// <summary>右上角的 Toast 通知（基于 WPF-UI InfoBar），带滑入 / 淡出动画，可附带一个操作按钮。</summary>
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
        Show(title, message, InfoBarSeverity.Warning, actionText, action, 9000);

    public void Error(string title, string message, string? actionText = null, Func<Task>? action = null) =>
        Show(title, message, InfoBarSeverity.Error, actionText, action, 10000);

    public void Show(string title, string message, InfoBarSeverity severity, string? actionText = null,
        Func<Task>? action = null, int durationMs = 5000)
    {
        if (_host == null) return;
        if (!_host.Dispatcher.CheckAccess())
        {
            _host.Dispatcher.BeginInvoke(() => Show(title, message, severity, actionText, action, durationMs));
            return;
        }

        var bar = new InfoBar
        {
            Title = title,
            Message = message,
            Severity = severity,
            IsOpen = true,
            IsClosable = true,
            Margin = new Thickness(0),
        };

        var container = new Border
        {
            Width = 400,
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = bar,
            Opacity = 0,
            RenderTransform = new TranslateTransform(48, 0),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.18, Direction = 270 },
        };
        container.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");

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
            durationMs = Math.Max(durationMs, 9000);
        }

        var dpd = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(InfoBar.IsOpenProperty, typeof(InfoBar));
        dpd.AddValueChanged(bar, (_, _) =>
        {
            if (!bar.IsOpen) Remove(container);
        });

        _host.Children.Insert(0, container);
        while (_host.Children.Count > 4) Remove((FrameworkElement)_host.Children[^1]);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        container.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        ((TranslateTransform)container.RenderTransform).BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });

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
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, _) => Remove(container);
        container.BeginAnimation(UIElement.OpacityProperty, fade);
        if (container.RenderTransform is TranslateTransform tt)
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(48, TimeSpan.FromMilliseconds(200)));
    }

    private void Remove(FrameworkElement container)
    {
        if (_host != null && _host.Children.Contains(container)) _host.Children.Remove(container);
    }
}

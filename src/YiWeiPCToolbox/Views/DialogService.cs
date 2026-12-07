using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views;

/// <summary>对话框：确认、风险确认、修改前对比清单。</summary>
public sealed class DialogService
{
    private ContentDialogHost? _host;

    public void Attach(ContentDialogHost host) => _host = host;

    private ContentDialog Create()
    {
        var dlg = _host != null ? new ContentDialog(_host) : new ContentDialog();
        // v1.9.0：对话框是一块从下方「升起」的磨砂玻璃（略超过原尺寸再停稳），背后整页压暗（ContentDialogSmokeFill 由 GlassFx 加深）
        dlg.Loaded += (_, _) => RisePanel(dlg);
        return dlg;
    }

    private static void RisePanel(ContentDialog dlg)
    {
        try
        {
            var panel = FindPanel(dlg, Application.Current.TryFindResource("ContentDialogBackground"), dlg.ActualWidth);
            if (panel != null) YiWeiPCToolbox.Controls.Glass.GlassInteraction.Rise(panel, fromY: 32, fromScale: 0.92, ms: 600, damping: 0.6);
        }
        catch { }
    }

    /// <summary>在对话框模板里找到对话框本体（背景是 ContentDialogBackground 的那块，或者第一块比整个宿主小的圆角面板）。</summary>
    private static FrameworkElement? FindPanel(DependencyObject root, object? bg, double hostWidth)
    {
        Border? fallback = null;
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var d = queue.Dequeue();
            if (d is Border b && !ReferenceEquals(b, root))
            {
                if (bg != null && ReferenceEquals(b.Background, bg)) return b;
                if (fallback == null && b.CornerRadius.TopLeft >= 4 && b.ActualWidth > 0 && b.ActualWidth < hostWidth * 0.95) fallback = b;
            }
            var n = VisualTreeHelper.GetChildrenCount(d);
            for (var i = 0; i < n; i++) queue.Enqueue(VisualTreeHelper.GetChild(d, i));
        }
        return fallback;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primary = "确定", string close = "取消", bool danger = false)
    {
        if (Smoke.Enabled) { Smoke.Write("DIALOG", "确认（自动取消）：" + title); return false; } // 冒烟测试：一律取消，不做修改
        var dlg = Create();
        dlg.Title = title;
        dlg.Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, LineHeight = 22 };
        dlg.PrimaryButtonText = primary;
        dlg.CloseButtonText = close;
        dlg.DefaultButton = danger ? ContentDialogButton.Close : ContentDialogButton.Primary;
        dlg.PrimaryButtonAppearance = danger ? ControlAppearance.Danger : ControlAppearance.Primary;
        return await dlg.ShowAsync() == ContentDialogResult.Primary;
    }

    public async Task AlertAsync(string title, string message)
    {
        if (Smoke.Enabled) { Smoke.Write("DIALOG", "提示：" + title); return; }
        var dlg = Create();
        dlg.Title = title;
        dlg.Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, LineHeight = 22 };
        dlg.CloseButtonText = "知道了";
        await dlg.ShowAsync();
    }

    public async Task<ContentDialogResult> ShowAsync(string title, object content, string primary, string close = "取消", string? secondary = null)
    {
        if (Smoke.Enabled) { Smoke.Write("DIALOG", "对话框（自动关闭）：" + title); return ContentDialogResult.None; }
        var dlg = Create();
        dlg.Title = title;
        dlg.Content = content;
        dlg.PrimaryButtonText = primary;
        dlg.CloseButtonText = close;
        if (secondary != null) dlg.SecondaryButtonText = secondary;
        dlg.DefaultButton = ContentDialogButton.Primary;
        dlg.PrimaryButtonAppearance = ControlAppearance.Primary;
        return await dlg.ShowAsync();
    }

    /// <summary>
    /// 修改前对比清单：逐项显示「当前 → 将改为」与风险标签，可取消勾选个别项目。
    /// 返回用户确认要应用的项目；取消返回 null。
    /// </summary>
    public async Task<List<PendingChange>?> ShowDiffAsync(string title, string intro, List<PendingChange> changes)
    {
        if (Smoke.Enabled) { Smoke.Write("DIALOG", "对比清单（自动取消）：" + title); return null; }
        if (changes.Count == 0)
        {
            await AlertAsync(title, "当前系统已经与方案一致，无需修改。");
            return new List<PendingChange>();
        }

        var root = new StackPanel { MinWidth = 560, MaxWidth = 680 };
        root.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) });

        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        AddCell(header, "项目", 1, true);
        AddCell(header, "当前 → 将改为", 2, true);
        AddCell(header, "风险", 3, true);
        root.Children.Add(header);

        var list = new StackPanel();
        foreach (var c in changes)
        {
            var row = new Border
            {
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 4),
                CornerRadius = new CornerRadius(6),
                ToolTip = c.Details,
            };
            row.SetResourceReference(Border.BackgroundProperty, "GlassCardFill");
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });

            var cb = new System.Windows.Controls.CheckBox { IsChecked = c.IsChecked, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
            cb.Checked += (_, _) => c.IsChecked = true;
            cb.Unchecked += (_, _) => c.IsChecked = false;
            g.Children.Add(cb);

            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(new TextBlock { Text = c.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var cat = new TextBlock { Text = c.CategoryTitle, FontSize = Fs.Caption };
            cat.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            name.Children.Add(cat);
            Grid.SetColumn(name, 1);
            g.Children.Add(name);

            var change = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = Fs.BodySmall };
            var from = new System.Windows.Documents.Run(c.FromLabel);
            from.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");
            change.Inlines.Add(from);
            change.Inlines.Add(new System.Windows.Documents.Run("  →  "));
            var to = new System.Windows.Documents.Run(c.ToLabel) { FontWeight = FontWeights.SemiBold };
            to.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            change.Inlines.Add(to);
            Grid.SetColumn(change, 2);
            g.Children.Add(change);

            var pill = new Pill
            {
                Text = c.Risk switch { RiskLevel.Risky => "有风险", RiskLevel.NeedRestart => "需重启", _ => "安全" },
                Tone = c.Risk switch { RiskLevel.Risky => PillTone.Critical, RiskLevel.NeedRestart => PillTone.Caution, _ => PillTone.Success },
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            Grid.SetColumn(pill, 3);
            g.Children.Add(pill);

            row.Child = g;
            list.Children.Add(row);
        }
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var tip = new TextBlock
        {
            Text = "修改前会自动把相关注册表导出备份，所有修改都可以在「操作历史」中撤销。鼠标悬停可查看具体修改内容。",
            TextWrapping = TextWrapping.Wrap, FontSize = Fs.Caption, Margin = new Thickness(0, 12, 0, 0),
        };
        tip.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        root.Children.Add(tip);

        var dlg = Create();
        dlg.Title = title;
        dlg.Content = root;
        dlg.PrimaryButtonText = $"应用所选";
        dlg.CloseButtonText = "取消";
        dlg.DefaultButton = ContentDialogButton.Primary;
        dlg.PrimaryButtonAppearance = ControlAppearance.Primary;
        dlg.DialogMaxWidth = 760;
        var result = await dlg.ShowAsync();
        return result == ContentDialogResult.Primary ? changes.Where(c => c.IsChecked).ToList() : null;
    }

    private static void AddCell(Grid g, string text, int col, bool header)
    {
        var tb = new TextBlock { Text = text, FontSize = Fs.Caption, FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        Grid.SetColumn(tb, col);
        g.Children.Add(tb);
    }
}

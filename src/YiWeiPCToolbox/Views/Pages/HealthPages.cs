using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>一键体检：评分来自实际检测结果，扣分明细逐项可见。</summary>
public sealed class HealthCheckPage : ToolPage, IHighlightable
{
    /// <summary>体检徽章：扫描中有旋转光束和波纹，结束后分数从 0 滚动到实际得分（系统关闭动画效果时直接显示）。</summary>
    private readonly ScanBadge _badge = new(156);
    private readonly TextBlock _title = Text("还没有体检", Fs.Stat, true);
    private readonly TextBlock _sub = Caption("点击「立即体检」，读取本机的真实状态并打分。");
    private readonly Wpf.Ui.Controls.Button _start, _fixAll;
    private readonly StackPanel _list = new();
    private readonly TextBlock _formula = Caption("");
    private List<HealthItem> _items = new();
    private CancellationTokenSource? _cts;
    private bool _running;

    public HealthCheckPage() : base("一键体检", Glyphs.Health, "从清理、速度、硬件、安全、体验、更新六个方面检查电脑状态，所有数据均为实时读取")
    {
        _start = new Wpf.Ui.Controls.Button { Content = "立即体检", Appearance = ControlAppearance.Primary, FontWeight = FontWeights.SemiBold, Icon = Icon(Glyphs.Play), Margin = new Thickness(0, 0, 8, 0) };
        _start.Click += async (_, _) => await RunAsync();
        _fixAll = new Wpf.Ui.Controls.Button { Content = "一键修复", Appearance = ControlAppearance.Secondary, Icon = Icon(Glyphs.Repair), IsEnabled = false };
        _fixAll.Click += async (_, _) => await FixAllAsync();
        _badge.SetScore(null, "尚未体检");

        var hero = new Border { Padding = new Thickness(32, 24, 32, 24), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 16) };
        hero.SetResourceReference(Border.BackgroundProperty, "HeroSurfaceBrush");
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(_badge);
        var right = Stack(_title, _sub, Row(_start, _fixAll));
        right.Margin = new Thickness(32, 0, 0, 0);
        right.VerticalAlignment = VerticalAlignment.Center;
        ((FrameworkElement)right.Children[2]).Margin = new Thickness(0, 16, 0, 0);
        System.Windows.Controls.Grid.SetColumn(right, 1);
        g.Children.Add(right);
        hero.Child = g;
        Add(hero);
        Add(_formula);
        Add(_list);
        _formula.Text = "评分方法：满分 100 分，按下方每一项的「扣分规则」扣分，总分 = 100 − 各项扣分之和（最低 0 分）。读不到的数据不扣分并标注「无法读取」。";
        _items = HealthCheckService.CreateItems();
        Render();
    }

    /// <summary>从首页「立即体检」跳转过来时（highlightId = "run"）自动开始体检。</summary>
    public void Highlight(string id)
    {
        if (id == "run" && !_running) _ = RunAsync();
    }

    private void Render()
    {
        _list.Children.Clear();
        foreach (var group in _items.GroupBy(i => i.Group))
        {
            _list.Children.Add(Section(group.Key));
            foreach (var i in group) _list.Children.Add(ItemRow(i));
        }
    }

    private Border ItemRow(HealthItem i)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // 逐项状态：等待（灰点）→ 检测中（转圈）→ 完成打勾 / 警告 / 失败 / 无法读取
        var mark = new StepMark(30) { VerticalAlignment = VerticalAlignment.Center };
        var lead = Row(mark, IconTile(i.Glyph));
        mark.Margin = new Thickness(0, 0, 12, 0);
        g.Children.Add(lead);

        var title = Text(i.Title, Fs.Body, true);
        var pill = new Pill { Margin = new Thickness(8, 0, 0, 0) };
        pill.SetBinding(Pill.TextProperty, new Binding(nameof(HealthItem.StatusText)) { Source = i });
        var measured = Caption("");
        measured.SetBinding(TextBlock.TextProperty, new Binding(nameof(HealthItem.Measured)) { Source = i });
        var rule = Text("扣分规则：" + i.Rule, Fs.Caption, false, "TextFillColorTertiaryBrush");
        var mid = Stack(Row(title, pill), measured, rule);
        mid.Margin = new Thickness(16, 0, 16, 0);
        System.Windows.Controls.Grid.SetColumn(mid, 1);
        g.Children.Add(mid);

        var ded = Text("", Fs.Body, true);
        ded.HorizontalAlignment = HorizontalAlignment.Right;
        ded.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Controls.Grid.SetColumn(ded, 2);
        g.Children.Add(ded);

        var fix = new Wpf.Ui.Controls.Button { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        fix.Click += async (_, _) => await FixOneAsync(i, fix);
        System.Windows.Controls.Grid.SetColumn(fix, 3);
        g.Children.Add(fix);

        void Sync()
        {
            mark.SetState(!i.IsDone ? (_running ? StepState.Running : StepState.Waiting)
                : i.Status switch { CheckStatus.Good => StepState.Done, CheckStatus.Warn => StepState.Warn, CheckStatus.Bad => StepState.Fail, CheckStatus.Locked => StepState.Done, _ => StepState.Unknown });
            pill.Tone = i.Status switch { CheckStatus.Good => PillTone.Success, CheckStatus.Warn => PillTone.Caution, CheckStatus.Bad => PillTone.Critical, _ => PillTone.Neutral };
            ded.Text = i.Status == CheckStatus.Locked ? "不扣分（锁定）" : i.DeductionText;
            fix.Content = i.FixText;
            fix.Appearance = i.CanAutoFix ? ControlAppearance.Primary : ControlAppearance.Secondary;
            fix.Visibility = string.IsNullOrEmpty(i.FixText) ? Visibility.Collapsed : Visibility.Visible;
        }
        i.PropertyChanged += (_, _) => Sync();
        Sync();
        return Card(g, padding: new Thickness(16, 12, 16, 12));
    }

    private async Task RunAsync()
    {
        if (_running) { _cts?.Cancel(); return; }
        _running = true;
        _cts = new CancellationTokenSource();
        _items = HealthCheckService.CreateItems();
        Render();
        _start.Content = "停止";
        _fixAll.IsEnabled = false;
        _title.Text = "正在体检…";
        _sub.Text = "正在读取系统状态。查询 Windows 更新可能需要 1~2 分钟（需要联网）。";
        _badge.SetProgress(0, "体检中");
        _badge.StartScan();
        foreach (var i in _items) i.PropertyChanged += (_, _) => UpdateScore(live: true);
        try
        {
            await HealthCheckService.RunAsync(_items, _cts.Token);
        }
        finally
        {
            _running = false;
            _badge.StopScan();
            if (_items.Any(i => !i.IsDone)) Render(); // 中途停止：没跑完的项目回到「等待」状态
            _start.Content = "重新体检";
            UpdateScore(live: false);
            var final = HealthCheckService.Score(_items);
            Logger.Info($"一键体检完成：{final} 分");
            // 只保存完整跑完的真实得分，首页主视觉显示「上次体检」
            if (_cts?.IsCancellationRequested != true && _items.All(i => i.IsDone))
            {
                AppSettings.Current.LastHealthScore = final;
                AppSettings.Current.LastHealthTime = DateTime.Now;
                AppSettings.Current.Save();
                Shell.RaiseBadgesChanged();
            }
        }
    }

    private void UpdateScore(bool live)
    {
        var done = _items.Count(i => i.IsDone);
        var score = HealthCheckService.Score(_items);
        var deducted = _items.Where(i => i.Deduction > 0).ToList();
        if (live && done < _items.Count)
        {
            _badge.SetProgress(done * 100.0 / Math.Max(1, _items.Count), $"已完成 {done}/{_items.Count}");
            _sub.Text = $"已完成 {done} / {_items.Count} 项…";
            return;
        }
        _badge.SetScore(score, done < _items.Count ? "体检已停止" : "体检得分");
        _title.Text = score >= 90 ? "电脑状态很好" : score >= 70 ? "有几项可以优化" : "建议尽快处理";
        _sub.Text = deducted.Count == 0
            ? $"得分 {score}：所有可读取的项目都正常。"
            : $"得分 {score} = 100 − " + string.Join(" − ", deducted.Select(d => $"{d.Deduction}（{d.Title}）"));
        _fixAll.IsEnabled = _items.Any(i => i.CanAutoFix);
    }

    private async Task FixOneAsync(HealthItem i, Wpf.Ui.Controls.Button btn)
    {
        if (i.AutoFix == null) { i.Navigate?.Invoke(); return; }
        if (!await Shell.Dialogs.ConfirmAsync("修复：" + i.Title, $"将执行：{i.FixText}\n\n当前状态：{i.Measured}\n\n注册表修改会自动备份，可在「操作历史」中撤销。", "修复")) return;
        btn.IsEnabled = false;
        var text = btn.Content;
        btn.Content = "正在修复…";
        try
        {
            var msg = await ApplyFixAsync(i);
            Shell.Toast.Success(i.Title, msg);
        }
        catch (Exception e)
        {
            // 失败：原因写在该项下面（不弹大红框）；按钮变「重试」，几秒的小提示
            ShowFixFailure(i, e);
            Shell.Toast.Show(i.Title, LockedSettings.IsLockError(e) ? LockedSettings.ShortText : "修复失败，原因已写在该项下面", InfoBarSeverity.Warning, durationMs: 4000);
        }
        finally { btn.IsEnabled = true; if (btn.Content as string == "正在修复…") btn.Content = text; }
    }

    /// <summary>执行修复：需要按真实状态显示的项（部分子项可能被系统锁定）修复后重新检测，其余直接标为已修复。</summary>
    private async Task<string> ApplyFixAsync(HealthItem i)
    {
        var msg = await i.AutoFix!();
        if (i.RecheckAfterFix)
        {
            await HealthCheckService.RecheckAsync(i);
            UpdateScore(live: false);
            SaveScoreIfComplete();
        }
        else MarkFixed(i, msg);
        return msg;
    }

    /// <summary>修复失败：系统锁定 → 「系统已锁定」状态（不扣分，给打开系统设置）；其他原因 → 保留原因，按钮变「重试」。</summary>
    private void ShowFixFailure(HealthItem i, Exception e)
    {
        if (LockedSettings.IsLockError(e))
        {
            var uri = (e as TweakBlockedException)?.SettingsUri;
            i.Measured = LockedSettings.ShortText + "。" + LockedSettings.Explain;
            i.AutoFix = null;
            i.CanAutoFix = false;
            i.Navigate = uri != null ? () => ProcessRunner.ShellOpen(uri) : null;
            i.FixText = uri != null ? "打开系统设置" : "";
            i.Deduction = 0;
            i.Status = CheckStatus.Locked;
            UpdateScore(live: false);
            SaveScoreIfComplete();
            return;
        }
        i.Measured = "修复失败：" + e.Message;
        if (!i.FixText.StartsWith("重试")) i.FixText = "重试：" + i.FixText;
    }

    private void SaveScoreIfComplete()
    {
        if (!_items.All(x => x.IsDone)) return;
        AppSettings.Current.LastHealthScore = HealthCheckService.Score(_items);
        AppSettings.Current.LastHealthTime = DateTime.Now;
        AppSettings.Current.SaveSoon();
        Shell.RaiseBadgesChanged();
    }

    /// <summary>
    /// v1.10.0「修好就消失」：修复成功的项立即变成正常（不再扣分、按钮消失），分数当场回升，首页「上次体检」得分与角标同步更新。
    /// </summary>
    private void MarkFixed(HealthItem i, string msg)
    {
        i.Measured = "已修复：" + msg;
        i.FixText = "";
        i.CanAutoFix = false;
        i.Deduction = 0;
        i.Status = CheckStatus.Good;
        UpdateScore(live: false);
        if (_items.All(x => x.IsDone))
        {
            AppSettings.Current.LastHealthScore = HealthCheckService.Score(_items);
            AppSettings.Current.LastHealthTime = DateTime.Now;
            AppSettings.Current.SaveSoon();
            Shell.RaiseBadgesChanged();
        }
    }

    private async Task FixAllAsync()
    {
        var fixable = _items.Where(i => i.CanAutoFix && i.AutoFix != null).ToList();
        if (fixable.Count == 0) return;
        var msg = "将自动修复以下项目：\n\n" + string.Join("\n", fixable.Select(f => $"• {f.Title}：{f.FixText}")) +
                  "\n\n注册表修改会自动备份，可在「操作历史」中撤销。需要你自己决定的项目（如启动项、默认浏览器）不会自动处理。";
        if (!await Shell.Dialogs.ConfirmAsync("一键修复", msg, "开始修复")) return;
        _fixAll.IsEnabled = false;
        var ok = 0;
        var failed = new List<string>();
        var n = 0;
        foreach (var f in fixable)
        {
            n++;
            _sub.Text = $"正在修复第 {n}/{fixable.Count} 项：{f.Title}…";
            try
            {
                await ApplyFixAsync(f);
                ok++;
            }
            catch (Exception e)
            {
                // 失败的项保留，写明原因（不再每项弹一个错误框打断）；系统锁定的项改为锁定状态、不扣分
                ShowFixFailure(f, e);
                failed.Add(f.Title);
            }
        }
        // v1.11.0：不再整页重新体检（重新体检会把锁定项又变回「建议处理」，让人反复点）；修好的项已当场更新
        _sub.Text = $"得分 {HealthCheckService.Score(_items)}";
        UpdateScore(live: false);
        if (failed.Count == 0) Shell.Toast.Success("一键修复", $"已修复 {ok} 项。");
        else Shell.Toast.Warning("一键修复", $"已修复 {ok} 项；{failed.Count} 项未完成，原因写在各项下面。");
    }
}

/// <summary>弹窗与广告：系统广告 / 推荐拦截、应用通知管理、默认浏览器检查。</summary>
public sealed class AdBlockPage : ToolPage
{
    private readonly StackPanel _ads = new();
    private readonly StackPanel _notifs = new();
    private readonly TextBlock _browser = Text("读取中…", Fs.Body, true);
    private readonly TextBlock _browserNote = Caption("");
    private bool _suppress;

    public AdBlockPage() : base("弹窗与广告", Glyphs.Megaphone, "关闭 Windows 自带的广告、推荐和提示，管理各应用的通知弹窗，检查默认浏览器")
    {
        Add(Info("说明", "这里只修改 Windows「设置」里本来就有的当前用户选项，不安装驱动、不注入进程。每次修改都会备份，可在「操作历史」中撤销。第三方软件自己弹出的广告窗口不在此范围内，可在下方「应用通知」中关闭其通知权限。"));
        Add(Section("系统广告与推荐"));
        Add(Card(Wrap(Btn("全部拦截", Glyphs.Hide, () => SetAllAsync(true), primary: true), Btn("全部恢复默认", Glyphs.Undo, () => SetAllAsync(false))), padding: new Thickness(16, 12, 16, 12)));
        Add(_ads);
        Add(Section("应用通知（右下角弹窗）"));
        Add(Caption("列出在本机注册过通知的应用。关闭后该应用不能再弹出系统通知（与「设置 → 系统 → 通知」中的开关相同）。"));
        Add(_notifs);
        Add(Section("默认浏览器"));
        Add(SettingRow(Glyphs.Globe, "当前默认浏览器", "", Row(Btn("打开默认应用设置", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("ms-settings:defaultapps"))), out var desc));
        desc.Inlines.Clear();
        ((StackPanel)desc.Parent).Children.Insert(1, _browser);
        ((StackPanel)desc.Parent).Children.Add(_browserNote);
    }

    protected override Task OnFirstShownAsync() { Refresh(); return Task.CompletedTask; }
    protected override Task OnReshownAsync() { Refresh(); return Task.CompletedTask; }

    private void Refresh()
    {
        _suppress = true;
        _ads.Children.Clear();
        foreach (var a in AdBlockService.Items)
        {
            var blocked = a.IsBlocked;
            var t = new ToggleSwitch { IsChecked = blocked, Content = blocked ? "已拦截" : "显示中" };
            t.Click += async (_, _) =>
            {
                if (_suppress) return;
                try
                {
                    var r = await AdBlockService.SetBlockedEachAsync(new[] { a }, t.IsChecked == true);
                    if (r.Locked.Count > 0) Shell.Toast.Info(a.Title, LockedSettings.ShortText + "，请在系统设置中手动关闭。", "打开系统设置", () => { ProcessRunner.ShellOpen(a.SettingsUri); return Task.CompletedTask; });
                    else if (r.Failed.Count > 0) Shell.Toast.Warning(a.Title, r.Failed[0].Error);
                    else Shell.Toast.Success(a.Title, t.IsChecked == true ? "已拦截，可在操作历史中撤销" : "已恢复默认");
                }
                catch (Exception e) { Shell.ShowError(a.Title, e); }
                Refresh();
            };
            // v1.11.0：被系统锁定的项（24H2 UCPD / 组策略）逐条标注，给打开系统设置的入口，不再让用户反复点开关
            if (!blocked && a.IsLocked)
            {
                var open = Btn("打开系统设置", Glyphs.OpenInNewWindow, () => { ProcessRunner.ShellOpen(a.SettingsUri); return Task.CompletedTask; }, BtnKind.Subtle);
                var retry = Btn("重试", Glyphs.Refresh, async () =>
                {
                    var r = await AdBlockService.SetBlockedEachAsync(new[] { a }, true);
                    if (r.Done.Count > 0) Shell.Toast.Success(a.Title, "已拦截");
                    else Shell.Toast.Info(a.Title, "仍被系统锁定。");
                    Refresh();
                }, BtnKind.Subtle);
                _ads.Children.Add(SettingRow(Glyphs.Lock, a.Title, LockedSettings.ShortText + "：" + a.Description, Row(open, retry)));
                continue;
            }
            _ads.Children.Add(SettingRow(Glyphs.Hide, a.Title, a.Description, t));
        }

        _notifs.Children.Clear();
        if (AdBlockService.GlobalToastEnabled() == false)
            _notifs.Children.Add(Info("系统通知已全部关闭", "「设置 → 系统 → 通知」中的总开关处于关闭状态，下面的单个开关暂时不起作用。", InfoBarSeverity.Warning));
        var list = AdBlockService.LoadNotifications();
        if (list.Count == 0) _notifs.Children.Add(Caption("没有读取到注册过通知的应用。"));
        foreach (var n in list)
        {
            var t = new ToggleSwitch { IsChecked = n.Enabled, Content = n.Enabled ? "允许" : "已关闭" };
            t.Click += async (_, _) =>
            {
                if (_suppress) return;
                try { await AdBlockService.SetNotificationAsync(n, t.IsChecked == true); }
                catch (Exception e) { Shell.ShowError(n.DisplayName, e); }
                Refresh();
            };
            _notifs.Children.Add(SettingRow(Glyphs.Ringer, n.DisplayName, n.Key, t));
        }

        var b = AdBlockService.ReadDefaultBrowser();
        _browser.Text = b.Name;
        _browserNote.Text = (b.ProgId.Length > 0 ? $"关联标识：{b.ProgId}。" : "") + b.Note;
        _suppress = false;
    }

    private async Task SetAllAsync(bool block)
    {
        var items = AdBlockService.Items.Where(a => a.IsBlocked != block).ToList();
        if (items.Count == 0) { Shell.Toast.Info("弹窗与广告", "当前已经是这个状态了。"); return; }
        if (!await Shell.Dialogs.ConfirmAsync(block ? "全部拦截" : "全部恢复默认",
                (block ? "将关闭以下项目：\n" : "将恢复以下项目为 Windows 默认（显示）：\n") + string.Join("\n", items.Select(i => "• " + i.Title)), "确定")) return;
        var r = await AdBlockService.SetBlockedEachAsync(items, block);
        var msg = $"已处理 {r.Done.Count} 项，可在操作历史中撤销。";
        if (r.Locked.Count > 0) msg += $"{r.Locked.Count} 项{LockedSettings.ShortText}（已标注）。";
        if (r.Failed.Count > 0) msg += $"{r.Failed.Count} 项失败：{r.Failed[0].Error}";
        if (r.Locked.Count + r.Failed.Count == 0) Shell.Toast.Success("弹窗与广告", msg);
        else Shell.Toast.Info("弹窗与广告", msg);
        Refresh();
    }
}

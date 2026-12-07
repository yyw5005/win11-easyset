using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using static YiWeiPCToolbox.Views.UiKit;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>v1.3：电池健康（powercfg /batteryreport）。</summary>
public sealed class BatteryPage : ToolPage
{
    private readonly ContentControl _host = Host(Skeleton.CardList(3, 96));
    private string? _html;

    public BatteryPage() : base("电池健康", Glyphs.Battery, "读取 Windows 自带的电池报告：设计容量、当前满充容量、健康度、循环次数和容量变化记录",
        Row(Btn("重新读取", Glyphs.Refresh, () => { }), Btn("打开完整报告", Glyphs.OpenInNewWindow, () => { })))
    {
        if (Header.Content is StackPanel row)
        {
            ((Wpf.Ui.Controls.Button)row.Children[0]).Click += async (_, _) => await LoadAsync();
            ((Wpf.Ui.Controls.Button)row.Children[1]).Click += (_, _) =>
            {
                if (_html != null && File.Exists(_html)) ProcessRunner.ShellOpen(_html);
                else Shell.Toast.Info("电池报告", "完整报告还在生成，请稍后再点一次。");
            };
        }
        Add(_host);
    }

    protected override Task OnFirstShownAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        _host.Content = Skeleton.CardList(3, 96);
        try
        {
            var report = await BatteryService.ReadAsync();
            if (report == null)
            {
                _host.Content = new EmptyState { Glyph = Glyphs.Battery, Title = "这台电脑没有电池", Description = "台式机或未接电池的笔记本不会有电池报告。" };
                return;
            }
            _html = report.HtmlPath;
            var panel = new StackPanel();
            foreach (var b in report.Batteries)
            {
                var health = b.HealthPercent;
                var stats = Cols(4,
                    StatCard("健康度", health is { } h ? $"{h:0}%" : "无法读取", health is { } h2 ? (h2 >= 80 ? "状态良好" : h2 >= 60 ? "有一定损耗" : "损耗较大，建议考虑更换") : "电池没有报告容量"),
                    StatCard("设计容量", b.DesignMWh > 0 ? $"{b.DesignMWh:N0} mWh" : "无法读取", "出厂时的容量"),
                    StatCard("当前满充容量", b.FullMWh > 0 ? $"{b.FullMWh:N0} mWh" : "无法读取", "现在充满能存的电量"),
                    StatCard("循环次数", b.Cycles is { } c ? c.ToString() : "不支持", b.Cycles == null ? "这块电池没有报告循环次数" : "完整充放电的次数"));
                panel.Children.Add(Section(string.IsNullOrWhiteSpace(b.Name) ? "电池" : b.Name));
                panel.Children.Add(Caption($"制造商：{(b.Manufacturer.Length > 0 ? b.Manufacturer : "无法读取")} · 类型：{(b.Chemistry.Length > 0 ? b.Chemistry : "无法读取")}"));
                panel.Children.Add(new Border { Height = 8 });
                panel.Children.Add(stats);
                if (health is { } hv) panel.Children.Add(Card(Stack(Caption("满充容量 / 设计容量"), UsageBar(Math.Min(100, hv), hv < 60, 8)), padding: new Thickness(16, 12, 16, 12)));
            }

            panel.Children.Add(Section("容量变化记录"));
            if (report.History.Count == 0)
                panel.Children.Add(Card(Caption("系统还没有记录容量变化（新电脑或刚重装系统时常见）。"), padding: new Thickness(16, 12, 16, 12)));
            else
            {
                var list = new StackPanel();
                foreach (var p in report.History.AsEnumerable().Reverse().Take(12))
                {
                    var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
                    g.Children.Add(Caption(p.Start.ToString("yyyy-MM-dd"), false));
                    var bar = UsageBar(p.FullMWh * 100.0 / p.DesignMWh, p.FullMWh * 100.0 / p.DesignMWh < 60, 6);
                    bar.Margin = new Thickness(0, 0, 16, 0);
                    bar.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(bar, 1);
                    g.Children.Add(bar);
                    var t = Text($"{p.FullMWh:N0} mWh（{p.FullMWh * 100.0 / p.DesignMWh:0}%）", Fs.BodySmall, wrap: false);
                    Grid.SetColumn(t, 2);
                    g.Children.Add(t);
                    list.Children.Add(g);
                }
                panel.Children.Add(Card(list, padding: new Thickness(16, 12, 16, 12)));
                panel.Children.Add(Caption("最近 12 条，按时间倒序。数据来自 powercfg /batteryreport。"));
            }
            _host.Content = panel;
            FadeIn(panel);
        }
        catch (Exception e)
        {
            _host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "读取电池报告失败", Description = e.Message + "\n可以点右上角「重新读取」再试一次。" };
        }
    }

    private static Border StatCard(string caption, string value, string sub)
    {
        var v = Text(value, Fs.Title, true, wrap: false);
        v.ToolTip = value;
        return Card(Stack(Caption(caption, false), v, Caption(sub)), new Thickness(4), new Thickness(16, 12, 16, 12));
    }
}

/// <summary>v1.3：蓝屏与异常关机记录（系统日志）。</summary>
public sealed class CrashLogPage : ToolPage
{
    private readonly ContentControl _host = Host(Skeleton.CardList(4, 56));

    public CrashLogPage() : base("蓝屏与异常关机", Glyphs.Warning, "从 Windows 系统日志读取蓝屏、异常重启和意外关机的真实记录，帮助判断电脑是否稳定",
        Btn("刷新", Glyphs.Refresh, () => { }))
    {
        if (Header.Content is Wpf.Ui.Controls.Button b) b.Click += async (_, _) => await LoadAsync();
        Add(_host);
    }

    protected override Task OnFirstShownAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        _host.Content = Skeleton.CardList(4, 56);
        try
        {
            var events = await CrashLogService.ReadEventsAsync();
            var dumps = await Task.Run(CrashLogService.ReadDumps);
            var panel = new StackPanel();
            var days30 = events.Where(e => e.Time > DateTime.Now.AddDays(-30)).ToList();
            panel.Children.Add(Cols(3,
                Card(Stack(Caption("近 30 天蓝屏"), Text(days30.Count(e => e.EventId == 1001).ToString(), Fs.Stat, true)), new Thickness(4), new Thickness(16, 12, 16, 12)),
                Card(Stack(Caption("近 30 天异常重启 / 意外关机"), Text(days30.Count(e => e.EventId != 1001).ToString(), Fs.Stat, true)), new Thickness(4), new Thickness(16, 12, 16, 12)),
                Card(Stack(Caption("蓝屏转储文件"), Text(dumps.Count.ToString(), Fs.Stat, true)), new Thickness(4), new Thickness(16, 12, 16, 12))));

            panel.Children.Add(Section("事件记录"));
            if (events.Count == 0)
                panel.Children.Add(new EmptyState { Glyph = Glyphs.Completed, Title = "没有找到蓝屏或异常关机记录", Description = "系统日志里没有相关事件（日志可能已被清理或覆盖）。" });
            foreach (var e in events.Take(100))
            {
                var tone = e.EventId == 1001 ? PillTone.Critical : PillTone.Caution;
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.Children.Add(Text(e.Time == DateTime.MinValue ? "时间未知" : e.Time.ToString("yyyy-MM-dd HH:mm"), Fs.BodySmall, wrap: false));
                var pill = MakePill(e.Kind, tone);
                pill.Margin = new Thickness(0, 0, 12, 0);
                Grid.SetColumn(pill, 1);
                g.Children.Add(pill);
                var d = Caption(e.Detail + $"（事件 ID {e.EventId}）", false);
                d.ToolTip = e.Detail;
                d.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(d, 2);
                g.Children.Add(d);
                panel.Children.Add(Card(g, new Thickness(0, 0, 0, 8), new Thickness(16, 12, 16, 12)));
            }

            panel.Children.Add(Section("蓝屏转储文件（C:\\Windows\\Minidump）"));
            if (dumps.Count == 0)
                panel.Children.Add(Card(Caption("没有转储文件。"), padding: new Thickness(16, 12, 16, 12)));
            else
            {
                foreach (var dmp in dumps.Take(30))
                    panel.Children.Add(SettingRow(Glyphs.Code, Path.GetFileName(dmp.Path), $"{dmp.Time:yyyy-MM-dd HH:mm} · {Bytes(dmp.Size)}",
                        Btn("定位", Glyphs.FolderOpen, () => ProcessRunner.ShellOpen("explorer.exe", "/select," + ProcessRunner.QuoteArg(dmp.Path)))));
                panel.Children.Add(Caption("转储文件需要用微软的 WinDbg 等调试工具分析，本工具只列出，不上传、不分析。"));
            }
            panel.Children.Add(Caption("说明：事件 41 表示系统没有正常关机就重新启动，常见原因是断电、死机后长按电源键；如果频繁出现蓝屏，建议先更新驱动、检查内存与硬盘健康。"));
            _host.Content = panel;
            FadeIn(panel);
        }
        catch (Exception e)
        {
            _host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "读取系统日志失败", Description = e.Message + "\n读取系统日志需要管理员权限。" };
        }
    }
}

/// <summary>v1.3：空文件夹清理。</summary>
public sealed class EmptyFoldersPage : ToolPage
{
    private readonly TextBox _path = new() { MinWidth = 320, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ContentControl _host = Host();
    private readonly TextBlock _status = Caption("");
    private readonly List<(string Path, CheckBox Box)> _rows = new();
    private CancellationTokenSource? _cts;
    private readonly Button _delete;

    /// <summary>v1.11.0：没有结果或没有勾选时「删除所选」不可点。</summary>
    private void UpdateDeleteState() => _delete.IsEnabled = _rows.Any(r => r.Box.IsChecked == true);

    public EmptyFoldersPage() : base("空文件夹清理", Glyphs.Folder, "找出不含任何文件的空文件夹，确认后移入回收站（可以从回收站还原）")
    {
        _path.Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        System.Windows.Automation.AutomationProperties.SetName(_path, "要扫描的文件夹");
        _delete = Btn("删除所选", Glyphs.Delete, DeleteAsync, danger: true);
        _delete.IsEnabled = false;
        Add(Card(Wrap(_path,
            Btn("选择文件夹…", Glyphs.FolderOpen, Pick),
            Btn("开始扫描", Glyphs.Search, ScanAsync, primary: true),
            Btn("停止", Glyphs.Stop, () => _cts?.Cancel()),
            _delete), padding: new Thickness(16, 12, 16, 12)));
        Add(_status);
        Add(_host);
        _host.Content = new EmptyState { Glyph = Glyphs.Folder, Title = "选择文件夹后点「开始扫描」", Description = "会自动跳过 Windows、Program Files、ProgramData 等系统目录，以及链接文件夹和带系统属性的文件夹。" };
    }

    private void Pick()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "选择要扫描的文件夹" };
        if (dlg.ShowDialog() == true) _path.Text = dlg.FolderName;
    }

    private async Task ScanAsync()
    {
        var root = _path.Text.Trim();
        if (!Directory.Exists(root)) { Shell.Toast.Warning("空文件夹清理", "文件夹不存在，请重新选择。"); return; }
        if (EmptyFolderService.IsProtected(root)) { Shell.Toast.Warning("空文件夹清理", "为安全起见，不扫描磁盘根目录和系统目录。"); return; }
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        _host.Content = Skeleton.CardList(4, 44);
        _rows.Clear();
        UpdateDeleteState();
        try
        {
            var list = await EmptyFolderService.FindAsync(root, new Progress<int>(n => _status.Text = $"已扫描 {n} 个文件夹…"), _cts.Token);
            _status.Text = $"「{root}」中找到 {list.Count} 个空文件夹（只列出最外层，删除时里面的空文件夹会一起删除）。";
            if (list.Count == 0) { _host.Content = new EmptyState { Glyph = Glyphs.Completed, Title = "没有空文件夹" }; return; }
            var panel = new StackPanel();
            var all = new CheckBox { Content = "全选", IsChecked = true, Margin = new Thickness(4, 0, 0, 8) };
            all.Click += (_, _) => { foreach (var r in _rows) r.Box.IsChecked = all.IsChecked; UpdateDeleteState(); };
            panel.Children.Add(all);
            foreach (var p in list.Take(2000))
            {
                var box = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
                box.Checked += (_, _) => UpdateDeleteState();
                box.Unchecked += (_, _) => UpdateDeleteState();
                var name = Text(p, Fs.BodySmall, wrap: false);
                name.ToolTip = p;
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.Children.Add(box);
                name.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(name, 1);
                g.Children.Add(name);
                _rows.Add((p, box));
                panel.Children.Add(Card(g, new Thickness(0, 0, 0, 4), new Thickness(12, 8, 12, 8)));
            }
            if (list.Count > 2000) panel.Children.Add(Caption($"只显示前 2000 个（共 {list.Count} 个）。"));
            _host.Content = panel;
            UpdateDeleteState();
        }
        catch (OperationCanceledException) { _status.Text = "已停止扫描。"; _host.Content = new EmptyState { Glyph = Glyphs.Stop, Title = "已停止", Description = "可以重新点「开始扫描」。" }; }
        catch (Exception e) { _host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "扫描失败", Description = e.Message }; }
    }

    private async Task DeleteAsync()
    {
        var chosen = _rows.Where(r => r.Box.IsChecked == true).Select(r => r.Path).ToList();
        if (chosen.Count == 0) { Shell.Toast.Info("空文件夹清理", "没有勾选任何文件夹。"); return; }
        if (!await Shell.Dialogs.ConfirmAsync("删除空文件夹", $"将把 {chosen.Count} 个空文件夹移入回收站。\n删除前会再次确认文件夹仍然是空的。", "移入回收站", danger: true)) return;
        // 删除前再检查一次，避免扫描后有新文件写入
        var still = await Task.Run(() => chosen.Where(p => Directory.Exists(p) && !Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Any()).ToList());
        await Task.Run(() => DiskToolsService.Recycle(still));
        var done = still.Count(p => !Directory.Exists(p));
        Shell.Toast.Success("空文件夹清理", $"已移入回收站 {done} 个" + (chosen.Count - done > 0 ? $"，{chosen.Count - done} 个已不为空或被占用，已跳过。" : "。"));
        Logger.Info($"空文件夹清理：移入回收站 {done} 个");
        await ScanAsync();
        // 按钮点击结束时会被统一恢复为可用，所以在它之后再按勾选情况设置一次
        _ = Dispatcher.BeginInvoke(new Action(UpdateDeleteState), System.Windows.Threading.DispatcherPriority.Background);
    }
}

/// <summary>v1.3：睡眠与唤醒诊断。</summary>
public sealed class SleepDiagPage : ToolPage
{
    private readonly ContentControl _host = Host(Skeleton.CardList(4, 80));

    public SleepDiagPage() : base("睡眠与唤醒", Glyphs.Clock, "查看什么在阻止电脑睡眠、上次是被什么唤醒的、哪些设备可以唤醒电脑（数据来自系统自带的 powercfg）",
        Btn("刷新", Glyphs.Refresh, () => { }))
    {
        if (Header.Content is Wpf.Ui.Controls.Button b) b.Click += async (_, _) => await LoadAsync();
        Add(_host);
    }

    protected override Task OnFirstShownAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        _host.Content = Skeleton.CardList(4, 80);
        try
        {
            var sections = await SleepDiagService.ReadAsync();
            var panel = new StackPanel();
            foreach (var s in sections)
            {
                panel.Children.Add(Section(s.Title));
                var body = new StackPanel();
                body.Children.Add(Caption(s.Hint));
                var mono = new TextBlock
                {
                    Text = s.Lines.Count == 0 ? "（没有输出）" : string.Join("\n", s.Lines),
                    FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"), FontSize = Fs.Caption,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
                };
                mono.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                body.Children.Add(mono);
                panel.Children.Add(Card(body, padding: new Thickness(16, 12, 16, 12)));
            }
            panel.Children.Add(Row(
                Btn("打开电源选项", Glyphs.PowerButton, () => ProcessRunner.ShellOpen("control.exe", "powercfg.cpl")),
                Btn("打开设备管理器", Glyphs.Devices, () => ProcessRunner.ShellOpen("devmgmt.msc"))));
            _host.Content = panel;
            FadeIn(panel);
        }
        catch (Exception e)
        {
            _host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "读取失败", Description = e.Message };
        }
    }
}

/// <summary>v1.3：屏幕坏点检测 + 键盘按键检测。</summary>
public sealed class DeviceTestPage : ToolPage
{
    private static readonly string[][] KeyRows =
    {
        new[] { "Esc", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12" },
        new[] { "`", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "Back" },
        new[] { "Tab", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "\\" },
        new[] { "Caps", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "Enter" },
        new[] { "LShift", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "RShift" },
        new[] { "LCtrl", "LWin", "LAlt", "Space", "RAlt", "RCtrl", "←", "↑", "↓", "→" },
    };

    private readonly Dictionary<string, Border> _keys = new();
    private readonly Border _pad;
    private readonly TextBlock _last = Caption("点一下下面的键盘区域，然后按键测试。");
    private readonly TextBlock _count = Caption("");
    private readonly HashSet<string> _tested = new();
    private readonly StackPanel _progress = new() { Margin = new Thickness(0, 8, 0, 0) };

    public DeviceTestPage() : base("屏幕与键盘检测", Glyphs.Display, "全屏纯色检查屏幕坏点、漏光；按键检测确认每个键都能正常响应")
    {
        Add(Section("屏幕坏点检测"));
        Add(SettingRow(Glyphs.Display, "全屏纯色检测", "依次显示黑、白、红、绿、蓝、灰全屏画面，仔细看有没有常亮或不亮的点。点击鼠标或按 → 键切换颜色，按 Esc 退出。",
            Btn("开始检测", Glyphs.Play, () => new ScreenTestWindow().ShowDialog(), primary: true)));

        Add(Section("键盘按键检测"));
        var board = new StackPanel();
        foreach (var row in KeyRows)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var k in row)
            {
                var label = k switch { "LShift" or "RShift" => "Shift", "LCtrl" or "RCtrl" => "Ctrl", "LAlt" or "RAlt" => "Alt", "LWin" => "Win", "Back" => "退格", "Caps" => "大写", "Space" => "空格", _ => k };
                var t = new TextBlock { Text = label, FontSize = Fs.Caption, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                var key = new Border
                {
                    Width = k == "Space" ? 220 : k is "Back" or "Enter" or "LShift" or "RShift" or "Caps" or "Tab" ? 72 : 44,
                    Height = 36, Margin = new Thickness(0, 0, 6, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = t,
                };
                key.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
                key.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
                _keys[k] = key;
                wrap.Children.Add(key);
            }
            board.Children.Add(wrap);
        }
        _pad = Card(Stack(_last, _count, _progress, new Border { Height = 12 }, board), padding: new Thickness(16, 12, 16, 12));
        _pad.Focusable = true;
        _pad.SetResourceReference(FocusVisualStyleProperty, "BrandFocusVisual");
        System.Windows.Automation.AutomationProperties.SetName(_pad, "键盘检测区域");
        _pad.MouseLeftButtonDown += (_, _) => { _pad.Focus(); _last.Text = "现在可以按键了（检测区域已获得焦点）。"; };
        _pad.PreviewKeyDown += OnKey;
        _pad.PreviewKeyUp += (_, e) => { if (_keys.TryGetValue(KeyName(e), out var b)) b.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush"); e.Handled = true; };
        Add(_pad);
        Add(Row(Btn("重置", Glyphs.Refresh, () =>
        {
            _tested.Clear();
            foreach (var b in _keys.Values) { b.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush"); if (b.Child is TextBlock t) t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush"); }
            _count.Text = "";
            _progress.Children.Clear();
        })));
        Add(Caption("说明：Win 键、Fn 键以及部分笔记本专用键会被系统或键盘固件拦截，按下后不显示属于正常现象。"));
    }

    private static string KeyName(KeyEventArgs e)
    {
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        return k switch
        {
            Key.Escape => "Esc", Key.Back => "Back", Key.Tab => "Tab", Key.CapsLock => "Caps", Key.Enter => "Enter", Key.Space => "Space",
            Key.LeftShift => "LShift", Key.RightShift => "RShift", Key.LeftCtrl => "LCtrl", Key.RightCtrl => "RCtrl",
            Key.LeftAlt => "LAlt", Key.RightAlt => "RAlt", Key.LWin => "LWin",
            Key.Left => "←", Key.Up => "↑", Key.Down => "↓", Key.Right => "→",
            Key.OemTilde => "`", Key.OemMinus => "-", Key.OemPlus => "=", Key.OemOpenBrackets => "[", Key.Oem6 => "]", Key.Oem5 => "\\",
            Key.Oem1 => ";", Key.OemQuotes => "'", Key.OemComma => ",", Key.OemPeriod => ".", Key.OemQuestion => "/",
            >= Key.D0 and <= Key.D9 => ((int)(k - Key.D0)).ToString(),
            >= Key.A and <= Key.Z => k.ToString(),
            >= Key.F1 and <= Key.F12 => k.ToString(),
            _ => k.ToString(),
        };
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var n = KeyName(e);
        _last.Text = $"刚刚按下：{n}（系统键码 {(e.Key == Key.System ? e.SystemKey : e.Key)}）";
        if (_keys.TryGetValue(n, out var b))
        {
            b.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
            if (b.Child is TextBlock t) t.SetResourceReference(TextBlock.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
            if (_tested.Add(n)) Motion.Pop(b); // 第一次按到这个键时弹一下（系统关闭动画效果时不播放）
            _count.Text = $"已测试 {_tested.Count} / {_keys.Count} 个键";
            _progress.Children.Clear();
            _progress.Children.Add(UsageBar(_tested.Count * 100.0 / _keys.Count));
        }
        e.Handled = true; // 检测时不让按键触发程序里的其他操作
    }
}

/// <summary>全屏纯色窗口（屏幕坏点检测）。</summary>
public sealed class ScreenTestWindow : Window
{
    private static readonly (Color Color, string Name)[] Colors =
    {
        (System.Windows.Media.Colors.Black, "黑色"), (System.Windows.Media.Colors.White, "白色"), (Color.FromRgb(255, 0, 0), "红色"),
        (Color.FromRgb(0, 255, 0), "绿色"), (Color.FromRgb(0, 0, 255), "蓝色"), (Color.FromRgb(128, 128, 128), "灰色"),
    };
    private int _i;
    private readonly TextBlock _hint = new() { FontSize = Fs.Subtitle, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 48) };

    public ScreenTestWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
        Topmost = true;
        Cursor = Cursors.None;
        Title = "屏幕坏点检测";
        Content = new Grid { Children = { _hint } };
        Apply();
        MouseLeftButtonUp += (_, _) => Next(1);
        MouseRightButtonUp += (_, _) => Next(-1);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key is Key.Right or Key.Space or Key.Enter or Key.Down) Next(1);
            else if (e.Key is Key.Left or Key.Up) Next(-1);
        };
        // 提示 2.5 秒后隐藏，避免文字挡住要检查的区域
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) => { timer.Stop(); _hint.Visibility = Visibility.Collapsed; };
        timer.Start();
    }

    private void Next(int d)
    {
        _i += d;
        if (_i >= Colors.Length) { Close(); return; }
        if (_i < 0) _i = 0;
        Apply();
    }

    private void Apply()
    {
        var (c, name) = Colors[_i];
        Background = new SolidColorBrush(c);
        _hint.Text = $"{name}（{_i + 1}/{Colors.Length}）· 点击或按 → 下一个，按 Esc 退出";
        _hint.Foreground = c.R + c.G + c.B > 382 ? Brushes.Black : Brushes.White;
    }
}

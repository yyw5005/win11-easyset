using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Tweaks;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>v1.5 新页面共用的「主视觉」卡片：左边一个图形，右边标题、说明和按钮。</summary>
internal static class HeroKit
{
    public static Border Hero(FrameworkElement visual, params UIElement[] right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        visual.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(visual);
        var r = Stack(right);
        r.Margin = new Thickness(24, 0, 0, 0);
        r.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(r, 1);
        g.Children.Add(r);
        var card = Card(g, padding: new Thickness(24, 16, 24, 16));
        card.SetResourceReference(Border.BackgroundProperty, "HeroSurfaceBrush");
        return card;
    }

    public static WrapPanel Buttons(params UIElement[] b)
    {
        var w = Wrap(b);
        w.Margin = new Thickness(0, 12, 0, 0);
        return w;
    }
}

// ═════════════════════════════ 开机时间分析 ═════════════════════════════

/// <summary>开机时间分析：读取系统「诊断-性能」日志，显示最近每次开机用时和拖慢开机的程序、驱动、服务。</summary>
public sealed class BootTimePage : ToolPage
{
    private readonly ScanBadge _badge = new(150);
    private readonly TextBlock _title = Text("读取中…", Fs.Title, true);
    private readonly TextBlock _sub = Caption("数据来自 Windows 自带的「诊断-性能」日志，每次开机由系统自动记录。");
    private readonly Sparkline _spark = new() { Height = 56, Maximum = 0, StrokeColor = Palette.Brand, Margin = new Thickness(0, 4, 0, 4) };
    private readonly StackPanel _boots = new();
    private readonly StackPanel _slow = new();
    private Border _sparkCard = null!;

    public BootTimePage() : base("开机时间分析", Glyphs.Clock, "看看每次开机用了多久，找出拖慢开机的程序、驱动和服务")
    {
        _badge.SetScore(null, "开机用时");
        Add(HeroKit.Hero(_badge, _title, _sub, HeroKit.Buttons(
            Btn("刷新", Glyphs.Refresh, LoadAsync, primary: true),
            Btn("管理启动项", Glyphs.Go, () => Shell.Navigate(typeof(StartupPage))),
            Btn("服务优化", Glyphs.Settings, () => Shell.Navigate(typeof(ServicesPage))))));
        Add(Section("最近的开机记录"));
        _sparkCard = Card(_spark, new Thickness(0, 0, 0, 8));
        Add(_sparkCard);
        Add(_boots);
        Add(Section("拖慢开机的项目（系统记录）"));
        Add(_slow);
    }

    protected override Task OnFirstShownAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        _boots.Children.Clear();
        _slow.Children.Clear();
        _badge.StartScan();
        try
        {
            var (boots, err) = await Task.Run(() => BootAnalysisService.ReadBoots(20));
            if (err != null || boots.Count == 0)
            {
                _title.Text = "无法读取";
                _sub.Text = err ?? "系统没有记录开机用时（可能日志被清空或刚装好系统）。";
                _badge.SetScore(null, "无法读取");
                // v1.11.0：没有记录时不留一个空白曲线卡片（冒烟截图）
                _sparkCard.Visibility = Visibility.Collapsed;
                _boots.Children.Add(Caption("无法读取：" + (err ?? "系统没有开机用时记录。")));
            }
            else
            {
                var last = boots[0];
                var sec = last.BootMs / 1000.0;
                _title.Text = $"最近一次开机用时 {sec:0.0} 秒";
                var avg = boots.Average(b => b.BootMs) / 1000.0;
                _sub.Text = $"{last.Time:yyyy-MM-dd HH:mm} 那次开机；最近 {boots.Count} 次平均 {avg:0.0} 秒。" +
                            "「开机用时」从按下电源到桌面可用，包含登录后后台加载；系统更新后的首次开机通常会更慢。";
                // 评分只用于直观展示：30 秒内 100 分，每多 1 秒扣 1 分，最低 0 分（规则公开）
                _badge.SetScore(Math.Clamp(100 - (int)Math.Max(0, sec - 30), 0, 100), "开机得分");
                _sparkCard.Visibility = Visibility.Visible;
                _spark.Values = boots.AsEnumerable().Reverse().Select(b => b.BootMs / 1000.0).ToList();
                _spark.Refresh();
                var i = 0;
                foreach (var b in boots.Take(10))
                {
                    var s = b.BootMs / 1000.0;
                    var tone = s <= 30 ? PillTone.Success : s <= 60 ? PillTone.Caution : PillTone.Critical;
                    var row = SettingRow(Glyphs.Clock, $"{b.Time:yyyy-MM-dd HH:mm}",
                        $"系统启动 {b.MainPathMs / 1000.0:0.0} 秒 · 登录后加载 {b.PostBootMs / 1000.0:0.0} 秒", MakePill($"{s:0.0} 秒", tone));
                    _boots.Children.Add(row);
                    Motion.Rise(row, i++ * 40);
                }
            }

            var (items, err2) = await Task.Run(() => BootAnalysisService.ReadDegradations(30));
            if (err2 != null) _slow.Children.Add(Caption(err2));
            else if (items.Count == 0) _slow.Children.Add(Caption("系统没有记录拖慢开机的项目，开机状况良好。"));
            else
            {
                var j = 0;
                foreach (var g in items.GroupBy(x => (x.Kind, x.Name)).OrderByDescending(g => g.Max(x => x.DegradeMs)).Take(15))
                {
                    var worst = g.MaxBy(x => x.DegradeMs)!;
                    var row = SettingRow(Glyphs.Warning, worst.Name,
                        $"类型：{worst.Kind} · 记录 {g.Count()} 次 · 最近 {g.Max(x => x.Time):MM-dd HH:mm} · 本身耗时 {worst.TotalMs / 1000.0:0.0} 秒",
                        MakePill($"多用 {worst.DegradeMs / 1000.0:0.0} 秒", worst.DegradeMs > 5000 ? PillTone.Critical : PillTone.Caution));
                    _slow.Children.Add(row);
                    Motion.Rise(row, j++ * 40);
                }
                _slow.Children.Add(Caption("「多用」是系统判定该项目比正常情况多花的时间。程序类可在「启动项管理」里禁止开机启动；驱动类建议更新驱动。"));
            }
        }
        finally { _badge.StopScan(); }
    }
}

// ═════════════════════════════ 断网诊断 ═════════════════════════════

/// <summary>断网分步诊断：按链路逐项实际检测（网卡 → 连接 → IP → 网关 → DNS → 网页 → 代理），每步打勾或给出对应修复。</summary>
public sealed class NetDiagPage : ToolPage
{
    private static readonly string[] StepNames = { "网卡", "连接", "IP 地址", "路由器（网关）", "DNS 域名解析", "访问网页", "代理设置" };
    private readonly List<(StepMark Mark, TextBlock Label)> _chain = new();
    private readonly StackPanel _detail = new();
    private readonly TextBlock _title = Text("还没有诊断", Fs.Title, true);
    private readonly TextBlock _sub = Caption("从网卡到网页一步步检查，哪一步不通就停在哪一步，并给出对应的修复方法。");
    private bool _running;

    public NetDiagPage() : base("断网诊断", Glyphs.Network, "上不了网？一步步找出是哪里断了，再对症修复")
    {
        var chain = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        for (var i = 0; i < StepNames.Length; i++)
        {
            var mark = new StepMark(30) { HorizontalAlignment = HorizontalAlignment.Center };
            var label = Caption(StepNames[i], false);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 8, 0, 0);
            var cell = Stack(mark, label);
            cell.Width = 92;
            chain.Children.Add(cell);
            if (i < StepNames.Length - 1)
            {
                var line = new Border { Width = 18, Height = 2, Margin = new Thickness(0, 16, 0, 0), VerticalAlignment = VerticalAlignment.Top, Background = Palette.Brush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)) };
                chain.Children.Add(line);
            }
            _chain.Add((mark, label));
        }
        Add(HeroKit.Hero(new Border { Width = 0 }, _title, _sub, HeroKit.Buttons(
            Btn("开始诊断", Glyphs.Play, RunAsync, primary: true),
            Btn("网络一键修复", Glyphs.Repair, async () =>
            {
                if (!await Shell.Dialogs.ConfirmAsync("网络一键修复", "将重置 Winsock、TCP/IP 协议栈并刷新 DNS 缓存，完成后需要重启电脑。继续吗？", "修复")) return;
                try { Shell.Toast.Success("网络一键修复", await QuickToolsService.RepairNetworkAsync(null)); }
                catch (Exception e) { Shell.ShowError("网络一键修复", e); }
            }))));
        Add(Card(chain, new Thickness(0, 8, 0, 8), new Thickness(16, 16, 16, 12)));
        Add(_detail);
    }

    private async Task RunAsync()
    {
        if (_running) return;
        _running = true;
        _detail.Children.Clear();
        foreach (var c in _chain) c.Mark.SetState(StepState.Waiting);
        _title.Text = "正在诊断…";
        _sub.Text = "每一步都是实际测量，最多需要二三十秒。";
        var idx = 0;
        var failed = false;
        var warn = 0;
        try
        {
            if (_chain.Count > 0) _chain[0].Mark.SetState(StepState.Running);
            await foreach (var step in SystemExtras.DiagnoseNetworkAsync())
            {
                var k = Array.IndexOf(StepNames, step.Title);
                if (k < 0) k = Math.Min(idx, _chain.Count - 1);
                for (var m = idx; m < k; m++) _chain[m].Mark.SetState(StepState.Unknown);
                _chain[k].Mark.SetState(step.State);
                idx = k + 1;
                if (idx < _chain.Count && step.State != StepState.Fail) _chain[idx].Mark.SetState(StepState.Running);
                if (step.State == StepState.Fail) failed = true;
                if (step.State == StepState.Warn) warn++;
                FrameworkElement? right = null;
                if (step.FixLabel != null && step.Fix != null)
                {
                    var fix = step.Fix;
                    right = Btn(step.FixLabel, Glyphs.Repair, async () =>
                    {
                        try { var msg = await fix(); if (!string.IsNullOrEmpty(msg)) Shell.Toast.Success(step.Title, msg); }
                        catch (Exception e) { Shell.ShowError(step.Title, e); }
                    }, primary: step.State == StepState.Fail);
                }
                var row = SettingRow(step.State switch { StepState.Done => Glyphs.Completed, StepState.Fail => Glyphs.Error, StepState.Warn => Glyphs.Warning, _ => Glyphs.Info },
                    step.Title, step.Detail, right);
                _detail.Children.Add(row);
                Motion.Rise(row);
            }
            for (var m = idx; m < _chain.Count; m++) _chain[m].Mark.SetState(failed ? StepState.Waiting : StepState.Unknown);
            _title.Text = failed ? "找到断点了" : warn > 0 ? "网络能用，有需要注意的地方" : "网络一切正常";
            _sub.Text = failed ? "按红色那一步旁边的按钮修复；修不好可以试试「网络一键修复」后重启。" : "所有检测项都通过了。";
        }
        catch (Exception e) { Shell.ShowError("断网诊断", e); _title.Text = "诊断出错"; }
        finally { _running = false; }
    }
}

// ═════════════════════════════ 文件解锁 ═════════════════════════════

/// <summary>文件解锁：找出正在占用文件或文件夹的程序（Windows 重新启动管理器，只读），由你决定是否结束该程序。</summary>
public sealed class FileUnlockPage : ToolPage
{
    private readonly TextBlock _path = Text("还没有选择文件", Fs.Subtitle, true);
    private readonly TextBlock _sub = Caption("删不掉、改不了名、移不走？选中它，看看是哪个程序在用。");
    private readonly StackPanel _list = new();
    private string? _target;

    public FileUnlockPage() : base("文件解锁", Glyphs.Lock, "找出占用文件的程序，关掉它就能删除、改名或移动")
    {
        var tile = IconTile(Glyphs.Lock, 72);
        Add(HeroKit.Hero(tile, _path, _sub, HeroKit.Buttons(
            Btn("选择文件", Glyphs.Search, async () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = "选择被占用的文件", CheckFileExists = true };
                if (d.ShowDialog() == true) await CheckAsync(d.FileName);
            }, primary: true),
            Btn("选择文件夹", Glyphs.Folder, async () =>
            {
                var d = new Microsoft.Win32.OpenFolderDialog { Title = "选择被占用的文件夹" };
                if (d.ShowDialog() == true) await CheckAsync(d.FolderName);
            }),
            Btn("重新检查", Glyphs.Refresh, async () => { if (_target != null) await CheckAsync(_target); }))));
        Add(_list);
        Add(Caption("说明：结束程序前请先保存它里面的工作。系统关键进程和系统服务不建议结束；文件夹最多检查前 3000 个文件。"));
    }

    private async Task CheckAsync(string path)
    {
        _target = path;
        _path.Text = path;
        _sub.Text = "正在查询…";
        _list.Children.Clear();
        try
        {
            var list = await Task.Run(() => SystemExtras.FindLockers(path));
            if (list.Count == 0)
            {
                _sub.Text = "没有程序占用它。如果仍然删不掉，可能是权限不足或文件只读，可以试试「文件粉碎」。";
                _list.Children.Add(Wrap(Btn("打开文件粉碎", Glyphs.Delete, () => Shell.Navigate(typeof(ShredderPage)))));
                return;
            }
            _sub.Text = $"有 {list.Count} 个程序正在使用它：";
            foreach (var l in list.GroupBy(x => x.Pid).Select(g => g.First()))
            {
                var isService = l.Service.Length > 0;
                var critical = l.Pid is 0 or 4 || l.Pid == Environment.ProcessId;
                var desc = $"进程号 {l.Pid}" + (isService ? $" · 系统服务：{l.Service}" : "");
                FrameworkElement right = critical
                    ? MakePill(l.Pid == Environment.ProcessId ? "本程序" : "系统进程", PillTone.Neutral)
                    : Btn("结束程序", Glyphs.Stop, () => KillAsync(l, isService), danger: true);
                _list.Children.Add(SettingRow(isService ? Glyphs.Settings : Glyphs.Package, l.App.Length > 0 ? l.App : "未知程序", desc, right));
            }
        }
        catch (Exception e) { _sub.Text = e.Message; }
    }

    private async Task KillAsync(LockInfo l, bool service)
    {
        var msg = service
            ? $"「{l.App}」是系统服务（{l.Service}），结束后相关功能会暂时不可用，通常重启电脑后恢复。确定结束吗？"
            : $"确定结束「{l.App}」（进程号 {l.Pid}）吗？它里面未保存的内容会丢失。";
        if (!await Shell.Dialogs.ConfirmAsync("结束程序", msg, "结束程序", danger: true)) return;
        try
        {
            System.Diagnostics.Process.GetProcessById(l.Pid).Kill(true);
            HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = $"文件解锁：结束程序「{l.App}」（进程号 {l.Pid}）", FromLabel = "运行中", ToLabel = "已结束（不可撤销，可重新打开该程序）" });
            Shell.Toast.Success("文件解锁", $"已结束「{l.App}」。");
            await Task.Delay(500);
            if (_target != null) await CheckAsync(_target);
        }
        catch (ArgumentException) { if (_target != null) await CheckAsync(_target); }
        catch (Exception e) { Shell.ShowError("结束程序", e); }
    }
}

// ═════════════════════════════ Wi-Fi ═════════════════════════════

/// <summary>Wi-Fi 工具：查看本机已保存的 Wi-Fi 密码、删除不用的 Wi-Fi（可撤销）、看附近网络的信号强度。</summary>
public sealed class WifiPage : ToolPage
{
    private readonly StackPanel _saved = new();
    private readonly StackPanel _near = new();

    public WifiPage() : base("Wi-Fi 密码与信号", Glyphs.Wifi, "查看本机连过的 Wi-Fi 密码，看看附近哪个网络信号最好")
    {
        Add(Wrap(Btn("刷新", Glyphs.Refresh, LoadAsync, primary: true), Btn("断网诊断", Glyphs.Network, () => Shell.Navigate(typeof(NetDiagPage)))));
        Add(Section("本机已保存的 Wi-Fi"));
        Add(_saved);
        Add(Section("附近的 Wi-Fi"));
        Add(_near);
        Add(Caption("只能查看这台电脑自己保存过的 Wi-Fi 密码，不能获取别人网络的密码。附近网络列表由系统无线服务提供，Windows 11 可能需要在「隐私和安全性 → 位置」里允许应用访问位置。"));
    }

    protected override Task OnFirstShownAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        _saved.Children.Clear();
        _near.Children.Clear();
        var profiles = await Task.Run(SystemExtras.ReadWifiProfiles);
        if (profiles.Count == 0) _saved.Children.Add(Caption("没有已保存的 Wi-Fi（或无法读取，需要以管理员身份运行）。"));
        foreach (var p in profiles)
        {
            var pwd = Text("••••••••", Fs.BodySmall, false, "TextFillColorSecondaryBrush", false);
            pwd.VerticalAlignment = VerticalAlignment.Center;
            pwd.Margin = new Thickness(0, 0, 8, 0);
            var name = p.Name;
            string? plain = null;
            var right = Row(pwd,
                Btn("显示密码", Glyphs.View, async () => { plain = await SystemExtras.WifiPasswordAsync(name); pwd.Text = plain; }),
                Btn("复制", Glyphs.Copy, async () =>
                {
                    plain ??= await SystemExtras.WifiPasswordAsync(name);
                    try { Clipboard.SetText(plain); Shell.Toast.Success("Wi-Fi", "密码已复制。"); } catch { }
                }),
                Btn("删除", Glyphs.Delete, async () =>
                {
                    if (!await Shell.Dialogs.ConfirmAsync("删除 Wi-Fi", $"删除后电脑不会再自动连接「{name}」。会先备份配置，可在操作历史撤销。继续吗？", "删除", danger: true)) return;
                    try { Shell.Toast.Success("Wi-Fi", await SystemExtras.DeleteWifiAsync(name)); await LoadAsync(); }
                    catch (Exception e) { Shell.ShowError("删除 Wi-Fi", e); }
                }, danger: true));
            _saved.Children.Add(SettingRow(Glyphs.Wifi, name, "已保存", right));
        }

        var (near, err) = await SystemExtras.ScanWifiAsync();
        if (err != null) { _near.Children.Add(Caption(err)); return; }
        var i = 0;
        foreach (var n in near.Take(30))
        {
            var bar = UsageBar(Math.Max(0, n.Signal), n.Signal < 40);
            bar.Width = 120;
            bar.VerticalAlignment = VerticalAlignment.Center;
            var sig = Text(n.Signal < 0 ? "无法读取" : $"{n.Signal}%", Fs.BodySmall, true, wrap: false);
            sig.Margin = new Thickness(10, 0, 0, 0);
            sig.VerticalAlignment = VerticalAlignment.Center;
            var row = SettingRow(Glyphs.Wifi, n.Ssid, n.Auth.Length > 0 ? "加密方式：" + n.Auth : "加密方式：无法读取", Row(bar, sig));
            _near.Children.Add(row);
            Motion.Rise(row, i++ * 30);
        }
    }
}

// ═════════════════════════════ 磁盘测速 ═════════════════════════════

/// <summary>磁盘测速：无缓存顺序读写与 4K 随机读写，仪表盘显示实时 MB/s，测完自动删除临时文件。</summary>
public sealed class DiskBenchPage : ToolPage
{
    private readonly Speedometer _gauge = new()
    {
        Width = 240, Height = 200, Caption = "MB/s",
        Ticks = new double[] { 0, 10, 50, 100, 250, 500, 1000, 2000, 4000, 7000 },
    };
    private readonly ComboBox _drive = new() { MinWidth = 160, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _size = new() { MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _title = Text("选择磁盘开始测速", Fs.Title, true);
    private readonly TextBlock _sub = Caption("测试会写入一个临时文件（默认 1 GB），测完立刻删除。固态硬盘偶尔测一次没有影响，不建议频繁测试。");
    private readonly StackPanel _results = new();
    private CancellationTokenSource? _cts;

    public DiskBenchPage() : base("磁盘测速", Glyphs.SpeedHigh, "测一测硬盘、U 盘的真实读写速度")
    {
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable))
        {
            string label;
            try { label = $"{d.Name.TrimEnd('\\')} {(string.IsNullOrEmpty(d.VolumeLabel) ? (d.DriveType == DriveType.Removable ? "可移动磁盘" : "本地磁盘") : d.VolumeLabel)}（剩余 {Bytes(d.AvailableFreeSpace)}）"; }
            catch { label = d.Name; }
            _drive.Items.Add(new ComboBoxItem { Content = label, Tag = d.Name });
        }
        if (_drive.Items.Count > 0) _drive.SelectedIndex = 0;
        foreach (var (t, v) in new[] { ("256 MB", 256L), ("1 GB", 1024L), ("4 GB", 4096L) }) _size.Items.Add(new ComboBoxItem { Content = t, Tag = v });
        _size.SelectedIndex = 1;
        Add(HeroKit.Hero(_gauge, _title, _sub, HeroKit.Buttons(_drive, _size,
            Btn("开始测速", Glyphs.Play, RunAsync, primary: true),
            Btn("停止", Glyphs.Stop, () => _cts?.Cancel()))));
        Add(_results);
    }

    private async Task RunAsync()
    {
        if (_cts != null) return;
        if (_drive.SelectedItem is not ComboBoxItem { Tag: string root }) return;
        var mb = _size.SelectedItem is ComboBoxItem { Tag: long v } ? v : 1024;
        _cts = new CancellationTokenSource();
        _results.Children.Clear();
        _title.Text = "正在测速…";
        _gauge.Value = 0;
        var rows = new Dictionary<string, TextBlock>();
        try
        {
            var res = await SystemExtras.BenchDiskAsync(root, mb * 1024 * 1024, (name, speed) => Shell.RunOnUi(() =>
            {
                _title.Text = "正在测试：" + name;
                _gauge.Value = speed;
                _gauge.DisplayText = speed >= 100 ? speed.ToString("0") : speed.ToString("0.0");
            }), _cts.Token);
            _gauge.Value = 0;
            _gauge.DisplayText = res.Count > 1 ? res[1].MBps.ToString("0") : null;
            _title.Text = $"测速完成：{root.TrimEnd('\\')}";
            var seqRead = res.FirstOrDefault(r => r.Name.StartsWith("顺序读取"))?.MBps ?? 0;
            _sub.Text = seqRead switch
            {
                >= 2000 => "顺序读取超过 2000 MB/s，属于高速 NVMe 固态硬盘水平。",
                >= 400 => "顺序读取 400 MB/s 以上，属于固态硬盘水平。",
                >= 80 => "顺序读取在 80~400 MB/s，接近机械硬盘或高速 U 盘水平。",
                _ => "速度较慢，可能是机械硬盘、老 U 盘或 USB 2.0 接口。",
            };
            var max = Math.Max(1, res.Max(r => r.MBps));
            var i = 0;
            foreach (var r in res)
            {
                var bar = UsageBar(r.MBps * 100 / max);
                bar.Width = 200;
                bar.VerticalAlignment = VerticalAlignment.Center;
                var num = Text("0", Fs.Subtitle, true, wrap: false);
                num.Margin = new Thickness(12, 0, 0, 0);
                num.MinWidth = 110;
                num.VerticalAlignment = VerticalAlignment.Center;
                var row = SettingRow(Glyphs.SpeedHigh, r.Name, r.Note.Length > 0 ? r.Note : "无缓存直接读写", Row(bar, num));
                _results.Children.Add(row);
                Motion.Rise(row, i * 80);
                Motion.CountUp(num, 0, r.MBps, "{0:0.0} MB/s");
                i++;
            }
        }
        catch (OperationCanceledException) { _title.Text = "测速已停止"; _gauge.Value = 0; _gauge.DisplayText = null; }
        catch (Exception e) { _title.Text = "测速失败"; _sub.Text = e.Message; _gauge.Value = 0; _gauge.DisplayText = null; }
        finally { _cts = null; }
    }
}

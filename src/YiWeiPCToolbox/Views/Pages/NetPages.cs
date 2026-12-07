using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;
using ListView = System.Windows.Controls.ListView;
using GridView = System.Windows.Controls.GridView;
using GridViewColumn = System.Windows.Controls.GridViewColumn;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>网络连接监控：每个进程的 TCP / UDP 连接（GetExtendedTcpTable / GetExtendedUdpTable）+ 网卡总流量速率。</summary>
public sealed class NetMonitorPage : ToolPage
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private TextBlock _down = null!, _up = null!, _conn = null!, _procs = null!;
    private TextBlock _downSub = null!, _upSub = null!, _connSub = null!, _procsSub = null!;
    private readonly Sparkline _spark = new() { Height = 48, Maximum = 0, StrokeColor = System.Windows.Media.Color.FromRgb(16, 185, 129) };
    private readonly Queue<double> _hist = new();
    private readonly ListView _list = new() { Height = 460 };
    private readonly StackPanel _byProc = new();
    private readonly System.Windows.Controls.CheckBox _udp = new() { Content = "包含 UDP", MinWidth = 0, Margin = new Thickness(0, 0, 16, 0) };
    private readonly System.Windows.Controls.CheckBox _hideListen = new() { Content = "隐藏「监听中」", MinWidth = 0, IsChecked = true, Margin = new Thickness(0, 0, 16, 0) };
    private string _filter = "";
    private long _lastRx, _lastTx;
    private DateTime _lastAt;

    public NetMonitorPage() : base("连接监控", Glyphs.Network, "查看哪些程序正在联网、连到了哪里，以及网卡的实时上传 / 下载速率")
    {
        Add(Cols(4,
            Stat("下载速率", out _down, out _downSub, Glyphs.Download),
            Stat("上传速率", out _up, out _upSub, Glyphs.Export),
            Stat("活动连接", out _conn, out _connSub, Glyphs.Link),
            Stat("联网进程", out _procs, out _procsSub, Glyphs.AllApps)));
        _downSub.Text = "所有活动网卡合计（实测）";
        _upSub.Text = "所有活动网卡合计（实测）";
        Add(Card(Stack(Caption("下载速率变化（每秒更新；没有流量时是一条平线）"), _spark), padding: new Thickness(16, 8, 16, 8)));
        Add(Caption("说明：Windows 没有为普通程序提供「按进程统计流量」的公开接口（需要 ETW 事件跟踪），因此这里按进程显示的是连接数，速率为全部网卡合计。"));

        Add(Section("按进程汇总"));
        Add(_byProc);

        Add(Section("连接明细"));
        var search = Search("筛选进程名、地址或端口…", t => { _filter = t; _ = RefreshAsync(); });
        Add(search);
        Add(Row(_udp, _hideListen, Btn("立即刷新", Glyphs.Refresh, RefreshAsync)));
        var gv = new GridView();
        void Col(string h, string path, double w) => gv.Columns.Add(new GridViewColumn { Header = h, Width = w, DisplayMemberBinding = new System.Windows.Data.Binding(path) });
        Col("进程", nameof(ConnectionRow.Process), 180);
        Col("PID", nameof(ConnectionRow.Pid), 70);
        Col("协议", nameof(ConnectionRow.Protocol), 70);
        Col("本地地址", nameof(ConnectionRow.Local), 200);
        Col("远程地址", nameof(ConnectionRow.Remote), 230);
        Col("状态", nameof(ConnectionRow.State), 120);
        _list.View = gv;
        _list.Margin = new Thickness(0, 8, 0, 0);
        var menu = new ContextMenu();
        var kill = new System.Windows.Controls.MenuItem { Header = "结束该进程…", Icon = Icon(Glyphs.Cancel) };
        kill.Click += async (_, _) => await KillAsync();
        var copy = new System.Windows.Controls.MenuItem { Header = "复制这一行", Icon = Icon(Glyphs.Copy) };
        copy.Click += (_, _) =>
        {
            if (_list.SelectedItem is ConnectionRow r) Clipboard.SetText($"{r.Process}\t{r.Pid}\t{r.Protocol}\t{r.Local}\t{r.Remote}\t{r.State}");
        };
        menu.Items.Add(copy);
        menu.Items.Add(kill);
        _list.ContextMenu = menu;
        Add(_list);
        _udp.Click += async (_, _) => await RefreshAsync();
        _hideListen.Click += async (_, _) => await RefreshAsync();
        _timer.Tick += async (_, _) => await RefreshAsync();
        Unloaded += (_, _) => _timer.Stop();
    }

    protected override async Task OnFirstShownAsync() { await RefreshAsync(); _timer.Start(); }
    protected override async Task OnReshownAsync() { await RefreshAsync(); _timer.Start(); }

    private bool _refreshing;

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var udp = _udp.IsChecked == true;
            var (rows, (rx, tx)) = await Task.Run(() => (NetToolsService.ReadConnections(udp), NetToolsService.AdapterTotals()));
            var now = DateTime.UtcNow;
            if (_lastAt != default)
            {
                var sec = (now - _lastAt).TotalSeconds;
                var d = Math.Max(0, (rx - _lastRx) / sec);
                var u = Math.Max(0, (tx - _lastTx) / sec);
                _down.Text = Bytes(d) + "/s";
                _up.Text = Bytes(u) + "/s";
                _hist.Enqueue(d + u);
                while (_hist.Count > 60) _hist.Dequeue();
                _spark.Values = _hist.ToArray();
            }
            _lastRx = rx; _lastTx = tx; _lastAt = now;

            var visible = rows.Where(r => _hideListen.IsChecked != true || r.State != "监听中");
            if (_filter.Length > 0)
                visible = visible.Where(r => r.Process.Contains(_filter, StringComparison.OrdinalIgnoreCase) || r.Local.Contains(_filter) || r.Remote.Contains(_filter));
            var list = visible.OrderBy(r => r.Process).ThenBy(r => r.Remote).ToList();
            var sel = (_list.SelectedItem as ConnectionRow)?.Key;
            _list.ItemsSource = list;
            if (sel != null) _list.SelectedItem = list.FirstOrDefault(r => r.Key == sel);

            var established = rows.Count(r => r.State == "已连接");
            _conn.Text = established.ToString();
            _connSub.Text = $"已建立的 TCP 连接；总计 {rows.Count} 项";
            var groups = rows.Where(r => r.State is "已连接" or "正在连接").GroupBy(r => r.Process).OrderByDescending(g => g.Count()).ToList();
            _procs.Text = groups.Count.ToString();
            _procsSub.Text = "有活动 TCP 连接的进程";
            _byProc.Children.Clear();
            var max = Math.Max(1, groups.FirstOrDefault()?.Count() ?? 1);
            foreach (var g in groups.Take(8))
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
                row.Children.Add(Text(g.Key, Fs.BodySmall, true, wrap: false));
                var bar = UsageBar(g.Count() * 100.0 / max, false, 8);
                bar.VerticalAlignment = VerticalAlignment.Center;
                bar.Margin = new Thickness(8, 0, 8, 0);
                System.Windows.Controls.Grid.SetColumn(bar, 1);
                row.Children.Add(bar);
                var c = Caption($"{g.Count()} 个连接");
                System.Windows.Controls.Grid.SetColumn(c, 2);
                row.Children.Add(c);
                _byProc.Children.Add(Card(row, new Thickness(0, 0, 0, 4), new Thickness(16, 8, 16, 8)));
            }
            if (groups.Count == 0) _byProc.Children.Add(Caption("当前没有活动的 TCP 连接。"));
        }
        catch (Exception e)
        {
            _connSub.Text = "读取失败：" + e.Message;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task KillAsync()
    {
        if (_list.SelectedItem is not ConnectionRow r) return;
        if (r.Pid is 0 or 4 || r.Pid == Environment.ProcessId) { Shell.Toast.Warning("结束进程", "不能结束系统进程或本程序。"); return; }
        if (!await Shell.Dialogs.ConfirmAsync("结束进程", $"确定要结束「{r.Process}」（PID {r.Pid}）吗？未保存的数据会丢失。", "结束进程", danger: true)) return;
        try
        {
            System.Diagnostics.Process.GetProcessById(r.Pid).Kill(true);
            Logger.Info($"已结束进程 {r.Process}（PID {r.Pid}）");
            await RefreshAsync();
        }
        catch (Exception e) { Shell.ShowError("结束进程", e); }
    }
}

/// <summary>网络测速与 IP 检测。所有查询只在点击按钮后进行。</summary>
public sealed class NetTestPage : ToolPage
{
    /// <summary>指针式仪表盘（对数刻度 0~1000 Mbps）+ 实时速率曲线。</summary>
    private readonly Speedometer _gauge = new() { Width = 240, Height = 200 };
    private readonly List<double> _curve = new();
    private readonly Sparkline _spark = new() { Height = 56, Maximum = 0, StrokeColor = Palette.Brand, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _phase = Text("准备就绪", Fs.Subtitle, true);
    private readonly TextBlock _detail = Caption("点击「开始测速」，依次测量延迟、下载、上传。");
    private readonly StackPanel _pingList = new();
    private readonly StackPanel _history = new();
    private readonly ComboBox _source = new() { MinWidth = 280, Margin = new Thickness(0, 0, 8, 0) };
    private readonly StackPanel _ipPanel = new();
    private readonly StackPanel _reachPanel = new();
    private CancellationTokenSource? _cts;
    private bool _running;

    public NetTestPage() : base("测速与 IP 检测", Glyphs.Speed, "测量真实的延迟、下载与上传速度；查询公网 IP、运营商与「纯净度」标记，检测常用服务的连通性")
    {
        Add(Info("隐私提示", "测速与 IP 检测会访问下方列出的第三方服务（Cloudflare、阿里云 / 中科大镜像、ip-api.com、ipinfo.io、ipify.org 等），" +
                         "这些服务会看到你的公网 IP。只有在你点击按钮时才会发起请求，本工具不会上传任何其他信息。"));

        // ── 测速 ──
        Add(Section("网络测速"));
        _source.Items.Add("自动选择（依次尝试，使用第一个可用的）");
        foreach (var s in NetToolsService.DownloadSources) _source.Items.Add(s.Name);
        _source.SelectedIndex = 0;
        var hero = new Grid();
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hero.Children.Add(_gauge);
        var right = Stack(_phase, _detail, _spark, Wrap(_source, Btn("开始测速", Glyphs.Play, RunSpeedAsync, primary: true), Btn("停止", Glyphs.Stop, () => _cts?.Cancel())));
        right.Margin = new Thickness(24, 0, 0, 0);
        right.VerticalAlignment = VerticalAlignment.Center;
        ((FrameworkElement)right.Children[3]).Margin = new Thickness(0, 12, 0, 0);
        System.Windows.Controls.Grid.SetColumn(right, 1);
        hero.Children.Add(right);
        var heroCard = Card(hero, padding: new Thickness(24, 20, 24, 20));
        heroCard.SetResourceReference(Border.BackgroundProperty, "HeroSurfaceBrush");
        Add(heroCard);
        Add(Caption("仪表盘数值为实时速率（Mbps，兆比特每秒）；最终结果为整个测量过程的平均值。下载最多 10 秒，上传 10 MB 随机数据。"));
        Add(Section("延迟与抖动"));
        Add(_pingList);
        ShowPingPlaceholder("未测速。点上方「开始测速」后，这里显示到各公共 DNS 服务器的延迟、抖动和丢包。");
        Add(Section("测速记录"));
        Add(_history);

        // ── IP ──
        Add(Section("IP 信息与纯净度"));
        Add(Card(Wrap(Btn("查询 IP 信息", Glyphs.Globe, RunIpAsync, primary: true), Btn("检测服务连通性", Glyphs.Link, RunReachAsync)), padding: new Thickness(16, 12, 16, 12)));
        Add(_ipPanel);
        Add(_reachPanel);
        RenderHistory();
    }

    private void RenderHistory()
    {
        _history.Children.Clear();
        var list = NetToolsService.LoadHistory();
        if (list.Count == 0) { _history.Children.Add(Caption("还没有测速记录。")); return; }
        foreach (var r in list.Take(10))
            _history.Children.Add(Card(Row(
                Text(r.Time.ToString("MM-dd HH:mm"), Fs.BodySmall, true, wrap: false),
                Gap(Caption($"下载 {Fmt(r.DownMbps)} · 上传 {Fmt(r.UpMbps)} · 延迟 {(r.PingMs is { } p ? $"{p:0} ms" : "未测")} · 来源：{r.Source}{(r.Note.Length > 0 ? " · " + r.Note : "")}", false))),
                new Thickness(0, 0, 0, 4), new Thickness(16, 8, 16, 8)));
    }

    private static string Fmt(double? mbps) => mbps is { } v ? $"{v:0.0} Mbps" : "失败";

    /// <summary>v1.11.0：测速前 / 取消后「延迟与抖动」不留空白。</summary>
    private void ShowPingPlaceholder(string text)
    {
        _pingList.Children.Clear();
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = Icon(Glyphs.Clock, 16);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var cap = Gap(Caption(text));
        cap.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Controls.Grid.SetColumn(cap, 1);
        g.Children.Add(icon);
        g.Children.Add(cap);
        _pingList.Children.Add(Card(g, new Thickness(0, 0, 0, 4), new Thickness(16, 12, 16, 12)));
    }

    private async Task RunSpeedAsync()
    {
        if (_running) return;
        _running = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        double? down = null, up = null, ping = null;
        var source = "";
        var notes = new List<string>();
        try
        {
            // 1) 延迟
            _phase.Text = "正在测量延迟…";
            _detail.Text = "对多个公共 DNS 服务器各发送 10 次 ICMP（ping）请求";
            _pingList.Children.Clear();
            var results = await Task.WhenAll(NetToolsService.PingTargets.Select(t => NetToolsService.PingAsync(t.Ip, t.Label, 10, ct)));
            foreach (var r in results)
            {
                var txt = r.Avg is { } a
                    ? $"平均 {a:0} ms · 最低 {r.Min:0} ms · 最高 {r.Max:0} ms · 抖动 {r.Jitter:0.0} ms · 丢包 {r.Loss:0}%"
                    : "全部超时（该地址可能被屏蔽，或网络禁止 ICMP）";
                _pingList.Children.Add(SettingRow(Glyphs.Clock, $"{r.Label}（{r.Target}）", txt, null));
            }
            var ok = results.Where(r => r.Avg != null).ToList();
            ping = ok.Count > 0 ? ok.Min(r => r.Avg) : null;

            // 2) 下载
            _phase.Text = "正在测量下载速度…";
            _curve.Clear();
            var progress = new Progress<double>(v =>
            {
                _gauge.Value = v;
                _gauge.DisplayText = null;
                _detail.Text = $"实时 {v:0.0} Mbps";
                _curve.Add(v);
                if (_curve.Count > 120) _curve.RemoveAt(0);
                _spark.Values = _curve.ToList();
                _spark.Refresh();
            });
            var candidates = _source.SelectedIndex <= 0 ? NetToolsService.DownloadSources.ToList() : new() { NetToolsService.DownloadSources[_source.SelectedIndex - 1] };
            foreach (var (name, resolve) in candidates)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    _detail.Text = $"连接 {name}…";
                    using var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                    var url = await resolve(c);
                    down = await NetToolsService.MeasureDownloadAsync(url, 10, progress, ct);
                    source = name;
                    break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception e)
                {
                    notes.Add($"{name} 不可用：{e.Message}");
                }
            }
            if (down == null) notes.Add("所有下载测速源都不可用，未得到下载速度");

            // 3) 上传
            _phase.Text = "正在测量上传速度…";
            _gauge.Value = 0;
            _curve.Clear();
            try { up = await NetToolsService.MeasureUploadAsync(10, progress, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e) { notes.Add("上传测速（Cloudflare）不可用：" + e.Message); }

            _phase.Text = $"下载 {Fmt(down)} · 上传 {Fmt(up)}";
            _gauge.Value = down ?? 0;
            _gauge.DisplayText = down is { } dd ? $"{dd:0}" : "—";
            _detail.Text = (source.Length > 0 ? $"下载来源：{source}；上传来源：Cloudflare 测速服务。" : "") + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : "");
            NetToolsService.SaveRecord(new SpeedRecord(DateTime.Now, down, up, ping, source.Length > 0 ? source : "无", string.Join("；", notes)));
            Logger.Info($"网络测速：下载 {Fmt(down)}，上传 {Fmt(up)}，最低延迟 {(ping is { } pp ? $"{pp:0} ms" : "未测得")}");
            RenderHistory();
        }
        catch (OperationCanceledException)
        {
            _phase.Text = "已停止";
            _detail.Text = "测速被取消，本次不保存记录。";
            if (_pingList.Children.Count == 0) ShowPingPlaceholder("已停止，未测得延迟。点「开始测速」重新测量。");
        }
        finally
        {
            _running = false;
        }
    }

    private async Task RunIpAsync()
    {
        _ipPanel.Children.Clear();
        _ipPanel.Children.Add(Skeleton.CardList(3, 80));
        var ipsTask = NetToolsService.PublicIpsAsync();
        var dnsTask = NetToolsService.DnsResolverAsync();
        var sources = await Task.WhenAll(NetToolsService.IpApiAsync(), NetToolsService.IpInfoAsync(), NetToolsService.CloudflareTraceAsync());
        var (v4, v6) = await ipsTask;
        var resolver = await dnsTask;
        _ipPanel.Children.Clear();

        // 纯净度结论：只依据 ip-api.com 返回的标记
        var api = sources[0];
        string verdict, verdictNote;
        PillTone tone;
        if (!api.Ok) { verdict = "无法判断"; verdictNote = "ip-api.com 无法访问，没有可用的标记数据。"; tone = PillTone.Neutral; }
        else
        {
            var proxy = api.Fields.GetValueOrDefault("代理 / VPN 标记") == "是";
            var hosting = api.Fields.GetValueOrDefault("机房 / 托管标记") == "是";
            var mobile = api.Fields.GetValueOrDefault("移动网络标记") == "是";
            (verdict, tone) = proxy || hosting ? ("可能被识别为代理 / 机房 IP", PillTone.Caution) : mobile ? ("移动网络 IP", PillTone.Info) : ("未被标记（普通宽带 IP）", PillTone.Success);
            verdictNote = $"依据：ip-api.com 返回 代理/VPN = {(proxy ? "是" : "否")}，机房/托管 = {(hosting ? "是" : "否")}，移动网络 = {(mobile ? "是" : "否")}。不同网站使用的判断数据库不同，结论仅供参考。";
        }
        _ipPanel.Children.Add(Card(Stack(
            Row(Text("纯净度：", Fs.Subtitle, true), new Pill { Text = verdict, Tone = tone }),
            Caption(verdictNote),
            Caption($"公网 IPv4：{v4}（来源 api.ipify.org）"),
            Caption($"公网 IPv6：{v6}（来源 api6.ipify.org）"),
            Caption($"你的 DNS 解析器出口 IP：{resolver}（解析 whoami.akamai.net 得到；如果和你设置的 DNS 运营商不一致，说明 DNS 查询被转发或劫持）")),
            padding: new Thickness(24, 16, 24, 16)));

        foreach (var s in sources)
        {
            var body = Stack(Row(Text(s.Source, Fs.Body, true), new Pill { Text = s.Ok ? "已获取" : "不可用", Tone = s.Ok ? PillTone.Success : PillTone.Critical, Margin = new Thickness(8, 0, 0, 0) }));
            if (!s.Ok) body.Children.Add(Caption(s.Error));
            foreach (var kv in s.Fields) body.Children.Add(Caption($"{kv.Key}：{(string.IsNullOrWhiteSpace(kv.Value) ? "（未返回）" : kv.Value)}"));
            _ipPanel.Children.Add(Card(body, padding: new Thickness(16, 12, 16, 12)));
        }
    }

    private async Task RunReachAsync()
    {
        _reachPanel.Children.Clear();
        _reachPanel.Children.Add(Caption("连通性只表示能否连上该网站并返回什么状态码，不代表一定能正常使用或「解锁」对应服务。"));
        var results = await Task.WhenAll(NetToolsService.ReachTargets.Select(t => NetToolsService.ReachAsync(t.Name, t.Url)));
        foreach (var r in results)
            _reachPanel.Children.Add(SettingRow(r.Ok ? Glyphs.Completed : Glyphs.Error, r.Name, $"{r.Url} · {r.Note}{(r.Ms is { } ms ? $" · 用时 {ms:0} ms" : "")}",
                new Pill { Text = r.Ok ? "可连接" : r.Status != null ? $"状态码 {r.Status}" : "无法连接", Tone = r.Ok ? PillTone.Success : r.Status != null ? PillTone.Caution : PillTone.Critical }));
    }
}

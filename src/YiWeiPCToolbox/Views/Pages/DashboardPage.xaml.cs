using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Views.Pages;

public sealed record DiskVm(string Title, string Detail, double Percent, bool IsLow);
public sealed record InfoRow(string Key, string Value);

public partial class DashboardPage : Page
{
    private const int Points = 40;
    private readonly SystemInfoService _info = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly Queue<double> _cpu = new(), _mem = new(), _gpu = new(), _net = new();
    private bool _staticLoaded, _sampling, _fastStartupOn;
    private int _tick;
    private readonly YiWeiPCToolbox.Controls.ScanBadge _badge = new(210);

    public DashboardPage()
    {
        InitializeComponent();
        UptimeText.MouseLeftButtonUp += (_, _) => { if (_fastStartupOn) Shell.Navigate(typeof(SystemPage), "system.fast_startup"); };
        BadgeHost.Content = _badge;
        RefreshScore();
        Shell.BadgesChanged += RefreshScore;
        _timer.Tick += async (_, _) => await SampleAsync();
        Loaded += async (_, _) =>
        {
            GreetingText.Text = $"{Greeting()}，{Environment.UserName}";
            _timer.Start();
            RefreshRecent();
            BuildCategories();
            await SampleAsync();
            if (!_staticLoaded) await LoadStaticAsync();
        };
        Unloaded += (_, _) => _timer.Stop();
        SizeChanged += (_, e) =>
        {
            MetricsGrid.Columns = e.NewSize.Width < 900 ? 2 : 4;
            // 窄窗口时隐藏右侧浮层卡片，保证标题与按钮不被挤压
            var narrow = e.NewSize.Width < 1020;
            GlassCard.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            GlassColumn.Width = narrow ? new GridLength(0) : new GridLength(300);
        };
        HistoryService.Entries.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(RefreshRecent);
    }

    private static string Greeting() => DateTime.Now.Hour switch
    {
        < 6 => "夜深了",
        < 9 => "早上好",
        < 12 => "上午好",
        < 14 => "中午好",
        < 18 => "下午好",
        _ => "晚上好",
    };

    private async Task LoadStaticAsync()
    {
        _staticLoaded = true;
        try
        {
            var s = await Task.Run(SystemInfoService.ReadStatic);
            OsNameText.Text = $"{s.OsName}";
            OsDetailText.Text = $"版本 {s.DisplayVersion} · 内部版本 {s.Build}" + (string.IsNullOrEmpty(s.InstallDate) ? "" : $" · 安装于 {s.InstallDate}");
            MachineText.Text = $"{s.ComputerName} · {s.UserName}";
            CpuNameText.Text = s.CpuName;
            CpuCoresText.Text = s.CpuCores;
            GpuNameText.Text = s.Gpus.FirstOrDefault() ?? "无法读取";
            MemTotalText.Text = $"共 {SystemInfoService.FormatBytes(s.TotalMemory)}";

            InfoList.ItemsSource = new List<InfoRow>
            {
                new("处理器", s.CpuName),
                new("显卡", string.Join(" / ", s.Gpus)),
                new("内存", SystemInfoService.FormatBytes(s.TotalMemory)),
                new("主板", string.IsNullOrWhiteSpace(s.Board) ? "无法读取" : s.Board),
                new("系统", $"{s.OsName} {s.DisplayVersion}"),
                new("内部版本", s.Build),
                new("计算机名", s.ComputerName),
                new("本工具", $"{AppInfo.AppName} {AppInfo.VersionText}"),
            };
            InfoSkeleton.Visibility = Visibility.Collapsed;
            InfoList.Visibility = Visibility.Visible;

            LoadDisks();

            var (activated, text) = await Task.Run(SystemInfoService.ReadActivation);
            ActivationText.Text = "Windows " + text;
            ActivationIcon.Text = activated == true ? Glyphs.Completed : Glyphs.Warning;
        }
        catch (Exception e)
        {
            Logger.Warn("读取系统信息失败：" + e.Message);
            OsDetailText.Text = "读取系统信息失败";
        }
    }

    private void LoadDisks()
    {
        var disks = SystemInfoService.ReadDisks();
        DiskList.ItemsSource = disks.Select(d => new DiskVm(
            $"{d.Name} {(string.IsNullOrWhiteSpace(d.Label) ? "本地磁盘" : d.Label)}",
            $"可用 {SystemInfoService.FormatBytes(d.Free)} / 共 {SystemInfoService.FormatBytes(d.Total)}",
            d.Percent,
            d.Total > 0 && d.Free * 10 < d.Total)).ToList();
        DiskSkeleton.Visibility = Visibility.Collapsed;
        DiskList.Visibility = Visibility.Visible;
    }

    private async Task SampleAsync()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            var s = await Task.Run(_info.Sample);
            CpuRing.Value = s.Cpu;
            MemRing.Value = s.Memory;
            MemUsedText.Text = $"已用 {SystemInfoService.FormatBytes(s.MemUsed)}";
            var session = await Task.Run(BootSessionService.Get);
            if (session == null)
            {
                UptimeText.Text = "本次开机：无法读取（系统持续运行 " + BootSessionService.Short(s.Uptime) + "）";
                UptimeText.ToolTip = null;
            }
            else
            {
                var since = DateTime.Now - session.Since;
                var text = $"本次开机 {BootSessionService.Short(since)}（{session.Kind}）";
                if (session.SystemUptime - since > TimeSpan.FromHours(1))
                    text += $" · 系统持续运行 {BootSessionService.Short(session.SystemUptime)}";
                UptimeText.Text = text;
                UptimeText.ToolTip = $"本次开机 / 唤醒时间：{session.Since:yyyy-MM-dd HH:mm}（{session.Kind}，来自系统事件日志）\n" +
                    $"系统持续运行：{SystemInfoService.FormatUptime(session.SystemUptime)}（从上次完全启动算起）\n" +
                    (session.FastStartupOn
                        ? "「快速启动」已开启：点关机时系统内核只是休眠，所以持续运行时间不会清零。点击可前往「系统与电源」关闭快速启动。"
                        : "「快速启动」未开启。");
                UptimeText.Cursor = session.FastStartupOn ? System.Windows.Input.Cursors.Hand : null;
                _fastStartupOn = session.FastStartupOn;
            }
            if (s.Gpu is { } g)
            {
                GpuRing.Value = g;
                GpuRing.Label = null;
                GpuSubText.Text = "3D 引擎占用（性能计数器实测）";
            }
            else
            {
                GpuRing.Value = 0;
                GpuRing.Label = "—";
                GpuSubText.Text = _info.GpuUnavailable ? "无法读取（本机未提供 GPU 性能计数器）" : "正在读取…";
            }
            NetDownText.Text = SystemInfoService.FormatBytes(s.NetDownBps) + "/s";
            NetUpText.Text = "上传 " + SystemInfoService.FormatBytes(s.NetUpBps) + "/s";

            Push(_cpu, s.Cpu);
            Push(_mem, s.Memory);
            if (s.Gpu is { } gv) Push(_gpu, gv);
            Push(_net, s.NetDownBps + s.NetUpBps);
            CpuSpark.Values = _cpu.ToArray();
            MemSpark.Values = _mem.ToArray();
            GpuSpark.Values = _gpu.ToArray();
            NetSpark.Values = _net.ToArray();

            // 每分钟刷新一次磁盘占用
            if (_staticLoaded && ++_tick % 40 == 0) LoadDisks();
        }
        catch (Exception e)
        {
            Logger.Warn("实时采样失败：" + e.Message);
        }
        finally
        {
            _sampling = false;
        }
    }

    private static void Push(Queue<double> q, double v)
    {
        q.Enqueue(v);
        while (q.Count > Points) q.Dequeue();
    }

    private void RefreshRecent()
    {
        var recent = HistoryService.Entries.Take(5).ToList();
        RecentList.ItemsSource = recent;
        HistoryEmpty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHealthClick(object sender, RoutedEventArgs e) => Shell.Navigate(typeof(HealthCheckPage), "run");

    /// <summary>主视觉：显示上次完整体检的真实得分；没体检过就显示盾牌图标并引导体检。</summary>
    private void RefreshScore()
    {
        var s = AppSettings.Current;
        if (s.LastHealthScore < 0)
        {
            _badge.SetScore(null, "尚未体检");
            ScoreText.Text = "还没有体检过";
            ScoreSubText.Text = "体检会读取本机真实状态，并按公开的扣分规则打分，有问题可一键修复。";
            HealthButton.Content = "立即体检";
            return;
        }
        var score = s.LastHealthScore;
        _badge.SetScore(score, "上次体检得分");
        ScoreText.Text = score >= 90 ? "电脑状态很好" : score >= 70 ? "有几项可以优化" : "建议尽快处理";
        ScoreSubText.Text = s.LastHealthTime is { } t ? $"上次体检 {t:M月d日 HH:mm}，得分 {score}。状态可能已变化，建议定期体检。" : $"上次体检得分 {score}。";
        HealthButton.Content = "重新体检";
    }

    private async void OnRecommendClick(object sender, RoutedEventArgs e) => await Shell.ApplyRecommendedAsync();

    private async void OnRestorePointClick(object sender, RoutedEventArgs e) => await Shell.CreateRestorePointAsync();

    private void OnCleanupClick(object sender, RoutedEventArgs e) => Shell.Navigate(typeof(CleanupPage));

    private async void OnRestartExplorerClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await SystemActions.RestartExplorerAsync();
            Shell.Toast.Success("资源管理器", "已重启");
        }
        catch (Exception ex)
        {
            Shell.ShowError("重启资源管理器", ex);
        }
    }

    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag as string;
        var page = tag switch
        {
            "cleanup" => typeof(CleanupPage),
            "health" => typeof(HealthCheckPage),
            "uninstall" => typeof(UninstallPage),
            "maintenance" => typeof(MaintenancePage),
            "nettest" => typeof(NetTestPage),
            "startup" => typeof(StartupPage),
            "services" => typeof(ServicesPage),
            "apps" => typeof(AppsPage),
            "network" => typeof(NetworkPage),
            "history" => typeof(HistoryPage),
            _ => null,
        };
        if (page != null) Shell.Navigate(page);
    }

    /// <summary>首页「Windows 激活状态」一行：点击打开激活助手。</summary>
    private void ActivationRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => Shell.Navigate(typeof(ActivationPage));
}

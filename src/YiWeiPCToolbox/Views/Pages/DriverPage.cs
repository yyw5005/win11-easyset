using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>驱动管理：已安装驱动、问题设备、通过 Windows 更新检测与安装驱动更新。</summary>
public sealed class DriverPage : ToolPage
{
    private readonly OperationConsole _console = new();
    private TextBlock _stInstalled = null!, _stProblem = null!, _stUpdates = null!, _stChecked = null!;
    private TextBlock _stInstalledSub = null!, _stProblemSub = null!, _stUpdatesSub = null!, _stCheckedSub = null!;
    private readonly ContentControl _problemHost = Host();
    private readonly ContentControl _updateHost = Host();
    private readonly ContentControl _driverHost = Host();
    private readonly CheckBox _restorePoint = new() { Content = "安装前先创建系统还原点（推荐）", IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
    private List<InstalledDriver> _drivers = new();
    private List<DriverUpdate> _updates = new();
    private string _filter = "";
    private bool _onlyProblem;
    private int _showLimit = 150;

    public DriverPage() : base("驱动管理", Glyphs.Devices,
        "查看所有设备驱动与有问题的设备；驱动更新只来自 Windows 更新（微软官方渠道），不使用任何第三方驱动库",
        Row(Btn("创建还原点", Glyphs.UpdateRestore, Shell.CreateRestorePointAsync),
            Btn("驱动备份", Glyphs.Save, () => Shell.Navigate(typeof(MaintenancePage))),
            Btn("设备管理器", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("devmgmt.msc"))))
    {
        Header.Accent = Palette.Gradient(Palette.Driver);
        Add(Cols(4,
            Stat("已安装驱动", out _stInstalled, out _stInstalledSub, Glyphs.Devices),
            Stat("问题设备", out _stProblem, out _stProblemSub, Glyphs.Warning),
            Stat("可用驱动更新", out _stUpdates, out _stUpdatesSub, Glyphs.Download),
            Stat("上次检查更新", out _stChecked, out _stCheckedSub, Glyphs.Clock)));
        var s = AppSettings.Current;
        _stUpdates.Text = s.DriverUpdateCount >= 0 ? s.DriverUpdateCount.ToString() : "未检查";
        _stUpdatesSub.Text = s.DriverUpdateCount >= 0 ? "上次检查的结果" : "点击「检查驱动更新」";
        _stChecked.Text = s.DriverLastChecked?.ToString("MM-dd HH:mm") ?? "从未";
        _stCheckedSub.Text = "数据来自 Windows 更新";

        Add(Section("有问题的设备"));
        Add(_problemHost);

        Add(Section("驱动更新（来自 Windows 更新）"));
        Add(Info("说明", "通过 Windows 自带的「Windows 更新代理」搜索微软为本机硬件提供的驱动（与「设置 › Windows 更新 › 可选更新」同源）。" +
                       "显卡等驱动若想用最新版，也可以到硬件厂商官网下载。安装驱动有一定风险，建议先创建还原点并备份驱动。"));
        Add(Card(Stack(
            Wrap(Btn("检查驱动更新", Glyphs.Search, SearchAsync, primary: true),
                Btn("安装选中的更新", Glyphs.Download, InstallAsync),
                Btn("打开系统的可选更新", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("ms-settings:windowsupdate-optionalupdates"))),
            _restorePoint), padding: new Thickness(16, 12, 16, 12)));
        Add(_console);
        Add(_updateHost);

        Add(Section("已安装的驱动"));
        var onlyProblem = new CheckBox { Content = "只看有问题的设备", Margin = new Thickness(0, 0, 0, 12) };
        onlyProblem.Click += (_, _) => { _onlyProblem = onlyProblem.IsChecked == true; _showLimit = 150; RenderDrivers(); };
        Add(Search("搜索设备名称、厂商、版本或 INF 文件名", t => { _filter = t.Trim(); _showLimit = 150; RenderDrivers(); }));
        Add(onlyProblem);
        Add(_driverHost);
    }

    protected override Task OnFirstShownAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        _driverHost.Content = Skeleton.CardList(6);
        _problemHost.Content = Skeleton.CardList(1);
        try
        {
            var (drivers, problems) = await DriverUpdateService.LoadAsync();
            _drivers = drivers;
            _stInstalled.Text = drivers.Count.ToString();
            _stInstalledSub.Text = $"{drivers.Select(d => d.DeviceClass).Distinct().Count()} 类设备";
            var real = problems.Where(p => p.Code != 22 && p.Code != 45).ToList();
            _stProblem.Text = real.Count.ToString();
            _stProblemSub.Text = real.Count == 0 ? "所有设备工作正常" : "需要处理";
            Shell.RaiseBadgesChanged();
            RenderProblems(problems);
            RenderDrivers();
        }
        catch (Exception e)
        {
            _driverHost.Content = new EmptyState { Glyph = Glyphs.Error, Title = "无法读取驱动列表", Description = e.Message };
            _problemHost.Content = null;
            _stInstalled.Text = "无法读取";
            _stProblem.Text = "无法读取";
        }
    }

    private void RenderProblems(List<ProblemDevice> problems)
    {
        if (problems.Count == 0)
        {
            _problemHost.Content = Card(Row(SymbolTile(SymbolRegular.CheckmarkCircle24, Palette.Health), Text("  没有发现有问题的设备。", 14)), padding: new Thickness(16, 12, 16, 12));
            return;
        }
        var panel = new StackPanel();
        foreach (var p in problems.OrderBy(p => p.Code is 22 or 45))
        {
            var warn = p.Code is not (22 or 45);
            panel.Children.Add(SettingRow(warn ? Glyphs.Warning : Glyphs.Info, p.Name, $"{p.CodeText}{(p.ClassName.Length > 0 ? " · " + DriverUpdateService.ClassName(p.ClassName) : "")}\n设备 ID：{p.DeviceId}",
                Btn("在设备管理器中查看", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("devmgmt.msc"))));
        }
        _problemHost.Content = panel;
        FadeIn(panel);
    }

    private void RenderDrivers()
    {
        var q = _drivers.AsEnumerable();
        if (_onlyProblem) q = q.Where(d => d.HasProblem);
        if (_filter.Length > 0)
            q = q.Where(d => d.Device.Contains(_filter, StringComparison.OrdinalIgnoreCase) || d.Vendor.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                             d.Version.Contains(_filter, StringComparison.OrdinalIgnoreCase) || d.Inf.Contains(_filter, StringComparison.OrdinalIgnoreCase) ||
                             d.ClassText.Contains(_filter, StringComparison.OrdinalIgnoreCase));
        var list = q.ToList();
        if (list.Count == 0)
        {
            _driverHost.Content = new EmptyState { Glyph = Glyphs.Search, Title = "没有匹配的驱动", Description = _drivers.Count == 0 ? "未读取到驱动信息。" : "换个关键词试试。" };
            return;
        }
        var panel = new StackPanel();
        string? lastClass = null;
        foreach (var d in list.Take(_showLimit))
        {
            if (d.ClassText != lastClass && !d.HasProblem)
            {
                lastClass = d.ClassText;
                var h = Caption(d.ClassText);
                h.Margin = new Thickness(4, 12, 0, 6);
                h.FontWeight = FontWeights.SemiBold;
                panel.Children.Add(h);
            }
            panel.Children.Add(DriverRow(d));
        }
        if (list.Count > _showLimit)
            panel.Children.Add(Btn($"显示更多（还有 {list.Count - _showLimit} 个）", Glyphs.More, () => { _showLimit += 200; RenderDrivers(); }));
        _driverHost.Content = panel;
    }

    private static Border DriverRow(InstalledDriver d)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(SymbolTile(ClassSymbol(d.DeviceClass), d.HasProblem ? Palette.Hardware : Palette.Driver, 34));
        var title = Row(Text(d.Device, 14, true, wrap: false));
        if (d.HasProblem) title.Children.Add(MakePill("有问题", PillTone.Critical));
        if (d.IsSigned == false) title.Children.Add(MakePill("未签名", PillTone.Caution));
        var mid = Stack(title, Caption(d.SubText), Caption(d.HasProblem ? d.ProblemText : $"{d.SignerText}{(d.Inf.Length > 0 ? " · " + d.Inf : "")}"));
        mid.Margin = new Thickness(14, 0, 12, 0);
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);
        return HoverLift(Card(g, new Thickness(0, 0, 0, 6), new Thickness(14, 10, 14, 10)));
    }

    private static SymbolRegular ClassSymbol(string cls) => cls.Trim().ToUpperInvariant() switch
    {
        "DISPLAY" => SymbolRegular.Desktop24,
        "MONITOR" => SymbolRegular.DesktopMac24,
        "NET" or "NETSERVICE" or "NETTRANS" or "NETCLIENT" => SymbolRegular.Wifi124,
        "MEDIA" or "AUDIOENDPOINT" => SymbolRegular.Speaker224,
        "USB" or "USBDEVICE" => SymbolRegular.UsbPlug24,
        "HDC" or "SCSIADAPTER" or "DISKDRIVE" or "VOLUME" or "VOLUMESNAPSHOT" => SymbolRegular.HardDrive20,
        "KEYBOARD" => SymbolRegular.Keyboard24,
        "MOUSE" => SymbolRegular.CursorClick24,
        "BLUETOOTH" => SymbolRegular.Bluetooth24,
        "CAMERA" or "IMAGE" => SymbolRegular.Camera24,
        "PRINTER" or "PRINTQUEUE" => SymbolRegular.Print24,
        "BATTERY" => SymbolRegular.Battery524,
        "PROCESSOR" => SymbolRegular.DeveloperBoard24,
        "SECURITYDEVICES" or "BIOMETRIC" => SymbolRegular.ShieldKeyhole24,
        "FIRMWARE" => SymbolRegular.DeveloperBoard24,
        _ => SymbolRegular.PlugConnected24,
    };

    private async Task SearchAsync()
    {
        if (_console.IsRunning) { Shell.Toast.Warning("请稍候", "上一个操作还在进行中。"); return; }
        var ct = _console.Begin("检查驱动更新");
        _updateHost.Content = Skeleton.CardList(2);
        try
        {
            _updates = await DriverUpdateService.SearchAsync(_console.Append, ct);
            _stUpdates.Text = _updates.Count.ToString();
            _stUpdatesSub.Text = _updates.Count == 0 ? "已是最新" : $"共 {SystemInfoService.FormatBytes(_updates.Sum(u => u.Size))}";
            _stChecked.Text = DateTime.Now.ToString("MM-dd HH:mm");
            Shell.RaiseBadgesChanged();
            RenderUpdates();
            _console.End(true, _updates.Count == 0 ? "Windows 更新没有为本机提供新的驱动。" : $"找到 {_updates.Count} 个驱动更新。");
        }
        catch (Exception e)
        {
            _updateHost.Content = null;
            _console.End(false, e.Message);
        }
    }

    private void RenderUpdates()
    {
        if (_updates.Count == 0)
        {
            _updateHost.Content = Card(Row(SymbolTile(SymbolRegular.CheckmarkCircle24, Palette.Health), Text("  驱动都是最新的（以 Windows 更新提供的版本为准）。", 14)), padding: new Thickness(16, 12, 16, 12));
            return;
        }
        var panel = new StackPanel();
        foreach (var u in _updates)
        {
            var cb = new CheckBox { IsChecked = u.IsChecked, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
            cb.Click += (_, _) => u.IsChecked = cb.IsChecked == true;
            var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), FontSize = 12 };
            status.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            u.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DriverUpdate.Status)) status.Text = u.Status; };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(cb);
            var tile = SymbolTile(ClassSymbol(u.DriverClass), Palette.Driver, 34);
            tile.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(tile, 1);
            g.Children.Add(tile);
            var title = Row(Text(u.Title, 14, true));
            if (u.RebootRequired) title.Children.Add(MakePill("需重启", PillTone.Caution));
            var mid = Stack(title, Caption(u.SubText));
            if (u.Description.Length > 0 && u.Description != u.Title) mid.Children.Add(Caption(u.Description));
            mid.Margin = new Thickness(14, 0, 12, 0);
            Grid.SetColumn(mid, 2);
            g.Children.Add(mid);
            Grid.SetColumn(status, 3);
            g.Children.Add(status);
            panel.Children.Add(HoverLift(Card(g, new Thickness(0, 0, 0, 6), new Thickness(14, 10, 14, 10))));
        }
        _updateHost.Content = panel;
        FadeIn(panel);
    }

    private async Task InstallAsync()
    {
        if (_console.IsRunning) { Shell.Toast.Warning("请稍候", "上一个操作还在进行中。"); return; }
        var sel = _updates.Where(u => u.IsChecked && u.Status != "已安装").ToList();
        if (sel.Count == 0) { Shell.Toast.Info("驱动更新", _updates.Count == 0 ? "请先点击「检查驱动更新」。" : "请先勾选要安装的驱动。"); return; }
        var size = sel.Sum(u => u.Size);
        if (!await Shell.Dialogs.ConfirmAsync("安装驱动更新",
                $"将通过 Windows 更新下载并安装 {sel.Count} 个驱动（约 {SystemInfoService.FormatBytes(size)}）。\n安装过程中屏幕可能闪烁、网络可能短暂中断，请不要关机。", "开始安装"))
            return;
        var ct = _console.Begin($"安装 {sel.Count} 个驱动更新");
        try
        {
            if (_restorePoint.IsChecked == true)
            {
                _console.Append("正在创建系统还原点…");
                try { _console.Append(await SystemActions.CreateRestorePointAsync("一维PC工具箱：安装驱动更新前")); }
                catch (Exception e) { _console.Append("创建还原点失败（将继续安装）：" + e.Message); }
            }
            var r = await DriverUpdateService.InstallAsync(sel, _console.Append, null, ct);
            _console.End(r.Failed == 0, $"安装完成：成功 {r.Ok} 个，失败 {r.Failed} 个。{(r.RebootRequired ? "需要重启电脑才能生效。" : "")}");
            if (r.RebootRequired)
                Shell.ToastWithEffect("驱动更新", $"已安装 {r.Ok} 个驱动。", Tweaks.ApplyEffect.Reboot);
            else if (r.Ok > 0)
                Shell.Toast.Success("驱动更新", $"已安装 {r.Ok} 个驱动。");
            var remain = _updates.Count(u => u.Status != "已安装");
            AppSettings.Current.DriverUpdateCount = remain;
            AppSettings.Current.Save();
            _stUpdates.Text = remain.ToString();
            Shell.RaiseBadgesChanged();
        }
        catch (Exception e)
        {
            _console.End(false, e.Message);
        }
    }
}

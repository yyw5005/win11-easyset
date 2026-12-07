using System.Text;
using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using static YiWeiPCToolbox.Views.UiKit;

namespace YiWeiPCToolbox.Views.Pages;

public sealed record HwSection(string Title, string Glyph, List<(string Key, string Value)> Rows);

/// <summary>硬件信息：全部通过 WMI / 存储管理接口读取；读不到的显示「无法读取」。</summary>
public static class HardwareService
{
    private static string V(Dictionary<string, object?> d, string k)
    {
        var v = d.GetValueOrDefault(k);
        var s = v switch
        {
            null => "",
            string str => str.Trim(),
            _ => Convert.ToString(v)?.Trim() ?? "",
        };
        return s.Length == 0 ? "无法读取" : s;
    }

    private static string Mb(object? v) => v == null ? "无法读取" : SystemInfoService.FormatBytes(Convert.ToDouble(v));

    public static List<HwSection> Read()
    {
        var list = new List<HwSection>();
        const string cim = @"root\CIMV2";

        var cs = Wmi.Query(cim, "SELECT Manufacturer, Model, SystemType FROM Win32_ComputerSystem").FirstOrDefault() ?? new();
        var bios = Wmi.Query(cim, "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault() ?? new();
        var board = Wmi.Query(cim, "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard").FirstOrDefault() ?? new();
        var biosDate = bios.GetValueOrDefault("ReleaseDate") is string bd && bd.Length >= 8 ? $"{bd[..4]}-{bd[4..6]}-{bd[6..8]}" : "无法读取";
        list.Add(new HwSection("整机与主板", Glyphs.Devices, new()
        {
            ("制造商", V(cs, "Manufacturer")), ("型号", V(cs, "Model")), ("系统类型", V(cs, "SystemType")),
            ("主板", $"{V(board, "Manufacturer")} {V(board, "Product")}"), ("BIOS", $"{V(bios, "Manufacturer")} {V(bios, "SMBIOSBIOSVersion")}（{biosDate}）"),
        }));

        foreach (var cpu in Wmi.Query(cim, "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, SocketDesignation FROM Win32_Processor"))
            list.Add(new HwSection("处理器", Glyphs.Cpu, new()
            {
                ("名称", V(cpu, "Name")), ("核心 / 线程", $"{V(cpu, "NumberOfCores")} 核 / {V(cpu, "NumberOfLogicalProcessors")} 线程"),
                ("基础频率", cpu.GetValueOrDefault("MaxClockSpeed") is { } mhz ? $"{Convert.ToDouble(mhz) / 1000:0.00} GHz" : "无法读取"),
                ("二级缓存", cpu.GetValueOrDefault("L2CacheSize") is { } l2 ? $"{l2} KB" : "无法读取"),
                ("三级缓存", cpu.GetValueOrDefault("L3CacheSize") is { } l3 ? $"{Convert.ToDouble(l3) / 1024:0.#} MB" : "无法读取"),
                ("插槽", V(cpu, "SocketDesignation")),
            }));

        var mems = Wmi.Query(cim, "SELECT Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, DeviceLocator, SMBIOSMemoryType FROM Win32_PhysicalMemory");
        var memRows = new List<(string, string)> { ("总容量", SystemInfoService.FormatBytes(mems.Sum(m => Convert.ToDouble(m.GetValueOrDefault("Capacity") ?? 0)))), ("已插内存条", $"{mems.Count} 条") };
        foreach (var m in mems)
        {
            var type = Convert.ToInt32(m.GetValueOrDefault("SMBIOSMemoryType") ?? 0) switch { 26 => "DDR4", 34 => "DDR5", 24 => "DDR3", 30 => "LPDDR4", 35 => "LPDDR5", _ => "" };
            memRows.Add((V(m, "DeviceLocator"), $"{Mb(m.GetValueOrDefault("Capacity"))} {type} {V(m, "ConfiguredClockSpeed")} MT/s · {V(m, "Manufacturer")} {V(m, "PartNumber")}"));
        }
        list.Add(new HwSection("内存", Glyphs.Ram, memRows));

        var gpus = Wmi.Query(cim, "SELECT Name, DriverVersion, DriverDate, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController");
        var gpuRows = new List<(string, string)>();
        foreach (var g in gpus)
        {
            gpuRows.Add(("显卡", V(g, "Name")));
            gpuRows.Add(("　驱动版本", V(g, "DriverVersion")));
            if (g.GetValueOrDefault("CurrentHorizontalResolution") != null)
                gpuRows.Add(("　当前输出", $"{V(g, "CurrentHorizontalResolution")}×{V(g, "CurrentVerticalResolution")} @ {V(g, "CurrentRefreshRate")} Hz"));
        }
        gpuRows.Add(("显存", "Win32_VideoController 的显存字段只有 32 位，大于 4 GB 时不准确，此处不显示"));
        list.Add(new HwSection("显卡", Glyphs.Display, gpuRows));

        var monitors = Wmi.Query(@"root\wmi", "SELECT UserFriendlyName, ManufacturerName FROM WmiMonitorID");
        if (monitors.Count > 0)
            list.Add(new HwSection("显示器", Glyphs.Display, monitors.Select((m, i) => ($"显示器 {i + 1}", $"{Decode(m.GetValueOrDefault("ManufacturerName"))} {Decode(m.GetValueOrDefault("UserFriendlyName"))}".Trim() is { Length: > 0 } s ? s : "无法读取")).ToList()));

        var sound = Wmi.Query(cim, "SELECT Name FROM Win32_SoundDevice");
        if (sound.Count > 0) list.Add(new HwSection("声卡", Glyphs.Ringer, sound.Select(s => ("设备", V(s, "Name"))).ToList()));

        var nics = Wmi.Query(cim, "SELECT Name, MACAddress, Speed FROM Win32_NetworkAdapter WHERE PhysicalAdapter=True");
        if (nics.Count > 0) list.Add(new HwSection("网卡", Glyphs.Ethernet, nics.Select(n => (V(n, "Name"), $"MAC {V(n, "MACAddress")}" + (n.GetValueOrDefault("Speed") is { } sp && Convert.ToDouble(sp) > 0 && Convert.ToDouble(sp) < 1e12 ? $" · 链路速率 {Convert.ToDouble(sp) / 1e6:0} Mbps" : ""))).ToList()));

        var bat = Wmi.Query(cim, "SELECT Name, EstimatedChargeRemaining FROM Win32_Battery").FirstOrDefault();
        if (bat != null)
        {
            var design = Wmi.Query(@"root\wmi", "SELECT DesignedCapacity FROM BatteryStaticData").FirstOrDefault()?.GetValueOrDefault("DesignedCapacity");
            var full = Wmi.Query(@"root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity").FirstOrDefault()?.GetValueOrDefault("FullChargedCapacity");
            var health = design != null && full != null && Convert.ToDouble(design) > 0 ? $"{Convert.ToDouble(full) * 100 / Convert.ToDouble(design):0}%（满充 {full} mWh / 设计 {design} mWh）" : "无法读取";
            list.Add(new HwSection("电池", Glyphs.Battery, new() { ("名称", V(bat, "Name")), ("当前电量", $"{V(bat, "EstimatedChargeRemaining")}%"), ("健康度", health) }));
        }
        return list;
    }

    private static string Decode(object? v) => v is ushort[] arr ? new string(arr.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()) : "";

    /// <summary>温度：ACPI 热区（MSAcpi_ThermalZoneTemperature）+ 硬盘可靠性计数器。不支持时返回空列表，绝不估算。</summary>
    public static async Task<List<(string Name, string Value)>> ReadTemperaturesAsync()
    {
        var list = new List<(string, string)>();
        var zones = await Task.Run(() => Wmi.Query(@"root\wmi", "SELECT InstanceName, CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"));
        foreach (var z in zones)
        {
            if (z.GetValueOrDefault("CurrentTemperature") is not { } raw) continue;
            var c = Convert.ToDouble(raw) / 10 - 273.15; // 单位是 0.1 开尔文
            if (c is > 0 and < 150) list.Add(($"主板热区 {Convert.ToString(z.GetValueOrDefault("InstanceName"))?.Split('\\').Last()}", $"{c:0.0} °C"));
        }
        try
        {
            var snap = await DiskToolsService.LoadDisksAsync();
            foreach (var p in snap.Physical.Where(p => p.Temp is > 0)) list.Add(($"硬盘：{p.Name}", p.TempText));
        }
        catch { }
        return list;
    }
}

public sealed class HardwarePage : ToolPage
{
    private readonly ContentControl _host = Host(Skeleton.CardList(4, 120));
    private readonly StackPanel _temps = new();
    private List<HwSection> _data = new();

    public HardwarePage() : base("硬件信息", Glyphs.Cpu, "处理器、内存、显卡、主板、硬盘、电池等硬件信息与温度（全部为本机实时读取）",
        Btn("复制全部信息", Glyphs.Copy, () => { }))
    {
        if (((PageHeader)Root.Children[0]).Content is Wpf.Ui.Controls.Button b) b.Click += (_, _) => CopyAll();
        Add(Section("温度"));
        Add(_temps);
        Add(_host);
    }

    protected override async Task OnFirstShownAsync()
    {
        _temps.Children.Add(Caption("正在读取温度…"));
        try
        {
            _data = await Task.Run(HardwareService.Read);
            var panel = new StackPanel();
            var idx = 0;
            var cards = new List<(FrameworkElement Card, StepMark Mark, bool Ok)>();
            foreach (var s in _data)
            {
                panel.Children.Add(Section(s.Title));
                var body = new StackPanel();
                foreach (var (k, v) in s.Rows)
                {
                    var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.Children.Add(Caption(k));
                    var t = Text(v, Fs.BodySmall);
                    Grid.SetColumn(t, 1);
                    g.Children.Add(t);
                    body.Children.Add(g);
                }
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(IconTile(s.Glyph, 40));
                body.Margin = new Thickness(16, 0, 0, 0);
                Grid.SetColumn(body, 1);
                row.Children.Add(body);
                // 逐项打勾：读到数据显示绿色对勾，整组都读不到显示「无法读取」图标
                var mark = new StepMark(26) { VerticalAlignment = VerticalAlignment.Top };
                Grid.SetColumn(mark, 2);
                row.Children.Add(mark);
                var card = Card(row, padding: new Thickness(16, 12, 16, 12));
                panel.Children.Add(card);
                cards.Add((card, mark, s.Rows.Any(r => !r.Value.Contains("无法读取"))));
                idx++;
            }
            _host.Content = panel;
            for (var i = 0; i < cards.Count; i++)
            {
                var (card, mark, ok) = cards[i];
                Motion.Rise(card, i * 70);
                var delay = Motion.Enabled ? i * 70 + 200 : 0;
                _ = Task.Delay(delay).ContinueWith(_ => Dispatcher.BeginInvoke(() => mark.SetState(ok ? StepState.Done : StepState.Unknown)));
            }
        }
        catch (Exception e)
        {
            _host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "读取失败", Description = e.Message };
        }

        var temps = await HardwareService.ReadTemperaturesAsync();
        _temps.Children.Clear();
        if (temps.Count == 0)
            _temps.Children.Add(SettingRow(Glyphs.Info, "无法读取温度", "这台电脑没有通过 WMI（Windows 管理接口）公开温度传感器。CPU / 显卡温度通常需要驱动级程序读取，本工具不安装驱动，因此不显示估算值。", null));
        else
            _temps.Children.Add(Cols(Math.Min(4, temps.Count), temps.Select(t => (UIElement)Card(Stack(Caption(t.Name), Text(t.Value, Fs.Title, true)), new Thickness(4))).ToArray()));
        _temps.Children.Add(Caption("CPU 核心温度与显卡温度：Windows 没有统一的公开接口，若上方未列出即表示「不支持」。"));
    }

    private void CopyAll()
    {
        var sb = new StringBuilder();
        foreach (var s in _data)
        {
            sb.AppendLine($"【{s.Title}】");
            foreach (var (k, v) in s.Rows) sb.AppendLine($"{k.Trim()}：{v}");
            sb.AppendLine();
        }
        try { Clipboard.SetText(sb.ToString()); Shell.Toast.Success("硬件信息", "已复制到剪贴板"); }
        catch { }
    }
}

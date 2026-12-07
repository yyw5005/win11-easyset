using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Tweaks;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

// ═══════════════════════════════ 公文字体 ═══════════════════════════════

/// <summary>党政公文常用字体：检测本机已装情况、系统字体映射、方正官网引导、本地字体文件一键安装。不内置任何字体文件。</summary>
public sealed class GovFontsPage : ToolPage
{
    private readonly StackPanel _list = new();

    public GovFontsPage() : base("公文字体", Glyphs.Edit, "检测公文常用字体是否齐全；仿宋_GB2312 等一键映射到系统字体；方正字体从官网获取，本地字体文件一键安装")
    {
        Header.Content = Row(Btn("刷新", Glyphs.Refresh, Load));
        Add(Info("字体版权", "方正小标宋等方正字体是商用字库：方正官网对个人非商业使用免费，单位 / 商业使用需购买授权。本程序不内置任何字体，也不从第三方网盘下载。", InfoBarSeverity.Informational));
        Add(_list);
        Add(Section("操作"));
        Add(SettingRow(Glyphs.Link, "把仿宋_GB2312 / 楷体_GB2312 映射到系统字体",
            "本机没装这两个字体时，写着它们的公文会被随便换成别的字体。映射后自动用 Windows 自带的「仿宋」「楷体」显示和打印（字形基本一致）。可撤销。",
            Btn("一键映射", Glyphs.Accept, async () => { Shell.Toast.Success("公文字体映射", await V16Services.ApplyGovSubstitutesAsync()); Load(); }, primary: true)));
        Add(SettingRow(Glyphs.Download, "安装本地字体文件",
            "已经从正规渠道（例如方正官网、单位下发）拿到 .ttf / .otf / .ttc 字体文件？选中它们一键安装给所有用户。可在操作历史撤销。",
            Btn("选择字体文件…", Glyphs.FolderOpen, InstallAsync)));
        Add(SettingRow(Glyphs.Globe, "方正字库官网", "搜索「方正小标宋简体」，个人非商业使用可免费下载；商用请在官网购买授权。",
            Btn("打开官网", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("https://www.foundertype.com/"))));
    }

    protected override Task OnFirstShownAsync() { Load(); return Task.CompletedTask; }

    private void Load()
    {
        _list.Children.Clear();
        var installed = V16Services.InstalledFamilies();
        var mapped = V16Services.SubstitutesApplied();
        foreach (var f in V16Services.GovFonts)
        {
            var has = f.Families.Any(installed.Contains);
            Pill pill;
            if (has) pill = MakePill("已安装", PillTone.Success);
            else if (f.Substitute != null && mapped) pill = MakePill($"已映射到「{f.Substitute}」", PillTone.Info);
            else if (f.Substitute != null && installed.Contains(f.Substitute)) pill = MakePill($"可用「{f.Substitute}」代替", PillTone.Caution);
            else pill = MakePill("未安装", PillTone.Critical);
            var title = Row(Text(f.Name, Fs.Body, true, wrap: false), pill);
            _list.Children.Add(Card(Stack(title, Caption($"用途：{f.Use}。{f.Source}")), new Thickness(0, 0, 0, 8), new Thickness(16, 12, 16, 12)));
        }
    }

    private async Task InstallAsync()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "选择字体文件（可多选）", Filter = "字体文件 (*.ttf;*.otf;*.ttc)|*.ttf;*.otf;*.ttc", Multiselect = true };
        if (d.ShowDialog() != true) return;
        var msg = await V16Services.InstallFontFilesAsync(d.FileNames);
        await QuickToolsV15.TextResultAsync("安装字体", msg);
        Load();
    }
}

// ═══════════════════════════════ 应用兼容性、DPI 与显卡 ═══════════════════════════════

/// <summary>按应用设置高 DPI 缩放覆盖、兼容模式、以管理员运行、禁用全屏优化，以及按应用指定独显 / 集显。全部可撤销。</summary>
public sealed class AppCompatPage : ToolPage
{
    private readonly StackPanel _layers = new();
    private readonly StackPanel _gpus = new();
    private readonly TextBlock _gpuNames = Caption("");

    public AppCompatPage() : base("应用兼容性与显卡", Glyphs.Display, "某个软件界面模糊、太小、老程序打不开、游戏跑在集显上：按应用单独设置")
    {
        Add(Section("按应用的兼容性与 DPI 设置"));
        Add(Caption("与程序「属性 → 兼容性」里的选项相同（写在当前用户下）。界面模糊选「应用程序」，界面太小或错位选「系统（增强）」。"));
        Add(Card(Wrap(Btn("添加程序…", Glyphs.Add, AddLayerAsync, primary: true), Btn("清除自定义缩放", Glyphs.Undo, async () => Shell.Toast.Info("缩放", await V16Services.ResetCustomScalingAsync()))), padding: new Thickness(16, 12, 16, 12)));
        Add(_layers);
        Add(Section("按应用指定显卡"));
        Add(_gpuNames);
        Add(Card(Wrap(Btn("添加程序…", Glyphs.Add, AddGpuAsync, primary: true), Btn("系统显卡设置", Glyphs.Settings, () => ProcessRunner.ShellOpen("ms-settings:display-advancedgraphics"))), padding: new Thickness(16, 12, 16, 12)));
        Add(_gpus);
    }

    protected override Task OnFirstShownAsync() { Load(); return Task.CompletedTask; }

    private void Load()
    {
        _layers.Children.Clear();
        var layers = V16Services.ReadLayers();
        if (layers.Count == 0) _layers.Children.Add(Caption("还没有任何程序设置过兼容性。"));
        foreach (var l in layers)
        {
            var del = l.Machine ? (UIElement)MakePill("所有用户（只读）", PillTone.Neutral)
                : Btn("清除", Glyphs.Delete, async () => { await V16Services.SetLayerAsync(l.Exe, ""); Load(); });
            _layers.Children.Add(Row6(l.Exe, V16Services.FlagsText(l.Flags), del));
        }
        _gpus.Children.Clear();
        var names = V16Services.GpuNames();
        _gpuNames.Text = names.Count > 0 ? "本机显卡：" + string.Join("、", names) + (names.Count < 2 ? "（只有一块显卡时这里的设置没有效果）" : "") : "本机显卡：无法读取";
        var gpus = V16Services.ReadGpuPreferences().Where(g => !g.Exe.Equals("DirectXUserGlobalSettings", StringComparison.OrdinalIgnoreCase)).ToList();
        if (gpus.Count == 0) _gpus.Children.Add(Caption("还没有为任何程序指定显卡。设置后重新打开该程序生效。"));
        foreach (var g in gpus)
            _gpus.Children.Add(Row6(g.Exe, V16Services.GpuText(g.Preference), Btn("清除", Glyphs.Delete, async () => { await V16Services.SetGpuPreferenceAsync(g.Exe, -1); Load(); })));
    }

    private static Border Row6(string exe, string desc, UIElement right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = Text(System.IO.Path.GetFileName(exe), Fs.Body, true, wrap: false);
        g.Children.Add(Stack(t, Caption(desc), Caption(exe, false)));
        if (right is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return Card(g, new Thickness(0, 0, 0, 8), new Thickness(16, 12, 16, 12));
    }

    private static string? PickExe()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "选择程序（.exe）", Filter = "程序 (*.exe)|*.exe" };
        return d.ShowDialog() == true ? d.FileName : null;
    }

    private async Task AddLayerAsync()
    {
        var exe = PickExe();
        if (exe == null) return;
        var dpi = new ComboBox { MinWidth = 320 };
        foreach (var (t, v) in new[] { ("不覆盖 DPI 缩放", ""), ("应用程序（界面模糊时选这个）", "HIGHDPIAWARE"), ("系统（界面会模糊但大小正常）", "DPIUNAWARE"), ("系统（增强）（文字清晰，界面太小 / 错位时用）", "GDIDPISCALING DPIUNAWARE") })
            dpi.Items.Add(new ComboBoxItem { Content = t, Tag = v });
        dpi.SelectedIndex = 1;
        var admin = new CheckBox { Content = "以管理员身份运行此程序" };
        var win7 = new CheckBox { Content = "以兼容模式运行（Windows 7）" };
        var fso = new CheckBox { Content = "禁用全屏优化（部分老游戏全屏卡顿、黑屏时用）" };
        var panel = Stack(Caption(exe), Caption("高 DPI 缩放替代："), dpi, admin, win7, fso);
        if (await Shell.Dialogs.ShowAsync("兼容性设置", panel, "保存") != ContentDialogResult.Primary) return;
        var flags = new List<string>();
        if (admin.IsChecked == true) flags.Add("RUNASADMIN");
        if (win7.IsChecked == true) flags.Add("WIN7RTM");
        if (fso.IsChecked == true) flags.Add("DISABLEDXMAXIMIZEDWINDOWEDMODE");
        if (dpi.SelectedItem is ComboBoxItem { Tag: string dv } && dv.Length > 0) flags.Add(dv);
        await V16Services.SetLayerAsync(exe, string.Join(" ", flags));
        Shell.Toast.Success("兼容性设置", "已保存，重新打开该程序生效。可在操作历史撤销。");
        Load();
    }

    private async Task AddGpuAsync()
    {
        var exe = PickExe();
        if (exe == null) return;
        var box = new ComboBox { MinWidth = 300 };
        foreach (var (t, v) in new[] { ("高性能（独立显卡）", 2), ("节能（集成显卡）", 1), ("让 Windows 决定", 0) }) box.Items.Add(new ComboBoxItem { Content = t, Tag = v });
        box.SelectedIndex = 0;
        if (await Shell.Dialogs.ShowAsync("指定显卡", Stack(Caption(exe), box), "保存") != ContentDialogResult.Primary) return;
        await V16Services.SetGpuPreferenceAsync(exe, box.SelectedItem is ComboBoxItem { Tag: int p } ? p : 2);
        Shell.Toast.Success("指定显卡", "已保存，重新打开该程序生效。可在操作历史撤销。");
        Load();
    }
}

// ═══════════════════════════════ 顽固杀软卸载 ═══════════════════════════════

/// <summary>识别已装的杀毒软件，引导到厂商官网下载官方卸载工具（不内置任何卸载工具）。</summary>
public sealed class AvRemovalPage : ToolPage
{
    private readonly StackPanel _found = new();

    public AvRemovalPage() : base("顽固杀软卸载", Glyphs.Shield, "杀毒软件卸不干净、装新杀软提示冲突：先用软件自带卸载，失败时用厂商官方卸载工具")
    {
        Add(Info("说明", "本程序不内置任何厂商的卸载工具，只打开厂商官网的下载页面。官方工具一般要求重启电脑，重启后 Windows 自带的 Microsoft Defender 会自动接管防护。", InfoBarSeverity.Informational));
        Add(Section("本机登记的杀毒软件"));
        Add(_found);
        Add(Section("步骤"));
        Add(SettingRow(Glyphs.Delete, "第 1 步：正常卸载", "在「软件卸载」里卸载，并勾选「卸载后扫描残留」。", Btn("打开软件卸载", Glyphs.Go, () => Shell.Navigate(typeof(UninstallPage)))));
        Add(SettingRow(Glyphs.Warning, "第 2 步：卸载失败或残留时，用厂商官方卸载工具", "在下面找到对应厂商，打开官网页面下载工具，按官网说明运行。", null));
        foreach (var t in V16Services.AvTools)
            Add(SettingRow(Glyphs.Shield, t.Vendor, "官方工具：" + t.Tool, Btn("打开官网页面", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen(t.Url))));
        Add(Caption("国产安全软件请使用软件自带的卸载程序；卸载程序损坏时用「软件卸载 → 更多 → 强制删除」清除登记信息和残留。"));
    }

    protected override async Task OnFirstShownAsync()
    {
        _found.Children.Add(Caption("读取中…"));
        var list = await Task.Run(V16Services.RegisteredAntivirus);
        _found.Children.Clear();
        if (list.Count == 0) { _found.Children.Add(Caption("无法读取（安全中心接口不可用，或没有登记任何杀毒软件）。")); return; }
        foreach (var (name, on) in list)
        {
            var tool = V16Services.AvTools.FirstOrDefault(t => t.Match.Any(m => name.Contains(m, StringComparison.OrdinalIgnoreCase)));
            var right = tool != null ? Btn("官方卸载工具", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen(tool.Url)) : (UIElement)MakePill(on ? "实时防护开启" : "实时防护关闭", on ? PillTone.Success : PillTone.Neutral);
            _found.Children.Add(SettingRow(Glyphs.Shield, name, (on ? "实时防护：开启" : "实时防护：关闭") + (tool != null ? "。官方卸载工具：" + tool.Tool : ""), right));
        }
    }
}

// ═══════════════════════════════ U 盘启动盘（Ventoy） ═══════════════════════════════

/// <summary>
/// 用开源工具 Ventoy（GPLv3）制作 U 盘启动盘：从官方 GitHub 下载最新版并按官方 sha256.txt 校验，再启动 Ventoy2Disk。
/// 写盘由 Ventoy 自己完成（它也会二次确认）。附微软官方系统镜像下载入口。
/// </summary>
public sealed class BootUsbPage : ToolPage
{
    private readonly OperationConsole _console = new();
    private readonly StackPanel _disks = new();

    public BootUsbPage() : base("U 盘启动盘", Glyphs.Download, "用开源工具 Ventoy 制作启动 U 盘：做一次，以后把系统镜像（ISO）直接拷进 U 盘就能启动安装")
    {
        Add(Info("会清空 U 盘", "把 Ventoy 安装到 U 盘会清空 U 盘上的全部数据，请先备份。已经装好 Ventoy 的 U 盘，以后只需把 ISO 文件复制进去，不用重做。", InfoBarSeverity.Warning));
        Add(Section("第 1 步：插入 U 盘"));
        Add(Card(Wrap(Btn("刷新 U 盘列表", Glyphs.Refresh, LoadDisksAsync)), padding: new Thickness(16, 12, 16, 12)));
        Add(_disks);
        Add(Section("第 2 步：下载并运行 Ventoy"));
        Add(SettingRow(Glyphs.Download, "下载官方最新版 Ventoy 并打开",
            "从 Ventoy 官方 GitHub（github.com/ventoy/Ventoy）下载，用同一发布里的 sha256.txt 校验，不一致拒绝运行。在打开的 Ventoy2Disk 里选中你的 U 盘，点「安装」。",
            Btn("下载并打开", Glyphs.Play, RunVentoyAsync, primary: true)));
        Add(SettingRow(Glyphs.Globe, "Ventoy 官网", "GitHub 在国内下载慢时，可到官网下载页手动下载（同样请核对官网公布的 SHA-256）。",
            Btn("打开官网", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("https://www.ventoy.net/cn/download.html"))));
        Add(_console);
        Add(Section("第 3 步：下载系统镜像（微软官方）"));
        Add(SettingRow(Glyphs.Download, "Windows 11 镜像（ISO）", "微软官网「下载 Windows 11 磁盘映像（ISO）」。下载后直接复制到 Ventoy U 盘根目录。",
            Btn("微软官网", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("https://www.microsoft.com/zh-cn/software-download/windows11"))));
        Add(SettingRow(Glyphs.Download, "Windows 10 镜像 / 媒体创建工具", "在 Windows 电脑上打开时，微软官网提供「媒体创建工具」用来下载 ISO。",
            Btn("微软官网", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("https://www.microsoft.com/zh-cn/software-download/windows10"))));
    }

    protected override Task OnFirstShownAsync() => LoadDisksAsync();

    private async Task LoadDisksAsync()
    {
        _disks.Children.Clear();
        List<V16Services.UsbDisk> disks;
        try { disks = await V16Services.ListUsbDisksAsync(); }
        catch (Exception e) { _disks.Children.Add(Caption("无法读取 U 盘列表：" + e.Message)); return; }
        if (disks.Count == 0) { _disks.Children.Add(Caption("没有检测到 U 盘（移动硬盘若显示为 USB 也会列出）。插入后点「刷新 U 盘列表」。")); return; }
        foreach (var d in disks)
            _disks.Children.Add(SettingRow(Glyphs.HardDrive, $"磁盘 {d.Number}：{d.Model}", $"容量 {Bytes(d.Size)} · 分区表 {(d.Style.Length > 0 ? d.Style : "未初始化")}", null));
    }

    private async Task RunVentoyAsync()
    {
        if (_console.IsRunning) return;
        if (!await Shell.Dialogs.ConfirmAsync("制作启动 U 盘", "即将下载并打开 Ventoy。在 Ventoy 里点「安装」会清空所选 U 盘上的全部数据（Ventoy 会再确认两次）。\n\n请确认已备份 U 盘数据，并在 Ventoy 里仔细核对选中的是 U 盘而不是其他硬盘。继续吗？", "继续", danger: true)) return;
        var ct = _console.Begin("下载 Ventoy");
        try
        {
            var exe = await V16Services.PrepareVentoyAsync(l => Shell.RunOnUi(() => _console.Append(l)), ct);
            ProcessRunner.ShellOpen(exe);
            HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = "打开 Ventoy 制作启动 U 盘", FromLabel = "—", ToLabel = "由 Ventoy 写盘（不可撤销）" });
            _console.End(true, "已打开 Ventoy2Disk：在「设备」里选中 U 盘，点「安装」。");
        }
        catch (OperationCanceledException) { _console.End(false, "已取消"); }
        catch (Exception e) { _console.End(false, e.Message); }
    }
}

// ═══════════════════════════════ 磁盘分区一览（只读） ═══════════════════════════════

/// <summary>磁盘与分区一览：分区表、文件系统、容量、4K 对齐检测。只读；调整分区、格式化等高风险操作请用专业工具。</summary>
public sealed class DiskPartitionsPage : ToolPage
{
    private readonly StackPanel _host = new();

    public DiskPartitionsPage() : base("磁盘分区一览", Glyphs.HardDrive, "每块硬盘的分区表（GPT / MBR）、各分区的文件系统、容量与 4K 对齐情况（只读）")
    {
        Header.Content = Row(Btn("刷新", Glyphs.Refresh, LoadAsync), Btn("磁盘管理", Glyphs.Settings, () => ProcessRunner.ShellOpen("diskmgmt.msc")));
        Add(_host);
        Add(Caption("4K 对齐：分区起始位置是 4096 字节的整数倍。固态硬盘没有对齐会明显变慢、影响寿命；Windows 7 以后的系统分区默认都是 1 MB 对齐。调整分区、无损对齐、数据恢复属于高风险操作，本程序不做，请使用 DiskGenius 等专业工具（diskgenius.cn）并提前备份。"));
    }

    protected override Task OnFirstShownAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        _host.Children.Clear();
        _host.Children.Add(Skeleton.CardList(2));
        List<V16Services.DiskInfo> disks;
        try { disks = await V16Services.ReadDisksAsync(); }
        catch (Exception e) { _host.Children.Clear(); _host.Children.Add(new EmptyState { Glyph = Glyphs.Error, Title = "无法读取", Description = e.Message }); return; }
        _host.Children.Clear();
        foreach (var d in disks)
        {
            var media = d.Media switch { "SSD" => "固态硬盘", "HDD" => "机械硬盘", "" or "Unspecified" => "类型无法读取", _ => d.Media };
            var head = Row(Text($"磁盘 {d.Number}：{d.Model}", Fs.Subtitle, true, wrap: false), MakePill(d.Style.Length > 0 ? d.Style : "未初始化", PillTone.Info), MakePill(media, PillTone.Neutral),
                MakePill(d.Health is "Healthy" ? "健康" : d.Health.Length > 0 ? d.Health : "健康状态无法读取", d.Health is "Healthy" ? PillTone.Success : PillTone.Caution));
            var body = Stack(head, Caption($"总容量 {Bytes(d.Size)} · 接口 {d.Bus}"));
            foreach (var p in d.Parts)
            {
                var name = p.Letter.Length > 0 ? $"{p.Letter}:" : TypeName(p.Type);
                var align = p.Aligned1M ? "1 MB 对齐" : p.Aligned4K ? "4K 对齐" : "未 4K 对齐";
                var used = p.Size > 0 && p.Free > 0 ? $" · 可用 {Bytes(p.Free)}" : "";
                var line = Row(Text($"{name} {p.Label}", Fs.BodySmall, true, wrap: false),
                    MakePill(align, p.Aligned4K ? PillTone.Success : PillTone.Critical));
                line.Margin = new Thickness(0, 12, 0, 0);
                body.Children.Add(line);
                body.Children.Add(Caption($"分区 {p.Number} · {(p.FileSystem.Length > 0 ? p.FileSystem : "无文件系统 / 无法读取")} · {Bytes(p.Size)}{used} · 起始位置 {p.Offset:N0} 字节"));
            }
            _host.Children.Add(Card(body, new Thickness(0, 0, 0, 8), new Thickness(16, 12, 16, 12)));
        }
    }

    private static string TypeName(string t) => t switch
    {
        "System" => "EFI 系统分区", "Reserved" => "MSR 保留分区", "Recovery" => "恢复分区", "Basic" => "数据分区（无盘符）", "IFS" => "数据分区（无盘符）", _ => t.Length > 0 ? t : "分区",
    };
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>磁盘概况：物理磁盘健康、可靠性计数器、分区布局（只读）。</summary>
public sealed class DisksPage : ToolPage
{
    private readonly ContentControl _host = Host(Skeleton.CardList(3, 120));

    public DisksPage() : base("硬盘健康", Glyphs.HardDrive, "查看物理磁盘的健康状态、温度、通电时间、可靠性计数器与分区布局（只读，不会修改分区）",
        Btn("刷新", Glyphs.Refresh, () => { }))
    {
        if (((PageHeader)Root.Children[0]).Content is Wpf.Ui.Controls.Button b) b.Click += async (_, _) => await LoadAsync();
        Add(_host);
    }

    protected override Task OnFirstShownAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        _host.Content = Skeleton.CardList(3, 120);
        try
        {
            var snap = await DiskToolsService.LoadDisksAsync();
            var root = new StackPanel();
            root.Children.Add(Section("物理磁盘"));
            if (snap.Physical.Count == 0) root.Children.Add(Caption("无法读取物理磁盘信息（存储管理接口不可用）。"));
            foreach (var p in snap.Physical) root.Children.Add(PhysicalCard(p));

            root.Children.Add(Section("磁盘与分区"));
            foreach (var d in snap.Disks.OrderBy(d => d.Number))
                root.Children.Add(DiskCard(d, snap.Partitions.Where(x => x.Disk == d.Number).OrderBy(x => x.Num).ToList()));
            root.Children.Add(Caption("说明：健康状态、温度、通电时间等来自 Windows 存储管理接口（Get-PhysicalDisk / Get-StorageReliabilityCounter）。" +
                                      "部分硬盘或 USB 转接盒不向 Windows 报告这些数据，此时显示「无法读取」。"));
            _host.Content = root;
            FadeIn(root);
        }
        catch (Exception e)
        {
            _host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "读取失败", Description = e.Message };
        }
    }

    private static string Num(double? v, string unit) => v is { } x ? $"{x:0}{unit}" : "无法读取";

    private static Border PhysicalCard(PhysicalDiskInfo p)
    {
        var tone = p.Health switch { "Healthy" => PillTone.Success, "Warning" => PillTone.Caution, "Unhealthy" => PillTone.Critical, _ => PillTone.Neutral };
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(IconTile(p.Media == "SSD" ? Glyphs.Ram : Glyphs.HardDrive, 44));
        var t = Stack(Text(p.Name, Fs.Subtitle, true), Caption($"{p.MediaText} · {p.Bus} 接口 · {Bytes(p.Size)}" + (string.IsNullOrWhiteSpace(p.Firmware) ? "" : $" · 固件 {p.Firmware}")));
        t.Margin = new Thickness(16, 0, 16, 0);
        Grid.SetColumn(t, 1);
        head.Children.Add(t);
        var pill = new Pill { Text = "健康状态：" + p.HealthText, Tone = tone };
        Grid.SetColumn(pill, 2);
        head.Children.Add(pill);

        UIElement Cell(string k, string v) => Stack(Caption(k), Text(v, Fs.Subtitle, true));
        var cells = Cols(6,
            Cell("当前温度", p.TempText),
            Cell("最高温度", p.TempMax is > 0 ? $"{p.TempMax:0} °C" : "无法读取"),
            Cell("通电时间", p.PowerOnHours is { } h ? $"{h:0} 小时" : "无法读取"),
            Cell("磨损程度", p.Wear is { } w ? $"{w:0}%" : "无法读取"),
            Cell("读取错误", Num(p.ReadErrors, " 次")),
            Cell("写入错误", Num(p.WriteErrors, " 次")));
        cells.Margin = new Thickness(0, 16, 0, 0);
        var body = Stack(head, cells);
        if (!string.IsNullOrWhiteSpace(p.Op) && p.Op != "OK") body.Children.Add(Caption("运行状态：" + p.Op));
        return Card(body, padding: new Thickness(24, 16, 24, 16));
    }

    private static Border DiskCard(DiskInfoDto d, List<PartitionDto> parts)
    {
        var body = new StackPanel();
        var style = d.Style switch { "GPT" => "GPT 分区表", "MBR" => "MBR 分区表", "RAW" => "未初始化", _ => d.Style };
        body.Children.Add(Row(Text($"磁盘 {d.Number}：{d.Name}", Fs.Body, true), new Pill { Text = style, Margin = new Thickness(8, 0, 0, 0) },
            d.Boot ? new Pill { Text = "启动盘", Tone = PillTone.Accent, Margin = new Thickness(8, 0, 0, 0) } : new TextBlock()));
        body.Children.Add(Caption($"容量 {Bytes(d.Size)} · {parts.Count} 个分区"));

        // 分区布局条（按容量比例）
        var bar = new Grid { Height = 28, Margin = new Thickness(0, 12, 0, 8) };
        var total = Math.Max(1, d.Size);
        foreach (var p in parts)
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(p.Size * 1000.0 / total, 6), GridUnitType.Star) });
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var seg = new Border { Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0), CornerRadius = new CornerRadius(4), ToolTip = $"{p.LetterText} {p.TypeText} {Bytes(p.Size)}" };
            seg.SetResourceReference(Border.BackgroundProperty, p.LetterText.Length > 0 ? "AccentFillColorDefaultBrush" : "ControlStrongFillColorDefaultBrush");
            seg.Child = new TextBlock { Text = p.LetterText, Foreground = Brushes.White, FontSize = Fs.Caption, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(seg, i);
            bar.Children.Add(seg);
        }
        if (parts.Count > 0) body.Children.Add(bar);

        foreach (var p in parts)
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            var label = p.LetterText.Length > 0 ? $"{p.LetterText} {(string.IsNullOrWhiteSpace(p.Label) ? "本地磁盘" : p.Label)}" : $"分区 {p.Num}";
            g.Children.Add(Stack(Text(label, Fs.BodySmall, true), Caption($"{p.TypeText}{(string.IsNullOrEmpty(p.Fs) ? "" : " · " + p.Fs)}")));
            if (p.Free is { } free && p.Size > 0)
            {
                var used = p.Size - free;
                var pct = used * 100.0 / p.Size;
                var usage = UsageBar(pct, free * 10 < p.Size, 8);
                usage.VerticalAlignment = VerticalAlignment.Center;
                usage.Margin = new Thickness(8, 0, 16, 0);
                System.Windows.Controls.Grid.SetColumn(usage, 1);
                g.Children.Add(usage);
                var txt = Caption($"已用 {Bytes(used)} / {Bytes(p.Size)}（{pct:0}%）");
                txt.VerticalAlignment = VerticalAlignment.Center;
                System.Windows.Controls.Grid.SetColumn(txt, 2);
                g.Children.Add(txt);
            }
            else
            {
                var txt = Caption($"{Bytes(p.Size)}（无文件系统信息）");
                System.Windows.Controls.Grid.SetColumn(txt, 2);
                g.Children.Add(txt);
            }
            body.Children.Add(g);
        }
        return Card(body, padding: new Thickness(24, 16, 24, 16));
    }
}

/// <summary>空间分析：大文件查找 + 文件夹占用分析（可逐级进入）。</summary>
public sealed class SpaceAnalyzerPage : ToolPage
{
    private readonly ComboBox _drive = new() { MinWidth = 220, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ContentControl _host = Host();
    private readonly TextBlock _status = Caption("");
    private CancellationTokenSource? _cts;
    private string _current = "";
    private readonly Stack<string> _back = new();

    public SpaceAnalyzerPage() : base("空间分析", Glyphs.Sort, "找出占用空间最多的文件和文件夹，帮你决定该清理什么（只读，删除需要你确认并移入回收站）")
    {
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable))
            _drive.Items.Add(d.RootDirectory.FullName);
        if (_drive.Items.Count > 0) _drive.SelectedIndex = 0;
        Add(Card(Wrap(
            _drive,
            Btn("选择文件夹…", Glyphs.FolderOpen, PickFolder),
            Btn("分析文件夹占用", Glyphs.Sort, () => AnalyzeFoldersAsync(RootPath(), true), primary: true),
            Btn("查找最大的 200 个文件", Glyphs.Search, FindLargeAsync),
            Btn("停止", Glyphs.Stop, () => _cts?.Cancel())), padding: new Thickness(16, 12, 16, 12)));
        Add(_status);
        Add(_host);
        _host.Content = new EmptyState { Glyph = Glyphs.Sort, Title = "选择磁盘或文件夹开始分析", Description = "整盘分析可能需要几十秒到几分钟。系统保护的文件夹会自动跳过。" };
    }

    private string RootPath() => _drive.SelectedItem as string ?? "C:\\";

    private void PickFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "选择要分析的文件夹" };
        if (dlg.ShowDialog() != true) return;
        if (!_drive.Items.Contains(dlg.FolderName)) _drive.Items.Add(dlg.FolderName);
        _drive.SelectedItem = dlg.FolderName;
    }

    private CancellationToken NewToken()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        return _cts.Token;
    }

    private async Task AnalyzeFoldersAsync(string folder, bool reset)
    {
        var ct = NewToken();
        if (reset) _back.Clear();
        _current = folder;
        _host.Content = Skeleton.CardList(5, 48);
        var progress = new Progress<string>(s => _status.Text = "正在统计：" + s);
        try
        {
            var list = await DiskToolsService.FolderSizesAsync(folder, progress, ct);
            var total = Math.Max(1, list.Sum(l => l.Size));
            _status.Text = $"「{folder}」共 {Bytes(list.Sum(l => l.Size))}，{list.Count} 项（实测，无权限的文件夹已跳过）";
            var panel = new StackPanel();
            if (_back.Count > 0)
                panel.Children.Add(Btn("返回上一级", Glyphs.Undo, () => AnalyzeFoldersAsync(_back.Pop(), false)));
            foreach (var f in list.Take(200))
            {
                var pct = f.Size * 100.0 / total;
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(Stack(Row(Glyph(f.IsFilesBucket ? Glyphs.Copy : Glyphs.Folder, 14), Gap(Text(f.Name, Fs.BodySmall, true, wrap: false), Sp.S2)), UsageBar(pct, false, 6), Caption($"{f.Files} 个文件")));
                var size = Stack(Text(Bytes(f.Size), Fs.Body, true), Caption($"{pct:0.0}%"));
                size.HorizontalAlignment = HorizontalAlignment.Right;
                size.Margin = new Thickness(16, 0, 8, 0);
                System.Windows.Controls.Grid.SetColumn(size, 1);
                g.Children.Add(size);
                var ops = Row(
                    Btn("进入", Glyphs.ChevronRight, () => { _back.Push(_current); return AnalyzeFoldersAsync(f.Path, false); }),
                    Btn("打开", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("explorer.exe", ProcessRunner.QuoteArg(f.Path))));
                if (f.IsFilesBucket) ((UIElement)ops.Children[0]).Visibility = Visibility.Collapsed;
                System.Windows.Controls.Grid.SetColumn(ops, 2);
                g.Children.Add(ops);
                panel.Children.Add(Card(g, new Thickness(0, 4, 0, 0), new Thickness(16, 12, 12, 12)));
            }
            _host.Content = panel;
            FadeIn(panel);
        }
        catch (OperationCanceledException) { _status.Text = "已停止。"; _host.Content = new EmptyState { Glyph = Glyphs.Stop, Title = "已停止", Description = "可以重新开始。" }; }
        catch (Exception e) { _host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "分析失败", Description = e.Message }; }
    }

    private async Task FindLargeAsync()
    {
        var ct = NewToken();
        var root = RootPath();
        _host.Content = Skeleton.CardList(5, 48);
        var progress = new Progress<(int Count, string Current)>(p => _status.Text = $"已扫描 {p.Count} 个文件… {p.Current}");
        try
        {
            var list = await DiskToolsService.FindLargestAsync(root, 200, 1024 * 1024, progress, ct);
            _status.Text = $"「{root}」中最大的 {list.Count} 个文件（≥1 MB，实测）";
            var panel = new StackPanel();
            foreach (var f in list)
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(Stack(Text(f.Name, Fs.BodySmall, true, wrap: false), Caption(f.Folder, false), Caption("修改于 " + (f.Modified == DateTime.MinValue ? "未知" : f.Modified.ToString("yyyy-MM-dd")))));
                var size = Text(Bytes(f.Size), Fs.Body, true);
                size.HorizontalAlignment = HorizontalAlignment.Right;
                size.VerticalAlignment = VerticalAlignment.Center;
                size.Margin = new Thickness(0, 0, 12, 0);
                System.Windows.Controls.Grid.SetColumn(size, 1);
                g.Children.Add(size);
                Border? card = null;
                var ops = Row(
                    Btn("定位", Glyphs.FolderOpen, () => ProcessRunner.ShellOpen("explorer.exe", "/select," + ProcessRunner.QuoteArg(f.Path))),
                    Btn("删除", Glyphs.Delete, async () =>
                    {
                        if (!await Shell.Dialogs.ConfirmAsync("删除文件", $"将把以下文件移入回收站：\n{f.Path}\n（{Bytes(f.Size)}）", "移入回收站", danger: true)) return;
                        DiskToolsService.Recycle(new[] { f.Path });
                        if (!File.Exists(f.Path)) { panel.Children.Remove(card); Shell.Toast.Success("已删除", "文件已移入回收站"); }
                        else Shell.Toast.Error("删除失败", "文件可能正在使用或受系统保护。");
                    }));
                System.Windows.Controls.Grid.SetColumn(ops, 2);
                g.Children.Add(ops);
                card = Card(g, new Thickness(0, 4, 0, 0), new Thickness(16, 12, 12, 12));
                panel.Children.Add(card);
            }
            _host.Content = list.Count == 0 ? new EmptyState { Glyph = Glyphs.Completed, Title = "没有找到大于 1 MB 的文件" } : panel;
        }
        catch (OperationCanceledException) { _status.Text = "已停止。"; _host.Content = new EmptyState { Glyph = Glyphs.Stop, Title = "已停止", Description = "可以重新开始。" }; }
        catch (Exception e) { _host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "扫描失败", Description = e.Message }; }
    }
}

/// <summary>重复文件查找。</summary>
public sealed class DuplicatesPage : ToolPage
{
    private readonly ContentControl _host = Host();
    private readonly TextBlock _status = Caption("");
    private readonly ComboBox _min = new() { MinWidth = 140, Margin = new Thickness(0, 0, 8, 0) };
    private string _folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private readonly TextBlock _folderText = Text("", Fs.BodySmall, true);
    private CancellationTokenSource? _cts;
    private List<(DuplicateGroup Group, List<(FileEntry File, System.Windows.Controls.CheckBox Box)> Items)> _rows = new();
    private readonly Wpf.Ui.Controls.Button _delete;

    /// <summary>v1.11.0：没有结果或没有勾选时「删除勾选的文件」不可点。</summary>
    private void UpdateDeleteState() => _delete.IsEnabled = _rows.Any(r => r.Items.Any(i => i.Box.IsChecked == true));

    public DuplicatesPage() : base("重复文件", Glyphs.Copy, "按「大小 → 前 64KB 哈希 → 完整 SHA-256」三步比对，只有内容完全相同才算重复")
    {
        foreach (var s in new[] { "≥ 100 KB", "≥ 1 MB", "≥ 10 MB", "≥ 100 MB" }) _min.Items.Add(s);
        _min.SelectedIndex = 1;
        _folderText.Text = _folder;
        _delete = Btn("删除勾选的文件", Glyphs.Delete, DeleteAsync, danger: true);
        _delete.IsEnabled = false;
        Add(Card(Stack(
            Row(Caption("扫描位置："), _folderText),
            Wrap(Btn("选择文件夹…", Glyphs.FolderOpen, Pick), _min, Btn("开始查找", Glyphs.Search, ScanAsync, primary: true),
                Btn("停止", Glyphs.Stop, () => _cts?.Cancel()), _delete)),
            padding: new Thickness(16, 12, 16, 12)));
        ((FrameworkElement)((StackPanel)((Border)Root.Children[1]).Child).Children[1]).Margin = new Thickness(0, 8, 0, 0);
        Add(_status);
        Add(_host);
        _host.Content = new EmptyState { Glyph = Glyphs.Copy, Title = "选择文件夹后开始查找", Description = "每组默认保留最早的一份，其余勾选；删除的文件会移入回收站。" };
    }

    private void Pick()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "选择要查找重复文件的文件夹" };
        if (dlg.ShowDialog() == true) { _folder = dlg.FolderName; _folderText.Text = _folder; }
    }

    private long MinSize() => _min.SelectedIndex switch { 0 => 100 * 1024L, 2 => 10L << 20, 3 => 100L << 20, _ => 1L << 20 };

    private async Task ScanAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        _host.Content = Skeleton.CardList(4, 80);
        _rows = new();
        UpdateDeleteState();
        try
        {
            var groups = await DiskToolsService.FindDuplicatesAsync(_folder, MinSize(), new Progress<string>(s => _status.Text = s), _cts.Token);
            _status.Text = groups.Count == 0 ? "没有发现重复文件。" :
                $"发现 {groups.Count} 组重复文件，删除多余副本可释放 {Bytes(groups.Sum(g => g.Wasted))}（实测）";
            _rows = new();
            var panel = new StackPanel();
            foreach (var g in groups.Take(300))
            {
                var items = new List<(FileEntry, System.Windows.Controls.CheckBox)>();
                var body = Stack(Text($"{g.Files.Count} 个相同文件 · 每个 {Bytes(g.Size)} · 可释放 {Bytes(g.Wasted)}", Fs.BodySmall, true));
                for (var i = 0; i < g.Files.Count; i++)
                {
                    var f = g.Files[i];
                    var cb = new System.Windows.Controls.CheckBox
                    {
                        IsChecked = i > 0, MinWidth = 0, Margin = new Thickness(0, 8, 0, 0),
                        Content = $"{f.Path}　（修改于 {f.Modified:yyyy-MM-dd}）",
                    };
                    cb.Checked += (_, _) => UpdateDeleteState();
                    cb.Unchecked += (_, _) => UpdateDeleteState();
                    items.Add((f, cb));
                    body.Children.Add(cb);
                }
                _rows.Add((g, items));
                panel.Children.Add(Card(body, new Thickness(0, 4, 0, 4), new Thickness(16, 12, 16, 12)));
            }
            _host.Content = groups.Count == 0 ? new EmptyState { Glyph = Glyphs.Completed, Title = "没有发现重复文件" } : panel;
            UpdateDeleteState();
        }
        catch (OperationCanceledException) { _status.Text = "已停止。"; _host.Content = new EmptyState { Glyph = Glyphs.Stop, Title = "已停止", Description = "可以重新开始。" }; }
        catch (Exception e) { _host.Content = new EmptyState { Glyph = Glyphs.Error, Title = "查找失败", Description = e.Message }; }
    }

    private async Task DeleteAsync()
    {
        // 每组至少保留一份
        foreach (var (_, items) in _rows)
            if (items.All(i => i.Box.IsChecked == true)) { Shell.Toast.Warning("删除重复文件", "每组至少要保留一个文件，请取消勾选其中一个。"); return; }
        var chosen = _rows.SelectMany(r => r.Items).Where(i => i.Box.IsChecked == true).Select(i => i.File).ToList();
        if (chosen.Count == 0) return;
        if (!await Shell.Dialogs.ConfirmAsync("删除重复文件", $"将把 {chosen.Count} 个文件（共 {Bytes(chosen.Sum(c => c.Size))}）移入回收站。确定吗？", "移入回收站", danger: true)) return;
        await Task.Run(() => DiskToolsService.Recycle(chosen.Select(c => c.Path)));
        var left = chosen.Count(c => File.Exists(c.Path));
        Tweaks.HistoryService.Add(new Tweaks.HistoryEntry { Kind = "oneway", Title = $"删除重复文件 {chosen.Count - left} 个（已移入回收站）", FromLabel = "存在", ToLabel = "回收站" });
        Shell.Toast.Success("删除重复文件", $"已移入回收站 {chosen.Count - left} 个" + (left > 0 ? $"，{left} 个失败（可能正在使用）" : ""));
        await ScanAsync();
        // 按钮点击结束时会被统一恢复为可用，所以在它之后再按勾选情况设置一次
        _ = Dispatcher.BeginInvoke(new Action(UpdateDeleteState), System.Windows.Threading.DispatcherPriority.Background);
    }
}

/// <summary>文件粉碎。</summary>
public sealed class ShredderPage : ToolPage
{
    private readonly List<string> _paths = new();
    private readonly StackPanel _list = new();
    private readonly ComboBox _passes = new() { MinWidth = 160, Margin = new Thickness(0, 0, 8, 0) };
    private readonly OperationConsole _console = new();

    public ShredderPage() : base("文件粉碎", Glyphs.Delete, "用随机数据覆盖文件内容后再删除，普通恢复软件无法找回")
    {
        Add(Info("请注意", "粉碎后无法恢复，也不会进入回收站。在固态硬盘（SSD）上，由于磨损均衡、TRIM 与系统还原点 / 卷影副本的存在，无法保证 100% 不可恢复。", InfoBarSeverity.Warning));
        _passes.Items.Add("覆盖 1 次（推荐）");
        _passes.Items.Add("覆盖 3 次");
        _passes.SelectedIndex = 0;
        Add(Card(Wrap(Btn("添加文件…", Glyphs.Add, AddFiles), Btn("添加文件夹…", Glyphs.FolderOpen, AddFolder), Btn("清空列表", Glyphs.Cancel, () => { _paths.Clear(); Render(); }),
            _passes, Btn("开始粉碎", Glyphs.Delete, ShredAsync, danger: true)), padding: new Thickness(16, 12, 16, 12)));
        Add(_console);
        Add(_list);
        Render();
    }

    private void AddFiles()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "选择要粉碎的文件" };
        if (dlg.ShowDialog() == true) { _paths.AddRange(dlg.FileNames.Except(_paths)); Render(); }
    }

    private void AddFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "选择要粉碎的文件夹（包括其中所有文件）" };
        if (dlg.ShowDialog() != true) return;
        var f = dlg.FolderName;
        var root = Path.GetPathRoot(f);
        if (string.Equals(root?.TrimEnd('\\'), f.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            f.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(f, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase))
        {
            Shell.Toast.Error("文件粉碎", "不能粉碎磁盘根目录、系统目录或整个用户目录。");
            return;
        }
        if (!_paths.Contains(f)) _paths.Add(f);
        Render();
    }

    private void Render()
    {
        _list.Children.Clear();
        if (_paths.Count == 0)
        {
            _list.Children.Add(new EmptyState { Glyph = Glyphs.Delete, Title = "还没有添加文件", Description = "添加要彻底删除的文件或文件夹。" });
            return;
        }
        foreach (var p in _paths.ToList())
        {
            var isDir = Directory.Exists(p);
            _list.Children.Add(SettingRow(isDir ? Glyphs.Folder : Glyphs.Copy, Path.GetFileName(p.TrimEnd('\\')), p,
                Btn("移除", Glyphs.Cancel, () => { _paths.Remove(p); Render(); })));
        }
    }

    private async Task ShredAsync()
    {
        if (_paths.Count == 0 || _console.IsRunning) return;
        if (!await Shell.Dialogs.ConfirmAsync("确认粉碎", $"将永久粉碎 {_paths.Count} 项（文件夹包括其中全部文件），无法恢复！\n\n{string.Join("\n", _paths.Take(8))}{(_paths.Count > 8 ? "\n…" : "")}", "永久粉碎", danger: true)) return;
        var passes = _passes.SelectedIndex == 1 ? 3 : 1;
        var ct = _console.Begin("文件粉碎");
        try
        {
            var (ok, errors) = await DiskToolsService.ShredAsync(_paths.ToList(), passes, new Progress<string>(_console.Append), ct);
            foreach (var e in errors) _console.Append("失败：" + e);
            _console.End(errors.Count == 0, $"已粉碎 {ok} 个文件" + (errors.Count > 0 ? $"，{errors.Count} 项失败" : ""));
            Tweaks.HistoryService.Add(new Tweaks.HistoryEntry { Kind = "oneway", Title = $"文件粉碎 {ok} 个文件", FromLabel = "存在", ToLabel = "已粉碎" });
            _paths.RemoveAll(p => !File.Exists(p) && !Directory.Exists(p));
            Render();
        }
        catch (OperationCanceledException) { _console.End(false, "已取消（已处理的文件无法恢复）"); }
        catch (Exception e) { _console.End(false, e.Message); }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Wpf.Ui.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using static YiWeiPCToolbox.Views.UiKit;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>
/// v1.7.0 系统管理器：进程 / 服务 / 计划任务 / 环境变量 四个标签页。
/// 列表一次最多画 150 行（其余用搜索缩小），避免几百个卡片拖慢界面。
/// </summary>
public sealed class SystemManagerPage : ToolPage
{
    private const int MaxRows = 150;
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
    private readonly ContentControl _body = new();
    private readonly List<Button> _tabButtons = new();
    private int _tab = -1;

    // 进程
    private List<ProcRow> _procs = new();
    private readonly Dictionary<string, SignInfo> _signs = new(StringComparer.OrdinalIgnoreCase);
    private TextBox? _procFilter;
    private System.Windows.Controls.ComboBox? _procSort;
    private readonly StackPanel _procList = new();
    private readonly TextBlock _procSummary = Caption("");

    // 服务
    private List<SvcRow> _svcs = new();
    private TextBox? _svcFilter;
    private System.Windows.Controls.ComboBox? _svcScope;
    private readonly StackPanel _svcList = new();
    private readonly TextBlock _svcSummary = Caption("");

    // 计划任务
    private List<TaskRow> _tasks = new();
    private TextBox? _taskFilter;
    private CheckBox? _taskShowMs;
    private readonly StackPanel _taskList = new();
    private readonly TextBlock _taskSummary = Caption("");

    // 环境变量
    private readonly StackPanel _envList = new();

    private static readonly string[] TabNames = { "进程", "服务", "计划任务", "环境变量" };

    public SystemManagerPage() : base("系统管理器", Glyphs.Manage, "查看和管理正在运行的进程、全部服务、计划任务和环境变量。改动都会记入操作历史，能撤销的都可以撤销。")
    {
        SystemManagerService.EnsureRegistered();
        for (var i = 0; i < TabNames.Length; i++)
        {
            var idx = i;
            var b = new Button { Content = TabNames[i], Margin = new Thickness(0, 0, 8, 0), MinWidth = 88 };
            b.Click += async (_, _) => await ShowTabAsync(idx);
            _tabButtons.Add(b);
            _tabs.Children.Add(b);
        }
        Add(_tabs);
        Add(_body);
    }

    protected override Task OnFirstShownAsync() => ShowTabAsync(0);

    private async Task ShowTabAsync(int idx)
    {
        if (idx == _tab) return;
        _tab = idx;
        for (var i = 0; i < _tabButtons.Count; i++)
            _tabButtons[i].Appearance = i == idx ? ControlAppearance.Primary : ControlAppearance.Secondary;
        try
        {
            switch (idx)
            {
                case 0: _body.Content = BuildProcTab(); await LoadProcsAsync(); break;
                case 1: _body.Content = BuildSvcTab(); await LoadSvcsAsync(); break;
                case 2: _body.Content = BuildTaskTab(); await LoadTasksAsync(); break;
                default: _body.Content = BuildEnvTab(); RenderEnv(); break;
            }
        }
        catch (Exception e) { Shell.ShowError(TabNames[idx], e); }
    }

    private static Grid ToolbarGrid(FrameworkElement search, params FrameworkElement[] right)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        search.Margin = new Thickness(0, 0, 8, 0);
        search.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(search);
        var r = Row(right.Cast<UIElement>().ToArray());
        r.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(r, 1);
        g.Children.Add(r);
        return g;
    }

    private static Border ListRow(UIElement left, params UIElement[] right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(left);
        var r = Row(right);
        r.VerticalAlignment = VerticalAlignment.Center;
        r.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(r, 1);
        g.Children.Add(r);
        return Card(g, new Thickness(0, 0, 0, 8), new Thickness(16, 12, 16, 12));
    }

    private static Button SmallBtn(string text, Func<Task> onClick, bool danger = false)
    {
        var b = Btn(text, null, onClick, danger: danger);
        b.Margin = new Thickness(8, 0, 0, 0);
        return b;
    }

    private static TextBlock Metric(string value, string caption, double width)
    {
        var t = Text(value, Fs.BodySmall, true, wrap: false);
        t.Width = width;
        t.TextAlignment = TextAlignment.Right;
        t.ToolTip = caption;
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    private static void Loading(Panel host, string what)
    {
        host.Children.Clear();
        host.Children.Add(Skeleton.CardList(5));
        host.Children.Add(Caption($"正在读取{what}…"));
    }

    // ───────────────────────────── 进程 ─────────────────────────────

    private UIElement BuildProcTab()
    {
        _procFilter = Search("按名称、描述或路径筛选…", _ => RenderProcs());
        _procSort = new System.Windows.Controls.ComboBox { MinWidth = 120, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var s in new[] { "按内存排序", "按 CPU 排序", "按名称排序" }) _procSort.Items.Add(s);
        _procSort.SelectedIndex = 0;
        _procSort.SelectionChanged += (_, _) => RenderProcs();
        var bar = ToolbarGrid(_procFilter, _procSort,
            Btn("刷新", Glyphs.Refresh, LoadProcsAsync),
            Btn("检查签名", Glyphs.Shield, CheckProcSignsAsync));
        _procFilter.Margin = new Thickness(0, 0, 8, 0);
        return Stack(bar, _procSummary, _procList);
    }

    private async Task LoadProcsAsync()
    {
        Loading(_procList, "进程（采样 1 秒 CPU 占用）");
        _procs = await SystemManagerService.LoadProcessesAsync();
        RenderProcs();
    }

    private void RenderProcs()
    {
        if (_procFilter == null || _procSort == null) return;
        var q = _procFilter.Text?.Trim() ?? "";
        IEnumerable<ProcRow> src = _procs;
        if (q.Length > 0)
            src = src.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Desc.Contains(q, StringComparison.OrdinalIgnoreCase)
                                 || p.Path.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Pid.ToString() == q || Pinyin.Match(p.Desc, q));
        src = _procSort.SelectedIndex switch
        {
            1 => src.OrderByDescending(p => p.Cpu),
            2 => src.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            _ => src.OrderByDescending(p => p.WorkingSet),
        };
        var rows = src.ToList();
        var mem = _procs.Sum(p => p.WorkingSet);
        _procSummary.Text = $"共 {_procs.Count} 个进程，工作集内存合计 {Bytes(mem)}。CPU 为 1 秒内的平均占用；「—」表示受保护进程读不到。" +
                            (rows.Count > MaxRows ? $"这里显示前 {MaxRows} 个，其余请用搜索。" : "");
        _procSummary.Margin = new Thickness(0, 0, 0, 8);
        _procList.Children.Clear();
        if (rows.Count == 0)
        {
            _procList.Children.Add(new EmptyState { Glyph = Glyphs.Search, Title = "没有匹配的进程", Description = "换个关键词试试。" });
            return;
        }
        foreach (var p in rows.Take(MaxRows))
        {
            var title = Row(Text(p.Desc.Length > 0 ? p.Desc : p.Name, Fs.Body, true, wrap: false));
            if (p.Desc.Length > 0 && !p.Desc.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) title.Children.Add(MakePill(p.Name, PillTone.Neutral));
            if (SystemManagerService.IsCritical(p)) title.Children.Add(MakePill("系统关键", PillTone.Info));
            if (p.Path.Length > 0 && _signs.TryGetValue(p.Path, out var si)) title.Children.Add(MakePill(si.Text, si.Tone));
            var left = Stack(title, Caption($"PID {p.Pid}　{(p.Path.Length > 0 ? p.Path : "路径：无法读取")}", false));
            var row = p;
            var kill = SmallBtn("结束", () => KillAsync(row), danger: true);
            kill.IsEnabled = !SystemManagerService.IsCritical(p);
            var open = SmallBtn("位置", () => { SystemManagerService.OpenFolder(row.Path); return Task.CompletedTask; });
            open.IsEnabled = p.Path.Length > 0;
            _procList.Children.Add(ListRow(left, Metric(p.CpuText, "CPU 占用", 56), Metric(p.MemText, "内存（工作集）", 80), open, kill));
        }
    }

    private async Task CheckProcSignsAsync()
    {
        var paths = _procs.Select(p => p.Path).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (paths.Count == 0) return;
        Shell.Toast.Info("检查签名", $"正在检查 {paths.Count} 个程序文件的数字签名…");
        var res = await Authenticode.CheckAsync(paths);
        foreach (var (k, v) in res) _signs[k] = v;
        RenderProcs();
        var bad = res.Values.Count(v => v.State is SignState.Unsigned or SignState.Invalid);
        Shell.Toast.Success("检查签名", bad == 0 ? "全部程序都有有效签名。" : $"有 {bad} 个程序未签名或签名无效（不一定是病毒，很多小工具本来就没签名），已在列表中标出。");
    }

    private async Task KillAsync(ProcRow p)
    {
        var tree = new CheckBox { Content = "同时结束它启动的子进程", Margin = new Thickness(0, 12, 0, 0) };
        var body = Stack(Text($"确定要结束「{(p.Desc.Length > 0 ? p.Desc : p.Name)}」（{p.Name}，PID {p.Pid}）吗？", Fs.Body),
            Caption("它没保存的内容会丢失。结束进程无法撤销，只会记在操作历史里。"), tree);
        if (await Shell.Dialogs.ShowAsync("结束进程", body, "结束进程") != ContentDialogResult.Primary) return;
        await SystemManagerService.KillAsync(p, tree.IsChecked == true);
        Shell.Toast.Success("结束进程", $"已结束「{p.Name}」。");
        _procs.Remove(p);
        RenderProcs();
    }

    // ───────────────────────────── 服务 ─────────────────────────────

    private UIElement BuildSvcTab()
    {
        _svcFilter = Search("按名称、服务名或说明筛选…", _ => RenderSvcs());
        _svcScope = new System.Windows.Controls.ComboBox { MinWidth = 130, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var s in new[] { "全部服务", "只看第三方", "正在运行", "自动启动", "已禁用" }) _svcScope.Items.Add(s);
        _svcScope.SelectedIndex = 1;
        _svcScope.SelectionChanged += (_, _) => RenderSvcs();
        var bar = ToolbarGrid(_svcFilter, _svcScope, Btn("刷新", Glyphs.Refresh, LoadSvcsAsync));
        _svcFilter.Margin = new Thickness(0, 0, 8, 0);
        return Stack(Info("提示", "不认识的服务不要停止或禁用。按用途给出建议的常用服务在「优化加速 → 服务优化」。这里的修改都能在操作历史撤销。"), bar, _svcSummary, _svcList);
    }

    private async Task LoadSvcsAsync()
    {
        Loading(_svcList, "服务");
        _svcs = await SystemManagerService.LoadServicesAsync();
        RenderSvcs();
    }

    private void RenderSvcs()
    {
        if (_svcFilter == null || _svcScope == null) return;
        var q = _svcFilter.Text?.Trim() ?? "";
        IEnumerable<SvcRow> src = _svcScope.SelectedIndex switch
        {
            1 => _svcs.Where(s => s.ThirdParty),
            2 => _svcs.Where(s => s.Status == "正在运行"),
            3 => _svcs.Where(s => s.Mode is StartMode.Auto or StartMode.DelayedAuto),
            4 => _svcs.Where(s => s.Mode == StartMode.Disabled),
            _ => _svcs,
        };
        if (q.Length > 0)
            src = src.Where(s => s.Display.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                 || s.Desc.Contains(q, StringComparison.OrdinalIgnoreCase) || Pinyin.Match(s.Display, q));
        var rows = src.ToList();
        _svcSummary.Text = $"共 {_svcs.Count} 个服务，其中第三方 {_svcs.Count(s => s.ThirdParty)} 个、正在运行 {_svcs.Count(s => s.Status == "正在运行")} 个。" +
                           (rows.Count > MaxRows ? $"这里显示前 {MaxRows} 个，其余请用搜索。" : "");
        _svcSummary.Margin = new Thickness(0, 0, 0, 8);
        _svcList.Children.Clear();
        if (rows.Count == 0)
        {
            _svcList.Children.Add(new EmptyState { Glyph = Glyphs.Search, Title = "没有匹配的服务", Description = "换个关键词或筛选条件试试。" });
            return;
        }
        foreach (var s in rows.Take(MaxRows))
        {
            var row = s;
            var title = Row(Text(s.Display, Fs.Body, true, wrap: false),
                MakePill(s.Status, s.Status == "正在运行" ? PillTone.Success : PillTone.Neutral));
            if (s.ThirdParty) title.Children.Add(MakePill("第三方", PillTone.Info));
            var left = Stack(title, Caption($"服务名 {s.Name}{(s.Desc.Length > 0 ? " · " + s.Desc : "")}", false));
            left.ToolTip = s.ImagePath.Length > 0 ? s.ImagePath : null;
            var mode = new System.Windows.Controls.ComboBox { MinWidth = 150, VerticalAlignment = VerticalAlignment.Center };
            foreach (var m in new[] { StartMode.Auto, StartMode.DelayedAuto, StartMode.Manual, StartMode.Disabled }) mode.Items.Add(ServiceOptimizer.ModeText(m));
            mode.SelectedIndex = s.Mode switch { StartMode.Auto => 0, StartMode.DelayedAuto => 1, StartMode.Manual => 2, StartMode.Disabled => 3, _ => -1 };
            if (mode.SelectedIndex < 0) mode.ToolTip = "启动类型：无法读取";
            var initial = mode.SelectedIndex;
            mode.SelectionChanged += async (_, _) =>
            {
                if (mode.SelectedIndex == initial || mode.SelectedIndex < 0) return;
                var target = ServiceOptimizer.ModeFromIndex(mode.SelectedIndex);
                try
                {
                    if (target == StartMode.Disabled && !await Shell.Dialogs.ConfirmAsync("禁用服务", $"禁用「{row.Display}」后，依赖它的功能将无法使用，直到重新启用。确定吗？（可在操作历史撤销）", "禁用", danger: true))
                    { mode.SelectedIndex = initial; return; }
                    mode.IsEnabled = false;
                    await SystemManagerService.SetStartModeAsync(row, target);
                    Shell.Toast.Success("服务", $"「{row.Display}」已改为{ServiceOptimizer.ModeText(target)}");
                    initial = mode.SelectedIndex;
                }
                catch (Exception e) { mode.SelectedIndex = initial; Shell.ShowError("修改启动类型", e); }
                finally { mode.IsEnabled = true; }
            };
            var running = s.Status == "正在运行";
            var act = running
                ? SmallBtn("停止", async () =>
                {
                    if (!await Shell.Dialogs.ConfirmAsync("停止服务", $"停止「{row.Display}」？依赖它的程序可能会出错。可在操作历史撤销（重新启动它）。", "停止", danger: true)) return;
                    await SystemManagerService.SetServiceRunningAsync(row, false);
                    await LoadSvcsAsync();
                }, danger: true)
                : SmallBtn("启动", async () => { await SystemManagerService.SetServiceRunningAsync(row, true); await LoadSvcsAsync(); });
            act.IsEnabled = running ? s.CanStop && !SystemManagerService.IsGuarded(s.Name) : s.Mode != StartMode.Disabled;
            if (SystemManagerService.IsGuarded(s.Name)) title.Children.Add(MakePill("受保护", PillTone.Info));
            _svcList.Children.Add(ListRow(left, mode, act));
        }
    }

    // ───────────────────────────── 计划任务 ─────────────────────────────

    private UIElement BuildTaskTab()
    {
        _taskFilter = Search("按名称、路径、作者或命令筛选…", _ => RenderTasks());
        _taskShowMs = new CheckBox { Content = "显示 Microsoft 任务", Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        _taskShowMs.Click += (_, _) => RenderTasks();
        var bar = ToolbarGrid(_taskFilter, _taskShowMs, Btn("刷新", Glyphs.Refresh, LoadTasksAsync), Btn("任务计划程序", Glyphs.OpenInNewWindow, () => ProcessRunner.ShellOpen("taskschd.msc")));
        _taskFilter.Margin = new Thickness(0, 0, 8, 0);
        return Stack(bar, _taskSummary, _taskList);
    }

    private async Task LoadTasksAsync()
    {
        Loading(_taskList, "计划任务");
        _tasks = await SystemManagerService.LoadTasksAsync();
        RenderTasks();
    }

    private void RenderTasks()
    {
        if (_taskFilter == null || _taskShowMs == null) return;
        var q = _taskFilter.Text?.Trim() ?? "";
        IEnumerable<TaskRow> src = _taskShowMs.IsChecked == true ? _tasks : _tasks.Where(t => !t.IsMicrosoft);
        if (q.Length > 0)
            src = src.Where(t => t.Path.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Author.Contains(q, StringComparison.OrdinalIgnoreCase)
                                 || t.Exec.Contains(q, StringComparison.OrdinalIgnoreCase) || Pinyin.Match(t.Name, q));
        var rows = src.ToList();
        _taskSummary.Text = $"共 {_tasks.Count} 个计划任务，其中非 Microsoft {_tasks.Count(t => !t.IsMicrosoft)} 个、已禁用 {_tasks.Count(t => !t.Enabled)} 个。" +
                            (rows.Count > MaxRows ? $"这里显示前 {MaxRows} 个，其余请用搜索。" : "");
        _taskSummary.Margin = new Thickness(0, 0, 0, 8);
        _taskList.Children.Clear();
        if (rows.Count == 0)
        {
            _taskList.Children.Add(new EmptyState { Glyph = Glyphs.Search, Title = "没有匹配的计划任务", Description = "换个关键词，或勾选「显示 Microsoft 任务」。" });
            return;
        }
        foreach (var t in rows.Take(MaxRows))
        {
            var row = t;
            var title = Row(Text(t.Name, Fs.Body, true, wrap: false), MakePill(t.StateText, t.Enabled ? PillTone.Success : PillTone.Neutral));
            if (t.IsMicrosoft) title.Children.Add(MakePill("Microsoft", PillTone.Info));
            var sub = $"{t.Folder}{(t.Author.Length > 0 ? " · 作者 " + t.Author : "")}";
            var left = Stack(title, Caption(sub, false), Caption(t.Exec.Length > 0 ? t.Exec : "（没有可显示的命令）", false));
            left.ToolTip = t.Desc.Length > 0 ? t.Desc : null;
            var sw = new ToggleSwitch { IsChecked = t.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), ToolTip = "启用 / 禁用" };
            sw.Click += async (_, _) =>
            {
                var want = sw.IsChecked == true;
                try
                {
                    if (!want && row.IsMicrosoft && !await Shell.Dialogs.ConfirmAsync("禁用系统任务", $"「{row.Name}」是 Windows 自带的任务，禁用后相关的系统维护可能不再自动进行。确定吗？（可在操作历史撤销）", "禁用", danger: true))
                    { sw.IsChecked = true; return; }
                    sw.IsEnabled = false;
                    await SystemManagerService.SetTaskEnabledAsync(row, want);
                    var i = _tasks.IndexOf(row);
                    if (i >= 0) _tasks[i] = row with { State = want ? 3 : 1 };
                    Shell.Toast.Success("计划任务", $"已{(want ? "启用" : "禁用")}「{row.Name}」");
                    RenderTasks();
                }
                catch (Exception e) { sw.IsChecked = row.Enabled; Shell.ShowError("计划任务", e); }
                finally { sw.IsEnabled = true; }
            };
            var run = SmallBtn("运行", async () => { await SystemManagerService.RunTaskAsync(row); Shell.Toast.Success("计划任务", $"已开始运行「{row.Name}」"); });
            run.IsEnabled = t.Enabled;
            _taskList.Children.Add(ListRow(left, run, sw));
        }
    }

    // ───────────────────────────── 环境变量 ─────────────────────────────

    private UIElement BuildEnvTab()
    {
        var bar = Row(Btn("新建变量", Glyphs.Add, () => EditEnvAsync(null), primary: true), Btn("刷新", Glyphs.Refresh, () => { RenderEnv(); return Task.CompletedTask; }));
        bar.Margin = new Thickness(0, 0, 0, 8);
        return Stack(Info("说明", "用户变量只对当前账号有效，系统变量对所有账号有效。修改后新打开的程序才会读到新值。每次修改都会先备份，可在操作历史撤销。"), bar, _envList);
    }

    private void RenderEnv()
    {
        _envList.Children.Clear();
        List<EnvRow> all;
        try { all = SystemManagerService.LoadEnv(); }
        catch (Exception e) { _envList.Children.Add(new EmptyState { Glyph = Glyphs.Error, Title = "无法读取环境变量", Description = e.Message }); return; }
        foreach (var machine in new[] { false, true })
        {
            _envList.Children.Add(Section(machine ? "系统变量" : $"用户变量（{Environment.UserName}）"));
            var rows = all.Where(e => e.Machine == machine).ToList();
            if (rows.Count == 0) _envList.Children.Add(Caption("没有变量。"));
            foreach (var e in rows)
            {
                var row = e;
                UIElement valueView;
                if (e.Name.Equals("Path", StringComparison.OrdinalIgnoreCase))
                {
                    var items = SystemManagerService.InspectPath(e.Value);
                    var bad = items.Count(i => !i.Exists || i.Duplicate);
                    var sp = new StackPanel();
                    foreach (var (entry, exists, dup) in items)
                    {
                        var line = Row(Caption(entry, false));
                        if (!exists) line.Children.Add(MakePill("目录不存在", PillTone.Caution));
                        if (dup) line.Children.Add(MakePill("重复", PillTone.Caution));
                        sp.Children.Add(line);
                    }
                    if (bad > 0) sp.Children.Add(Caption($"有 {bad} 项目录不存在或重复，可点「清理无效项」去掉（可撤销）。"));
                    valueView = sp;
                }
                else valueView = Caption(e.Value, false);
                var left = Stack(Row(Text(e.Name, Fs.Body, true, wrap: false), e.Expand ? MakePill("可展开", PillTone.Neutral) : new TextBlock()), valueView);
                var buttons = new List<UIElement> { SmallBtn("编辑", () => EditEnvAsync(row)) };
                if (e.Name.Equals("Path", StringComparison.OrdinalIgnoreCase)) buttons.Add(SmallBtn("清理无效项", () => CleanPathAsync(row)));
                else buttons.Add(SmallBtn("删除", () => DeleteEnvAsync(row), danger: true));
                _envList.Children.Add(ListRow(left, buttons.ToArray()));
            }
        }
    }

    private async Task EditEnvAsync(EnvRow? e)
    {
        var isPath = e != null && e.Name.Equals("Path", StringComparison.OrdinalIgnoreCase);
        var name = new TextBox { Text = e?.Name ?? "", PlaceholderText = "变量名，例如 JAVA_HOME", IsEnabled = e == null, MinWidth = 360 };
        var value = new TextBox
        {
            Text = isPath ? string.Join("\n", e!.Value.Split(';').Where(s => s.Trim().Length > 0)) : e?.Value ?? "",
            PlaceholderText = "变量值", AcceptsReturn = isPath, TextWrapping = isPath ? TextWrapping.NoWrap : TextWrapping.Wrap,
            MinHeight = isPath ? 220 : 32, MaxHeight = 320, MinWidth = 360,
        };
        if (isPath) ScrollViewer.SetVerticalScrollBarVisibility(value, ScrollBarVisibility.Auto);
        var scope = new System.Windows.Controls.ComboBox { MinWidth = 160 };
        scope.Items.Add("用户变量（当前账号）");
        scope.Items.Add("系统变量（所有账号）");
        scope.SelectedIndex = e?.Machine == true ? 1 : 0;
        scope.IsEnabled = e == null;
        var body = Stack(FormField("名称", name), FormField("范围", scope), Caption(isPath ? "每行一个目录，保存时自动用分号连接。" : "可以写 %USERPROFILE% 这类写法，会保存为可展开的值。"), value);
        foreach (FrameworkElement c in body.Children) c.Margin = new Thickness(0, 0, 0, 8);
        if (await Shell.Dialogs.ShowAsync(e == null ? "新建环境变量" : $"编辑「{e.Name}」", body, "保存") != ContentDialogResult.Primary) return;
        var v = isPath ? string.Join(";", (value.Text ?? "").Split('\n').Select(s => s.Trim().TrimEnd(';')).Where(s => s.Length > 0)) : (value.Text ?? "");
        var machine = scope.SelectedIndex == 1;
        if (e == null && SystemManagerService.LoadEnv().Any(x => x.Machine == machine && x.Name.Equals(name.Text?.Trim(), StringComparison.OrdinalIgnoreCase))
            && !await Shell.Dialogs.ConfirmAsync("变量已存在", $"「{name.Text}」已经存在，要用新值覆盖吗？（可撤销）", "覆盖")) return;
        await SystemManagerService.SetEnvAsync(name.Text ?? "", v, machine);
        Shell.Toast.Success("环境变量", "已保存。新打开的程序会读到新值。");
        RenderEnv();
    }

    private async Task DeleteEnvAsync(EnvRow e)
    {
        if (!await Shell.Dialogs.ConfirmAsync("删除环境变量", $"删除{(e.Machine ? "系统" : "用户")}变量「{e.Name}」？\n\n当前值：{(e.Value.Length > 200 ? e.Value[..200] + "…" : e.Value)}\n\n删除前会自动备份，可在操作历史撤销。", "删除", danger: true)) return;
        await SystemManagerService.DeleteEnvAsync(e);
        Shell.Toast.Success("环境变量", $"已删除「{e.Name}」。");
        RenderEnv();
    }

    private async Task CleanPathAsync(EnvRow e)
    {
        var items = SystemManagerService.InspectPath(e.Value);
        var drop = items.Where(i => !i.Exists || i.Duplicate).ToList();
        if (drop.Count == 0) { Shell.Toast.Info("Path", "没有不存在或重复的目录。"); return; }
        var msg = "将从 Path 中去掉下面这些项：\n\n" + string.Join("\n", drop.Take(20).Select(d => (d.Duplicate ? "［重复］" : "［不存在］") + d.Entry)) +
                  (drop.Count > 20 ? $"\n……共 {drop.Count} 项" : "") + "\n\n移动硬盘、U 盘上的目录拔掉时也会显示「不存在」，请确认后再清理。可在操作历史撤销。";
        if (!await Shell.Dialogs.ConfirmAsync("清理 Path", msg, "清理")) return;
        var keep = items.Where(i => i.Exists && !i.Duplicate).Select(i => i.Entry);
        await SystemManagerService.SetEnvAsync(e.Name, string.Join(";", keep), e.Machine);
        Shell.Toast.Success("Path", $"已去掉 {drop.Count} 项。");
        RenderEnv();
    }
}

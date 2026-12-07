using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views.Pages;

public partial class SoftwarePage : Page, IRefreshable, IHighlightable
{
    private bool _loaded, _busy;

    public SoftwarePage()
    {
        InitializeComponent();
        CategoryBox.Items.Add("全部分类");
        foreach (var c in WingetService.Catalog.Select(s => s.Category).Distinct()) CategoryBox.Items.Add(c);
        CategoryBox.SelectedIndex = 0;
        foreach (var s in WingetService.Catalog)
            s.IconSrc ??= new IconSource(Url: s.IconUrl.Length > 0 ? s.IconUrl : null, Name: s.Name, CatalogId: s.Id);
        ApplyFilter();
        StatusText.Text = $"共 {WingetService.Catalog.Count} 款，其中开源 {WingetService.Catalog.Count(s => s.IsOpenSource)} 款。点击「检测安装与更新」读取本机状态。";
        WingetService.AvailabilityChanged += () => { if (_loaded) _ = RefreshAsync(); };
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            _ = MatchLocalIconsAsync();
            await RefreshAsync();
        };
    }

    /// <summary>已安装的软件改用本机图标：按名称与卸载信息匹配（匹配不上就继续用官方在线图标）。</summary>
    private static async Task MatchLocalIconsAsync()
    {
        try
        {
            var installed = await UninstallService.LoadWin32Async();
            foreach (var s in WingetService.Catalog)
            {
                var key = NameKey(s.Name);
                if (key.Length < 2) continue;
                var rx = new System.Text.RegularExpressions.Regex((key.Length >= 5 ? @"(^|[\s(])" : "^") + System.Text.RegularExpressions.Regex.Escape(key) + @"($|[\s(\-_,.0-9])",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var p = installed.FirstOrDefault(x => x.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? installed.FirstOrDefault(x => rx.IsMatch(x.Name));
                if (p == null) continue;
                s.IconSrc = new IconSource(p.DisplayIcon, null, p.InstallLocation, null, s.IconUrl.Length > 0 ? s.IconUrl : null, s.Name, s.Id);
            }
        }
        catch (Exception e)
        {
            Logger.Warn("匹配本机软件图标失败：" + e.Message);
        }
    }

    /// <summary>名称里用于匹配的部分：中文说明之前的英文名（如「Firefox 火狐浏览器」→ Firefox），纯中文名用全名。</summary>
    private static string NameKey(string name)
    {
        var i = 0;
        while (i < name.Length && name[i] < 0x2E80 && name[i] != '（') i++;
        var k = name[..i].Trim();
        return k.Length >= 2 ? k : name.Trim();
    }

    private void ApplyFilter()
    {
        if (Groups == null || CategoryBox == null || ScopeBox == null) return;
        var q = FilterBox?.Text?.Trim() ?? "";
        IEnumerable<SoftwareItem> src = WingetService.Catalog;
        if (CategoryBox.SelectedIndex > 0) src = src.Where(s => s.Category == (string)CategoryBox.SelectedItem);
        src = ScopeBox.SelectedIndex switch
        {
            1 => src.Where(s => s.IsOpenSource),
            2 => src.Where(s => s.Installed == true),
            3 => src.Where(s => s.HasUpdate),
            4 => src.Where(s => s.Installed == false),
            _ => src,
        };
        if (q.Length > 0) src = src.Where(s => Pinyin.Match(s.Name, q) || s.Description.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Id.Contains(q, StringComparison.OrdinalIgnoreCase));
        Groups.ItemsSource = src.GroupBy(s => s.Category).ToList();
    }

    private void OnFilter(object sender, RoutedEventArgs e) => ApplyFilter();

    public async Task RefreshAsync()
    {
        if (!WingetService.IsAvailable)
        {
            ShowNoWinget();
            StatusText.Text = "winget 不可用，无法安装或检测软件。";
            foreach (var s in WingetService.Catalog) s.Installed = null;
            return;
        }
        NoWingetBar.IsOpen = false;
        StatusText.Text = "正在通过 winget 检测已安装的软件和可用更新（首次可能需要 10~60 秒）…";
        try
        {
            var ids = await WingetService.GetInstalledIdsAsync();
            foreach (var s in WingetService.Catalog) { s.Installed = ids.Contains(s.Id); s.AvailableVersion = ""; }
            Dictionary<string, string> ups;
            try { ups = await WingetService.GetUpgradesAsync(); }
            catch (Exception e) { ups = new(); Logger.Warn("检测可用更新失败：" + e.Message); }
            foreach (var s in WingetService.Catalog)
                if (s.Installed == true && ups.TryGetValue(s.Id, out var v)) s.AvailableVersion = v;
            var installed = WingetService.Catalog.Count(s => s.Installed == true);
            var updates = WingetService.Catalog.Count(s => s.HasUpdate);
            StatusText.Text = $"已安装 {installed} / {WingetService.Catalog.Count} 款，其中 {updates} 款有可用更新（winget 实时检测）。";
            ApplyFilter();
        }
        catch (Exception e)
        {
            StatusText.Text = "检测失败：" + e.Message;
        }
    }

    public void Highlight(string id)
    {
        var item = WingetService.Catalog.FirstOrDefault(s => s.Id == id);
        if (item == null) return;
        item.IsSelected = true;
        _ = Task.Delay(2400).ContinueWith(_ => Dispatcher.BeginInvoke(() => item.IsSelected = false));
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshAsync();

    /// <summary>找不到 winget：系统 ≥ 1809 时给「安装官方 winget」按钮；LTSC 没有商店，隐藏商店按钮。</summary>
    private void ShowNoWinget()
    {
        NoWingetBar.Message = WingetService.MissingHint;
        InstallWingetButton.Visibility = WingetInstaller.IsSupported ? Visibility.Visible : Visibility.Collapsed;
        OpenStoreButton.Visibility = SystemActions.IsLtsc || !WingetInstaller.IsSupported ? Visibility.Collapsed : Visibility.Visible;
        NoWingetBar.IsOpen = true;
    }

    private async void OnInstallWinget(object sender, RoutedEventArgs e)
    {
        InstallWingetButton.IsEnabled = false;
        try { await Views.WingetInstallUi.RunAsync(Console); }
        finally { InstallWingetButton.IsEnabled = true; }
    }

    private void OnOpenStore(object sender, RoutedEventArgs e)
    {
        try { WingetService.OpenAppInstallerInStore(); }
        catch (Exception ex) { Shell.ShowError("打开商店", ex); }
    }

    private void OnHomepage(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SoftwareItem s && s.Homepage.Length > 0)
        {
            try { ProcessRunner.ShellOpen(s.Homepage); }
            catch (Exception ex) { Shell.ShowError("打开主页", ex); }
        }
    }

    private void OnCheck(object sender, RoutedEventArgs e)
    {
        var n = WingetService.Catalog.Count(s => s.IsChecked);
        SelectedText.Text = n == 0 ? "" : $"已勾选 {n} 款";
        BatchInstallButton.IsEnabled = n > 0 && !_busy;
    }

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SoftwareItem item) return;
        if (!WingetService.IsAvailable) { ShowNoWinget(); return; }
        var mode = item.HasUpdate ? "update" : item.Installed == true ? "uninstall" : "install";
        if (mode == "uninstall" && !await Shell.Dialogs.ConfirmAsync("卸载软件", $"确定要卸载「{item.Name}」吗？", "卸载", danger: true)) return;
        await RunOneAsync(item, mode, null);
    }

    private async Task<bool> RunOneAsync(SoftwareItem item, string mode, Controls.OperationConsole? log)
    {
        item.IsBusy = true;
        item.Progress = mode switch { "update" => "正在更新…", "uninstall" => "正在卸载…", _ => "正在下载并安装…" };
        try
        {
            void Report(string line)
            {
                Dispatcher.BeginInvoke(() => item.Progress = line);
                log?.Append($"[{item.Name}] {line}");
            }
            switch (mode)
            {
                case "update": await WingetService.UpgradeAsync(item, Report); item.AvailableVersion = ""; break;
                case "uninstall": await WingetService.UninstallAsync(item, Report); item.Installed = false; break;
                default: await WingetService.InstallAsync(item, Report); item.Installed = true; break;
            }
            item.Progress = mode switch { "update" => "已更新", "uninstall" => "已卸载", _ => "安装完成" };
            log?.Append($"[{item.Name}] {item.Progress}");
            if (log == null) Shell.Toast.Success("装机必备", $"{item.Name} {item.Progress}");
            return true;
        }
        catch (Exception ex)
        {
            item.Progress = "失败";
            log?.Append($"[{item.Name}] 失败：{ex.Message}");
            if (log == null) Shell.ShowError(item.Name, ex);
            return false;
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    private async void OnBatchInstall(object sender, RoutedEventArgs e)
    {
        var chosen = WingetService.Catalog.Where(s => s.IsChecked && s.Installed != true).ToList();
        if (chosen.Count == 0) { Shell.Toast.Info("批量安装", "勾选的软件都已经安装了。"); return; }
        if (!await Shell.Dialogs.ConfirmAsync("批量安装", $"将依次静默安装 {chosen.Count} 款软件：\n\n{string.Join("、", chosen.Select(c => c.Name))}\n\n安装包来自各软件官方源，过程中请不要关闭本程序。", "开始安装")) return;
        _busy = true;
        BatchInstallButton.IsEnabled = UpdateAllButton.IsEnabled = false;
        var ct = Console.Begin($"批量安装 {chosen.Count} 款软件");
        var ok = 0;
        foreach (var s in chosen)
        {
            if (ct.IsCancellationRequested) { Console.Append("已取消剩余的安装。"); break; }
            if (await RunOneAsync(s, "install", Console)) ok++;
            s.IsChecked = false;
        }
        Console.End(ok == chosen.Count, $"完成：成功 {ok} 款，共 {chosen.Count} 款");
        _busy = false;
        UpdateAllButton.IsEnabled = true;
        OnCheck(this, e);
    }

    private async void OnUpdateAll(object sender, RoutedEventArgs e)
    {
        var winget = WingetService.FindWinget();
        if (winget == null) { NoWingetBar.IsOpen = true; return; }
        if (!await Shell.Dialogs.ConfirmAsync("一键更新全部",
                "将运行「winget upgrade --all」，静默更新本机所有能被 winget 识别、且有新版本的软件（不只是本页列出的软件）。\n更新期间相关软件可能会被关闭。确定继续吗？", "开始更新")) return;
        _busy = true;
        UpdateAllButton.IsEnabled = BatchInstallButton.IsEnabled = false;
        var ct = Console.Begin("一键更新全部软件");
        Console.Append("中文说明：正在通过 winget 检查并安装所有可用更新，下方为 winget 原始输出。");
        try
        {
            var r = await ProcessRunner.RunAsync(winget, "upgrade --all --silent --source winget --include-unknown --accept-package-agreements --accept-source-agreements --disable-interactivity",
                7_200_000, new System.Text.UTF8Encoding(false), line =>
                {
                    var l = line.Trim();
                    if (l.Length > 0 && l.Any(char.IsLetterOrDigit) && !l.All(c => "█▒-\\|/ ".Contains(c))) Console.Append(l);
                }, ct);
            Console.End(r.Ok, r.Ok ? "全部更新完成" : $"部分更新可能失败（退出码 0x{r.ExitCode:X8}），详见上方输出");
            Logger.Write(r.Ok ? LogLevel.Success : LogLevel.Warning, "winget 一键更新全部：" + (r.Ok ? "完成" : $"退出码 0x{r.ExitCode:X8}"));
        }
        catch (Exception ex)
        {
            Console.End(false, ex.Message);
        }
        _busy = false;
        UpdateAllButton.IsEnabled = true;
        await RefreshAsync();
    }
}

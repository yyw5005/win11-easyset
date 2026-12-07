using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Views.Pages;

public partial class HistoryPage : Page
{
    public HistoryPage()
    {
        InitializeComponent();
        HistoryList.ItemsSource = HistoryService.Entries;
        LogList.ItemsSource = Logger.Entries;
        HistoryService.Entries.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(UpdateSummary);
        Loaded += (_, _) => UpdateSummary();
    }

    private void UpdateSummary()
    {
        var all = HistoryService.Entries;
        EmptyHistory.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HistorySummary.Text = $"共 {all.Count} 条记录，其中 {all.Count(e => !e.Undone)} 条可撤销。撤销会按时间从新到旧依次执行。";
    }

    private async Task RunUndoAsync(string title, Func<Task<(int Ok, List<string> Errors)>> action)
    {
        var (ok, errors) = await action();
        Shell.RaiseTweaksChanged();
        UpdateSummary();
        if (errors.Count == 0) Shell.Toast.Success(title, $"已撤销 {ok} 项修改。部分设置可能需要重启资源管理器或注销后生效。", "重启资源管理器", SystemActions.RestartExplorerAsync);
        else Shell.Toast.Warning(title, $"成功 {ok} 项，失败 {errors.Count} 项：\n{string.Join("\n", errors.Take(3))}");
    }

    /// <summary>撤销前对需要特别确认的记录（如移除 winget）再确认一次。</summary>
    private static async Task<bool> ConfirmSpecialAsync(IEnumerable<HistoryEntry> entries)
    {
        var w = HistoryService.GetUndoWarnings(entries);
        if (w.Count == 0) return true;
        return await Shell.Dialogs.ConfirmAsync("确认撤销", string.Join("\n\n", w) + "\n\n确定要撤销吗？", "撤销", danger: true);
    }

    private async void OnUndoOne(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not HistoryEntry entry) return;
        if (!await ConfirmSpecialAsync(new[] { entry })) return;
        await RunUndoAsync("撤销", () => HistoryService.UndoManyAsync(new[] { entry }));
    }

    private async void OnRollback(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not HistoryEntry entry) return;
        var count = HistoryService.Entries.Count(x => !x.Undone && x.Time >= entry.Time);
        if (!await Shell.Dialogs.ConfirmAsync("回滚到此步之前",
                $"将撤销「{entry.Title}」以及之后的共 {count} 项修改，让系统回到这一步执行之前的状态。继续吗？", "回滚"))
            return;
        if (!await ConfirmSpecialAsync(HistoryService.Entries.Where(x => x.Time >= entry.Time))) return;
        await RunUndoAsync("回滚", () => HistoryService.RollbackToAsync(entry));
    }

    private async void OnUndoSelected(object sender, RoutedEventArgs e)
    {
        var sel = HistoryService.Entries.Where(x => x.IsSelected && !x.Undone).ToList();
        if (sel.Count == 0)
        {
            Shell.Toast.Info("撤销所选", "请先勾选要撤销的记录。");
            return;
        }
        if (!await Shell.Dialogs.ConfirmAsync("批量撤销", $"将撤销所选的 {sel.Count} 项修改。继续吗？", "撤销")) return;
        if (!await ConfirmSpecialAsync(sel)) return;
        await RunUndoAsync("批量撤销", () => HistoryService.UndoManyAsync(sel));
        foreach (var x in sel) x.IsSelected = false;
    }

    private void OnSelectAll(object sender, RoutedEventArgs e)
    {
        foreach (var x in HistoryService.Entries) x.IsSelected = !x.Undone;
    }

    private async void OnClear(object sender, RoutedEventArgs e)
    {
        if (!await Shell.Dialogs.ConfirmAsync("清空记录", "清空后将无法通过本页撤销以前的修改（备份目录中的 .reg 文件仍会保留）。确定清空吗？", "清空", danger: true)) return;
        HistoryService.Clear();
        UpdateSummary();
    }

    private void OnOpenBackup(object sender, RoutedEventArgs e) => ProcessRunner.ShellOpen(AppInfo.BackupDir);
    private void OnOpenLogs(object sender, RoutedEventArgs e) => ProcessRunner.ShellOpen(AppInfo.LogDir);
    private async void OnRestorePoint(object sender, RoutedEventArgs e) => await Shell.CreateRestorePointAsync();

    private void OnCopyLog(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, Logger.Entries.Select(l => $"[{l.TimeText}] [{l.LevelText}] {l.Message}")));
            Shell.Toast.Success("操作日志", "已复制到剪贴板");
        }
        catch (Exception ex) { Shell.ShowError("复制", ex); }
    }
}

using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using Wpf.Ui.Controls;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>C 盘瘦身：先分析每一项能释放多少（读不到不估算），再由你逐项决定；可撤销的项目写入操作历史。</summary>
public sealed class SlimPage : ToolPage
{
    private readonly ScanBadge _badge = new(150);
    private readonly TextBlock _title = Text("还没有分析", Fs.Title, true);
    private readonly TextBlock _sub = Caption("分析系统盘里普通清理不会动的大块空间：旧系统、休眠文件、保留存储、系统压缩、显卡缓存和旧日志。");
    private readonly StackPanel _list = new();
    private readonly OperationConsole _console = new() { Margin = new Thickness(0, 8, 0, 8) };

    public SlimPage() : base("C 盘瘦身", Glyphs.HardDrive, "系统盘深度瘦身：每一项先显示能释放多少，再由你决定是否处理")
    {
        _badge.SetScore(null, "未分析");
        var hero = new Grid();
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hero.Children.Add(_badge);
        var right = Stack(_title, _sub, Wrap(Btn("开始分析", Glyphs.Search, AnalyzeAsync, primary: true), Btn("普通垃圾清理", Glyphs.Broom, () => Shell.Navigate(typeof(CleanupPage)))));
        right.Margin = new Thickness(24, 0, 0, 0);
        right.VerticalAlignment = VerticalAlignment.Center;
        ((FrameworkElement)right.Children[2]).Margin = new Thickness(0, 12, 0, 0);
        Grid.SetColumn(right, 1);
        hero.Children.Add(right);
        var card = Card(hero, padding: new Thickness(24, 16, 24, 16));
        card.SetResourceReference(Border.BackgroundProperty, "HeroSurfaceBrush");
        Add(card);
        Add(_list);
        Add(_console);
    }

    private async Task AnalyzeAsync()
    {
        _list.Children.Clear();
        _badge.StartScan();
        _title.Text = "正在分析…";
        _badge.SetProgress(30, "分析中");
        try
        {
            var items = await SystemExtras.AnalyzeSlimAsync();
            var total = items.Where(i => i.ActionLabel != null && i.Size is > 0).Sum(i => i.Size!.Value);
            var drive = new DriveInfo(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))!);
            var used = drive.TotalSize > 0 ? (drive.TotalSize - drive.AvailableFreeSpace) * 100.0 / drive.TotalSize : 0;
            _badge.SetProgress(used, $"系统盘已用 {used:0}%");
            _title.Text = total > 0 ? $"可释放至少 {Bytes(total)}" : "没有明显可释放的大块空间";
            _sub.Text = $"系统盘剩余 {Bytes(drive.AvailableFreeSpace)} / 共 {Bytes(drive.TotalSize)}。「保留存储」「系统压缩」的大小系统不提供查询，未计入。";
            var n = 0;
            foreach (var it in items)
            {
                var size = it.Size is { } s ? (s > 0 ? Bytes(s) : "0") : "大小无法读取";
                FrameworkElement right = it.ActionLabel == null ? MakePill(it.Status, PillTone.Neutral) : Row(MakePill(size, it.Danger ? PillTone.Caution : PillTone.Accent), Btn(it.ActionLabel, null, () => ApplyAsync(it), danger: it.Danger));
                var row = SettingRow(Glyphs.HardDrive, it.Title, it.Desc + "\n状态：" + it.Status, right);
                _list.Children.Add(row);
                Motion.Rise(row, n++ * 50);
            }
        }
        catch (Exception e) { Shell.ShowError("C 盘瘦身", e); }
        finally { _badge.StopScan(); }
    }

    private async Task ApplyAsync(SlimItem it)
    {
        var warn = it.Id switch
        {
            "winold" => "删除后将无法回退到升级前的旧版本 Windows，此操作不可撤销。确定删除吗？",
            "compactos" => "系统压缩需要 10~30 分钟，期间电脑会比较慢，请不要关机。可在操作历史撤销（解除压缩同样需要较长时间）。开始吗？",
            "reserved" => "关闭保留存储后，磁盘快满时 Windows 更新可能会失败。可在操作历史撤销。继续吗？",
            "hiber" => "改为精简型后，快速启动仍然可用，但开始菜单里的「休眠」将不可用。可在操作历史撤销。继续吗？",
            _ => $"将处理「{it.Title}」。删除的缓存与日志不可恢复（缓存会自动重新生成）。继续吗？",
        };
        if (!await Shell.Dialogs.ConfirmAsync(it.Title, warn, it.ActionLabel ?? "确定", danger: it.Danger)) return;
        if (_console.IsRunning) return;
        _console.Begin(it.Title, false);
        try
        {
            var msg = await SystemExtras.ApplySlimAsync(it.Id, l => Shell.RunOnUi(() => _console.Append(l)));
            _console.End(true, msg);
            Shell.Toast.Success(it.Title, msg);
            await AnalyzeAsync();
        }
        catch (Exception e) { _console.End(false, e.Message); }
    }
}

/// <summary>
/// 隐私痕迹清理：先列出每类记录的数量（预览），勾选后清理；注册表类记录可撤销。
/// v1.11.0：清理成功的项淡出移除（修好即移除），全部清完显示空状态；系统拒绝的项标注「系统已锁定」不再默认勾选；失败的项留下并写明原因。
/// </summary>
public sealed class PrivacyCleanPage : ToolPage
{
    private readonly StackPanel _list = new();
    private readonly Dictionary<string, CheckBox> _checks = new();
    private readonly Dictionary<string, Border> _rows = new();
    private readonly Dictionary<string, TextBlock> _descs = new();

    public PrivacyCleanPage() : base("隐私痕迹清理", Glyphs.Lock, "清除最近打开的文件、运行记录、搜索记录、剪贴板历史等使用痕迹（不删除你的文件本身）")
    {
        Add(Card(Wrap(Btn("重新扫描", Glyphs.Refresh, Scan), Btn("清理所选", Glyphs.Broom, CleanAsync, primary: true)), padding: new Thickness(16, 12, 16, 12)));
        Add(Caption("浏览器的历史记录与 Cookie 不在这里清理，请在浏览器自己的「清除浏览数据」里处理，避免误删登录状态。"));
        Add(_list);
    }

    protected override Task OnFirstShownAsync() { Scan(); return Task.CompletedTask; }

    private void Scan()
    {
        _list.Children.Clear();
        _checks.Clear();
        _rows.Clear();
        _descs.Clear();
        var any = false;
        foreach (var it in SystemExtras.ScanPrivacy())
        {
            // 已经是空的项不再列出（没有可清理的东西），剪贴板历史条数系统不提供，始终列出
            if (it.Count == 0) continue;
            any = true;
            var locked = LockedSettings.IsLocked("privacy:" + it.Id);
            var cb = new CheckBox { IsChecked = !locked, Content = it.Count is { } c ? $"{c} 条" : "条数无法统计", MinWidth = 110 };
            _checks[it.Id] = cb;
            var desc = it.Desc + (it.Undoable ? "（可在操作历史撤销）" : "（删除后不可恢复）");
            if (locked) desc = LockedSettings.ShortText + "。" + desc;
            var right = locked ? (UIElement)Row(MakePill("系统已锁定", PillTone.Caution), cb) : cb;
            var row = SettingRow(locked ? Glyphs.Lock : Glyphs.Lock, it.Title, desc, right, out var descBlock);
            _rows[it.Id] = row;
            _descs[it.Id] = descBlock;
            _list.Children.Add(row);
        }
        if (!any) ShowClean();
    }

    private void ShowClean()
    {
        _list.Children.Clear();
        _list.Children.Add(new EmptyState { Glyph = Glyphs.Lock, Title = "没有可清理的使用痕迹", Description = "最近使用、运行记录、搜索记录等都是空的。以后可以随时回来重新扫描。" });
    }

    private async Task CleanAsync()
    {
        var ids = _checks.Where(k => k.Value.IsChecked == true).Select(k => k.Key).ToList();
        if (ids.Count == 0) { Shell.Toast.Info("隐私痕迹清理", "请先勾选要清理的项目。"); return; }
        if (!await Shell.Dialogs.ConfirmAsync("隐私痕迹清理", "将清理所选的使用记录。文件类记录（最近使用、跳转列表、缩略图、剪贴板）清除后不可恢复；注册表类记录可在操作历史撤销。继续吗？", "清理")) return;
        var r = await SystemExtras.CleanPrivacyEachAsync(ids);
        foreach (var id in r.Cleaned)
        {
            if (!_rows.TryGetValue(id, out var row)) continue;
            _rows.Remove(id); _checks.Remove(id); _descs.Remove(id);
            RemoveAnimated(row, () => { if (_rows.Count == 0) ShowClean(); });
        }
        foreach (var id in r.Locked)
        {
            if (_checks.TryGetValue(id, out var cb)) cb.IsChecked = false;
            if (_descs.TryGetValue(id, out var d) && !d.Text.StartsWith(LockedSettings.ShortText)) d.Text = LockedSettings.ShortText + "。" + LockedSettings.Explain;
        }
        foreach (var (id, err) in r.Failed)
            if (_descs.TryGetValue(id, out var d)) d.Text = "清理失败：" + err + "。可以点「清理所选」重试。";
        if (r.Locked.Count + r.Failed.Count == 0) Shell.Toast.Success("隐私痕迹清理", r.Message);
        else Shell.Toast.Warning("隐私痕迹清理", r.Message);
    }
}

/// <summary>用户文件夹位置：把桌面、文档、下载等搬到其他盘，或恢复到默认位置（C:\用户\你的名字\…）。可撤销。</summary>
public sealed class FolderMovePage : ToolPage
{
    private readonly StackPanel _list = new();
    private readonly OperationConsole _console = new() { Margin = new Thickness(0, 8, 0, 8) };
    private readonly CheckBox _move = new() { Content = "同时把现有文件搬到新位置（推荐）", IsChecked = true };

    public FolderMovePage() : base("用户文件夹迁移", Glyphs.FolderOpen, "把桌面、文档、下载、图片、音乐、视频搬到其他盘，给 C 盘腾空间；也可以一键恢复默认位置")
    {
        Add(Info("搬移前请先关闭正在使用这些文件夹的程序", "搬移使用 Windows 自带的 robocopy，复制成功后才删除原文件；被占用的文件会留在原处。修改记录在「操作历史」里，撤销时改回原位置并把文件搬回去。", InfoBarSeverity.Informational));
        Add(Card(_move, padding: new Thickness(16, 12, 16, 12)));
        Add(_list);
        Add(_console);
    }

    protected override Task OnFirstShownAsync() { Render(); return Task.CompletedTask; }
    protected override Task OnReshownAsync() { Render(); return Task.CompletedTask; }

    private void Render()
    {
        _list.Children.Clear();
        foreach (var f in SystemExtras.ReadFolders())
        {
            var def = SystemExtras.DefaultFolderPath(f.DefaultName);
            var isDefault = string.Equals(f.Current.TrimEnd('\\'), def, StringComparison.OrdinalIgnoreCase);
            var ff = f;
            var right = Row(
                MakePill(isDefault ? "默认位置" : "已自定义", isDefault ? PillTone.Neutral : PillTone.Accent),
                Btn("搬到…", Glyphs.FolderOpen, () => MoveAsync(ff, null)),
                isDefault ? new TextBlock() : Btn("恢复默认", Glyphs.Undo, () => MoveAsync(ff, def)));
            _list.Children.Add(SettingRow(Glyphs.Folder, f.Name, "当前位置：" + f.Current, right));
        }
    }

    private async Task MoveAsync(KnownFolder f, string? target)
    {
        if (target == null)
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = $"选择「{f.Name}」的新位置（建议在其他盘新建一个文件夹，例如 D:\\{f.DefaultName}）" };
            if (dlg.ShowDialog() != true) return;
            target = dlg.FolderName;
        }
        var move = _move.IsChecked == true;
        if (!await Shell.Dialogs.ConfirmAsync($"修改「{f.Name}」位置", $"从：{f.Current}\n到：{target}\n\n{(move ? "现有文件会一起搬过去（文件多时需要几分钟）。" : "只改位置，现有文件留在原处。")}\n可在操作历史撤销。", "开始")) return;
        if (_console.IsRunning) return;
        _console.Begin($"修改「{f.Name}」位置", false);
        try
        {
            var msg = await SystemExtras.MoveFolderAsync(f, target, move, l => Shell.RunOnUi(() => _console.Append(l)));
            _console.End(true, msg);
        }
        catch (Exception e) { _console.End(false, e.Message); }
        Render();
    }
}

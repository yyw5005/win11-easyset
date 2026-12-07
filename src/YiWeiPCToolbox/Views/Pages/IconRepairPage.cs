using System.Windows;
using System.Windows.Controls;
using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using static YiWeiPCToolbox.Views.UiKit;
using TextBlock = System.Windows.Controls.TextBlock;

namespace YiWeiPCToolbox.Views.Pages;

/// <summary>图标修复：图标缓存、失效快捷方式（白图标）、快捷方式小箭头、桌面常用图标、图标间距。</summary>
public sealed class IconRepairPage : ToolPage
{
    private readonly ContentControl _lnkHost = Host();
    private readonly TextBlock _arrowStatus = Caption("");
    private readonly TextBlock _spacingStatus = Caption("");
    private readonly StackPanel _iconChecks = new();
    private List<ShortcutIssue> _issues = new();

    public IconRepairPage() : base("图标修复", Glyphs.Personalize,
        "图标变白板、显示错乱、快捷方式小箭头异常、桌面图标不见了时使用。每一步都会写入「操作历史」，注册表修改可以撤销，删除的快捷方式进回收站。",
        Row(Btn("创建还原点", Glyphs.UpdateRestore, Shell.CreateRestorePointAsync)))
    {
        // 1. 图标缓存
        Add(Section("重建图标缓存"));
        Add(SettingRow(Glyphs.Refresh, "重建图标缓存", "图标显示错乱、变成白板时使用：结束资源管理器 → 删除 IconCache.db 与 iconcache_*.db / thumbcache_*.db → 刷新图标（ie4uinit -show）→ 重启资源管理器。过程中桌面和任务栏会短暂黑屏。",
            Btn("立即重建", Glyphs.Refresh, async () =>
            {
                if (!await Shell.Dialogs.ConfirmAsync("重建图标缓存", "将结束并重启资源管理器，桌面和任务栏会短暂消失（黑屏几秒），打开的文件夹窗口会被关闭。确定继续吗？", "继续")) return;
                try { Shell.Toast.Success("图标缓存", await IconRepairService.RebuildCacheAsync()); }
                catch (Exception e) { Shell.ShowError("重建图标缓存", e); }
            }, primary: true)));

        // 2. 快捷方式
        Add(Section("修复白图标 / 失效快捷方式"));
        Add(Caption("扫描桌面、开始菜单和任务栏固定项中的快捷方式：目标程序已不存在的（通常是卸载残留）可移入回收站；图标文件不存在导致白图标的，可改用程序自身的图标。"));
        var scan = Btn("扫描快捷方式", Glyphs.Search, ScanAsync, primary: true);
        scan.Margin = new Thickness(0, 8, 0, 8);
        scan.HorizontalAlignment = HorizontalAlignment.Left;
        Add(scan);
        Add(_lnkHost);

        // 3. 小箭头
        Add(Section("快捷方式小箭头"));
        Add(SettingRow(Glyphs.Link, "小箭头状态", "小箭头变成白块 / 黑块，或者快捷方式无法固定到任务栏时，选择「还原默认」即可修复。", Stack(_arrowStatus,
            Row(Btn("还原默认", Glyphs.Undo, () => RunAsync("快捷方式小箭头", IconRepairService.RestoreArrowAsync), primary: true),
                Spacer(), Btn("去掉小箭头", Glyphs.Hide, () => RunAsync("快捷方式小箭头", IconRepairService.RemoveArrowAsync, "去掉小箭头需要重启资源管理器（短暂黑屏），以后可以在这里一键还原。继续吗？"))))));

        // 4. 桌面图标
        Add(Section("桌面常用图标"));
        Add(Caption("勾选要显示在桌面上的系统图标（与「设置 → 个性化 → 主题 → 桌面图标设置」相同）。"));
        _iconChecks.Margin = new Thickness(0, 8, 0, 8);
        Add(Card(_iconChecks, padding: new Thickness(16, 12, 16, 12)));
        var applyIcons = Btn("应用桌面图标设置", Glyphs.Accept, ApplyIconsAsync, primary: true);
        applyIcons.HorizontalAlignment = HorizontalAlignment.Left;
        applyIcons.Margin = new Thickness(0, 8, 0, 0);
        Add(applyIcons);

        // 5. 图标间距
        Add(Section("桌面图标间距"));
        Add(SettingRow(Glyphs.Tiles, "恢复默认图标间距", "桌面图标间距变得很大或很挤时使用（注销后生效）。", Stack(_spacingStatus,
            Btn("恢复默认", Glyphs.Undo, () => RunAsync("图标间距", IconRepairService.ResetSpacingAsync)))));

        RefreshStatus();
    }

    private static FrameworkElement Spacer() => new Border { Width = 8 };

    protected override Task OnReshownAsync()
    {
        RefreshStatus();
        return Task.CompletedTask;
    }

    private void RefreshStatus()
    {
        _arrowStatus.Text = "当前：" + IconRepairService.ArrowStatus();
        _arrowStatus.Margin = new Thickness(0, 0, 0, 8);
        _spacingStatus.Text = "当前：" + IconRepairService.SpacingStatus();
        _spacingStatus.Margin = new Thickness(0, 0, 0, 8);
        _iconChecks.Children.Clear();
        var wrap = new WrapPanel();
        foreach (var (clsid, name) in IconRepairService.DesktopIcons)
            wrap.Children.Add(new CheckBox { Content = name, Tag = clsid, IsChecked = IconRepairService.IsDesktopIconShown(clsid), Margin = new Thickness(0, 0, 24, 4) });
        _iconChecks.Children.Add(wrap);
    }

    private async Task RunAsync(string title, Func<Task<string>> f, string? confirm = null)
    {
        if (confirm != null && !await Shell.Dialogs.ConfirmAsync(title, confirm, "继续")) return;
        try { Shell.Toast.Success(title, await f()); }
        catch (Exception e) { Shell.ShowError(title, e); }
        RefreshStatus();
    }

    private async Task ApplyIconsAsync()
    {
        var map = new Dictionary<string, bool>();
        foreach (var cb in ((WrapPanel)_iconChecks.Children[0]).Children.OfType<CheckBox>())
            map[(string)cb.Tag] = cb.IsChecked == true;
        await RunAsync("桌面图标", () => IconRepairService.SetDesktopIconsAsync(map));
    }

    private async Task ScanAsync()
    {
        _lnkHost.Content = Stack(Skeleton.CardList(2, 56), Caption("正在扫描快捷方式…"));
        try
        {
            _issues = await IconRepairService.ScanShortcutsAsync();
            RenderIssues();
        }
        catch (Exception e)
        {
            _lnkHost.Content = Stack(new EmptyState { Glyph = Glyphs.Error, Title = "扫描失败", Description = e.Message },
                Btn("重试", Glyphs.Refresh, ScanAsync, primary: true));
        }
    }

    private void RenderIssues()
    {
        if (_issues.Count == 0)
        {
            _lnkHost.Content = new EmptyState { Glyph = Glyphs.Completed, Title = "没有发现问题", Description = "桌面、开始菜单和任务栏中的快捷方式都正常。" };
            return;
        }
        var panel = new StackPanel();
        foreach (var i in _issues)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var cb = new CheckBox { IsChecked = i.IsSelected, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            var item = i;
            cb.Click += (_, _) => item.IsSelected = cb.IsChecked == true;
            g.Children.Add(cb);
            var title = Row(Text(Path.GetFileNameWithoutExtension(i.Path), Fs.Body, true, wrap: false));
            title.Children.Add(MakePill(i.KindText, i.Kind == "broken-target" ? PillTone.Caution : PillTone.Info));
            title.Children.Add(MakePill(i.Where, PillTone.Neutral));
            var sub = Caption((i.Kind == "broken-target" ? "目标：" + i.Target + "（不存在，将移入回收站）" : "图标：" + i.IconLocation + "（不存在，将改用程序自身图标）"), false);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            sub.ToolTip = i.Path;
            var mid = Stack(title, sub);
            mid.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(mid, 1);
            g.Children.Add(mid);
            panel.Children.Add(Card(g, new Thickness(0, 0, 0, 8), new Thickness(12, 8, 12, 8)));
        }
        var fix = Btn("修复选中的项目", Glyphs.Repair, async () =>
        {
            var sel = _issues.Where(x => x.IsSelected).ToList();
            if (sel.Count == 0) { Shell.Toast.Info("快捷方式", "没有选中任何项目。"); return; }
            var del = sel.Count(x => x.Kind == "broken-target");
            if (!await Shell.Dialogs.ConfirmAsync("修复快捷方式", $"将修正 {sel.Count - del} 个图标，并把 {del} 个失效快捷方式移入回收站（可以从回收站还原）。继续吗？", "修复")) return;
            try
            {
                Shell.Toast.Success("快捷方式", await IconRepairService.FixShortcutsAsync(sel));
                await ScanAsync();
            }
            catch (Exception e) { Shell.ShowError("修复快捷方式", e); }
        }, primary: true);
        fix.HorizontalAlignment = HorizontalAlignment.Left;
        fix.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Insert(0, Caption($"发现 {_issues.Count} 个问题："));
        panel.Children.Add(fix);
        _lnkHost.Content = panel;
    }
}

using System.Windows;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;
using YiWeiPCToolbox.Views;

namespace YiWeiPCToolbox;

/// <summary>页面需要实现：被搜索跳转时高亮并滚动到指定项目。</summary>
public interface IHighlightable
{
    void Highlight(string id);
}

/// <summary>可被刷新的页面（批量修改后刷新状态）。</summary>
public interface IRefreshable
{
    Task RefreshAsync();
}

/// <summary>界面层的公共入口：导航、Toast、对话框，以及「应用设置」的统一交互流程。</summary>
public static class Shell
{
    public static ToastService Toast { get; } = new();
    public static DialogService Dialogs { get; } = new();
    public static MainWindow? Window { get; set; }

    /// <summary>批量修改完成后触发，当前页面据此刷新。</summary>
    public static event Action? TweaksChanged;

    public static void Navigate(Type pageType, string? highlightId = null) => Window?.NavigateTo(pageType, highlightId);

    public static void ShowError(string title, Exception e)
    {
        switch (e)
        {
            case TweakBlockedException b:
                // v1.11.0：系统拒绝修改统一显示为「系统已锁定」短提示（不再是大红错误），可直接打开系统设置
                Toast.Show(title + "：" + LockedSettings.ShortText, "Windows 不允许第三方程序修改这一项，本工具不会强行绕过。", Wpf.Ui.Controls.InfoBarSeverity.Informational,
                    b.SettingsUri != null ? "打开系统设置" : null,
                    b.SettingsUri != null ? () => { ProcessRunner.ShellOpen(b.SettingsUri); return Task.CompletedTask; } : null, 5000);
                Logger.Warn($"{title}：{b.Message}");
                break;
            case FriendlyException f:
                Toast.Error(title, f.Message);
                Logger.Error($"{title}：{f.Message}");
                break;
            case UnauthorizedAccessException or System.Security.SecurityException:
                Toast.Error(title, "拒绝访问：该位置受系统保护，或被安全软件拦截。");
                Logger.Error($"{title}：{e.Message}");
                break;
            default:
                // 意料之外的错误：给出「导出问题报告」，方便用户反馈
                Smoke.Exception(title, e);
                Toast.Error(title, e.Message, "导出问题报告", ExportProblemReportAsync);
                Logger.Error($"{title}：{e}");
                break;
        }
    }

    /// <summary>v1.8.0：列出包含的内容 → 确认 → 打包到桌面 → 在资源管理器中选中。</summary>
    public static async Task ExportProblemReportAsync()
    {
        if (!await Dialogs.ConfirmAsync("导出问题报告", "将在桌面生成一个 zip 文件，包含：\n\n" + ProblemReport.Contents, "导出到桌面", "取消")) return;
        try
        {
            var path = await ProblemReport.ExportAsync();
            Toast.Success("问题报告已导出", Path.GetFileName(path) + "（已放到桌面）", "打开所在位置", () =>
            {
                ProcessRunner.ShellOpen("explorer.exe", $"/select,\"{path}\"");
                return Task.CompletedTask;
            });
        }
        catch (Exception ex)
        {
            Toast.Error("导出问题报告失败", ex.Message);
            Logger.Error("导出问题报告失败：" + ex);
        }
    }

    /// <summary>单项设置的应用流程：风险确认 → （可选）对比清单 → 备份并应用 → 提示生效方式。</summary>
    public static async Task<bool> ApplyTweakAsync(Tweak tweak, string key)
    {
        if (tweak.Risk == RiskLevel.Risky && key != tweak.DefaultKey)
        {
            var ok = await Dialogs.ConfirmAsync($"确认修改：{tweak.Title}",
                tweak.ConfirmText ?? tweak.Description, "我已了解风险，继续", "取消", danger: true);
            if (!ok) return false;
        }
        else if (AppSettings.Current.ConfirmEveryChange)
        {
            var diff = await TweakEngine.DiffAsync(new[] { (tweak, key) });
            var sel = await Dialogs.ShowDiffAsync("修改前对比", "将进行以下修改：", diff);
            if (sel == null || sel.Count == 0) return false;
        }

        try
        {
            var r = await TweakEngine.ApplyAsync(tweak, key);
            if (r == null) return true;
            ToastWithEffect(tweak.Title, $"已设置为「{tweak.LabelOf(key)}」，已自动备份原设置。", r.Effect);
            return true;
        }
        catch (Exception e)
        {
            ShowError(tweak.Title, e);
            return false;
        }
    }

    public static void ToastWithEffect(string title, string message, ApplyEffect effect)
    {
        switch (effect)
        {
            case ApplyEffect.RestartExplorer:
                Toast.Success(title, message + "\n需要重启资源管理器后完全生效。", "立即重启资源管理器", SystemActions.RestartExplorerAsync);
                break;
            case ApplyEffect.SignOut:
                Toast.Success(title, message + "\n注销并重新登录后生效。", "立即注销", async () =>
                {
                    if (await Dialogs.ConfirmAsync("注销", "请先保存正在进行的工作。确定现在注销吗？", "注销")) SystemActions.SignOut();
                });
                break;
            case ApplyEffect.Reboot:
                Toast.Success(title, message + "\n重启电脑后生效。", "立即重启", async () =>
                {
                    if (await Dialogs.ConfirmAsync("重启电脑", "请先保存正在进行的工作。确定现在重启吗？", "重启")) SystemActions.Reboot();
                });
                break;
            default:
                Toast.Success(title, message);
                break;
        }
    }

    /// <summary>批量应用（推荐方案、导入配置等）：先显示对比清单，确认后逐项应用。</summary>
    public static async Task ApplyBatchAsync(string title, string intro, IEnumerable<(Tweak, string)> wanted)
    {
        var diff = await TweakEngine.DiffAsync(wanted);
        var selected = await Dialogs.ShowDiffAsync(title, intro, diff);
        if (selected == null || selected.Count == 0) return;

        // 有风险项需要再次逐项确认
        foreach (var risky in selected.Where(c => c.Risk == RiskLevel.Risky && c.ToKey != c.Tweak.DefaultKey).ToList())
        {
            if (!await Dialogs.ConfirmAsync($"确认修改：{risky.Title}", risky.Tweak.ConfirmText ?? risky.Tweak.Description,
                    "我已了解风险，继续", "跳过此项", danger: true))
                selected.Remove(risky);
        }
        if (selected.Count == 0) return;

        if (AppSettings.Current.RestorePointBeforeBatch)
        {
            Toast.Info(title, "正在创建系统还原点，请稍候…");
            try { await SystemActions.CreateRestorePointAsync($"一维PC工具箱：{title}前"); }
            catch (Exception e) { Toast.Warning("还原点", e.Message + "\n将继续应用（注册表备份与操作历史不受影响）。"); }
        }

        var batch = Guid.NewGuid().ToString("N");
        var ok = 0;
        var errors = new List<string>();
        var locked = new List<string>();
        var effect = ApplyEffect.None;
        foreach (var c in selected)
        {
            try
            {
                var r = await TweakEngine.ApplyAsync(c.Tweak, c.ToKey, batch);
                ok++;
                if (r != null && r.Effect > effect) effect = r.Effect;
            }
            catch (Exception e) when (LockedSettings.IsLockError(e)) { locked.Add(c.Title); }
            catch (Exception e)
            {
                errors.Add($"{c.Title}：{e.Message}");
            }
        }

        TweaksChanged?.Invoke();
        if (locked.Count > 0)
            Toast.Info(title, $"{locked.Count} 项{LockedSettings.ShortText}（已标注，体检不再扣分）：{string.Join("、", locked.Take(3))}{(locked.Count > 3 ? " 等" : "")}");
        if (errors.Count > 0)
            Toast.Warning(title, $"成功 {ok} 项，失败 {errors.Count} 项：\n{string.Join("\n", errors.Take(3))}{(errors.Count > 3 ? "\n…" : "")}");
        ToastWithEffect(title, $"已应用 {ok} 项修改，可在「操作历史」中一键撤销。", effect);
    }

    public static Task ApplyRecommendedAsync() =>
        ApplyBatchAsync("推荐方案",
            "推荐方案只包含「安全」级别的隐私与体验优化，不涉及安全功能。以下是与当前系统不同、将要修改的项目：",
            TweakCatalog.Recommended.Select(t => (t, t.RecommendedKey!)));

    public static void RaiseTweaksChanged() => TweaksChanged?.Invoke();

    /// <summary>导航栏角标（软件更新数量、驱动问题数量）需要刷新。</summary>
    public static event Action? BadgesChanged;

    public static void RaiseBadgesChanged() => RunOnUi(() => BadgesChanged?.Invoke());

    public static async Task CreateRestorePointAsync()
    {
        Toast.Info("系统还原点", "正在创建，可能需要几十秒…");
        try
        {
            var msg = await SystemActions.CreateRestorePointAsync();
            Toast.Success("系统还原点", msg);
        }
        catch (Exception e)
        {
            ShowError("系统还原点", e);
        }
    }

    public static void RunOnUi(Action a)
    {
        var d = Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) a(); else d.BeginInvoke(a);
    }
}

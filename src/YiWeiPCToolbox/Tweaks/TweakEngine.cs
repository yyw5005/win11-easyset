using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Tweaks;

public sealed record ApplyResult(Tweak Tweak, string FromKey, string ToKey, ApplyEffect Effect);

/// <summary>
/// 应用设置的统一入口：
/// 1) 记录修改前快照，并导出为 %LocalAppData%\YiWeiPCToolbox\backup\时间戳_项目.reg（双击即可还原）；
/// 2) 执行修改；3) 写入操作历史与日志。
/// </summary>
public static class TweakEngine
{
    public static async Task<ApplyResult?> ApplyAsync(Tweak tweak, string key, string? batchId = null)
    {
        if (!tweak.IsSupported)
            throw new FriendlyException($"「{tweak.Title}」{tweak.MinBuildNote ?? "不支持当前系统版本"}。");

        var from = await Task.Run(tweak.ReadState);
        if (from == key) return null;

        var targets = tweak.BackupTargets().ToList();
        RegSnapshot? snapshot = null;
        string? backupFile = null;
        if (targets.Count > 0)
        {
            snapshot = await Task.Run(() => RegSnapshot.Capture(targets));
            backupFile = WriteBackup(snapshot, tweak.Id,
                $"一维PC工具箱 自动备份\n项目：{tweak.Title}\n修改：{tweak.LabelOf(from)} → {tweak.LabelOf(key)}\n时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n双击导入本文件即可恢复到修改前的状态。");
        }

        try
        {
            await tweak.ApplyAsync(key);
        }
        catch (Exception e)
        {
            // 部分写入失败时尽力回滚，保持一致
            if (snapshot != null && tweak.SnapshotUndo && e is not TweakBlockedException)
            {
                try { await Task.Run(snapshot.Restore); } catch { }
            }
            Logger.Error($"应用失败：{tweak.Title} → {tweak.LabelOf(key)}：{e.Message}");
            // v1.11.0：系统拒绝修改 → 记为「系统已锁定」（体检不扣分、卡片标注）
            if (LockedSettings.IsLockError(e)) LockedSettings.Mark("tweak:" + tweak.Id);
            throw;
        }

        LockedSettings.Clear("tweak:" + tweak.Id);
        HistoryService.Add(new HistoryEntry
        {
            Kind = "tweak",
            Title = tweak.Title,
            TweakId = tweak.Id,
            FromKey = from,
            ToKey = key,
            FromLabel = tweak.LabelOf(from),
            ToLabel = tweak.LabelOf(key),
            Snapshot = snapshot,
            BackupFile = backupFile,
            BatchId = batchId,
        });
        Logger.Success($"{tweak.Title}：{tweak.LabelOf(from)} → {tweak.LabelOf(key)}");
        return new ApplyResult(tweak, from ?? "", key, tweak.Effect);
    }

    /// <summary>为其它模块（启动项、右键菜单等）提供「快照 + 备份 + 历史」的注册表修改包装。</summary>
    public static async Task RecordRegistryChangeAsync(string title, string fromLabel, string toLabel,
        IEnumerable<RegTarget> targets, Func<Task> change)
    {
        var list = targets.ToList();
        var snapshot = await Task.Run(() => RegSnapshot.Capture(list));
        var file = WriteBackup(snapshot, "registry", $"一维PC工具箱 自动备份\n{title}：{fromLabel} → {toLabel}\n时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        await change();
        HistoryService.Add(new HistoryEntry
        {
            Kind = "registry", Title = title, FromLabel = fromLabel, ToLabel = toLabel,
            Snapshot = snapshot, BackupFile = file,
        });
        Logger.Success($"{title}：{fromLabel} → {toLabel}");
    }

    public static string? WriteBackup(RegSnapshot snapshot, string id, string comment)
    {
        try
        {
            var safeId = string.Concat(id.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var file = Path.Combine(AppInfo.BackupDir, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}_{safeId}.reg");
            // regedit 识别带 BOM 的 UTF-16 LE
            File.WriteAllText(file, snapshot.ToRegFile(comment), System.Text.Encoding.Unicode);
            return file;
        }
        catch (Exception e)
        {
            Logger.Warn("导出注册表备份失败：" + e.Message);
            return null;
        }
    }

    /// <summary>计算把一组设置应用为目标值时，真正会发生变化的项（用于对比清单）。</summary>
    public static async Task<List<PendingChange>> DiffAsync(IEnumerable<(Tweak Tweak, string Key)> wanted)
    {
        return await Task.Run(() =>
        {
            var list = new List<PendingChange>();
            foreach (var (t, k) in wanted)
            {
                if (!t.IsSupported || t.Option(k) == null) continue;
                string? cur;
                try { cur = t.ReadState(); } catch { cur = null; }
                if (cur == k) continue;
                list.Add(new PendingChange(t, cur, k));
            }
            return list;
        });
    }
}

/// <summary>对比清单中的一行：当前值 → 将改为。</summary>
public sealed class PendingChange : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public PendingChange(Tweak tweak, string? fromKey, string toKey)
    {
        Tweak = tweak;
        FromKey = fromKey;
        ToKey = toKey;
    }

    public Tweak Tweak { get; }
    public string? FromKey { get; }
    public string ToKey { get; }
    public string Title => Tweak.Title;
    public string CategoryTitle => Tweak.CategoryInfo.Title;
    public string FromLabel => Tweak.LabelOf(FromKey);
    public string ToLabel => Tweak.LabelOf(ToKey);
    public RiskLevel Risk => Tweak.Risk;
    public string Details => string.Join("\n", Tweak.DescribeChanges(ToKey));

    private bool _isChecked = true;
    public bool IsChecked { get => _isChecked; set => SetProperty(ref _isChecked, value); }
}

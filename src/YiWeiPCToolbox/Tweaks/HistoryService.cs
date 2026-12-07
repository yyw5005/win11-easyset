using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Tweaks;

/// <summary>一条可撤销的操作记录。</summary>
public sealed partial class HistoryEntry : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Time { get; set; } = DateTime.Now;
    /// <summary>tweak / registry / service / task / dns</summary>
    public string Kind { get; set; } = "tweak";
    public string Title { get; set; } = "";
    public string? TweakId { get; set; }
    public string? FromKey { get; set; }
    public string? ToKey { get; set; }
    public string FromLabel { get; set; } = "";
    public string ToLabel { get; set; } = "";
    public RegSnapshot? Snapshot { get; set; }
    public string? BackupFile { get; set; }
    public string? BatchId { get; set; }
    public Dictionary<string, string> Data { get; set; } = new();

    [ObservableProperty] private bool _undone;
    [ObservableProperty] private DateTime? _undoneAt;
    [property: System.Text.Json.Serialization.JsonIgnore]
    [ObservableProperty] private bool _isSelected;

    public string TimeText => Time.ToString("MM-dd HH:mm:ss");
    public string Change => $"{FromLabel} → {ToLabel}";
    public string KindText => Kind switch
    {
        "tweak" => "设置",
        "registry" => "注册表",
        "service" => "服务",
        "task" => "计划任务",
        "dns" => "DNS（域名解析）",
        "oneway" => "记录",
        "power" => "电源",
        "taskbar" => "任务栏",
        "delaystart" => "延迟启动",
        "env" => "环境变量",
        "winget_install" => "安装 winget",
        _ => Kind,
    };
}

/// <summary>
/// 操作历史：每次修改都记录修改前的注册表快照（或旧值），支持撤销单条、批量撤销、回滚到任意一步。
/// 保存在 %LocalAppData%\YiWeiPCToolbox\history.json。
/// </summary>
public static class HistoryService
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<string, Func<HistoryEntry, Task>> UndoHandlers = new();

    public static ObservableCollection<HistoryEntry> Entries { get; } = new();

    /// <summary>注册某类记录的撤销逻辑（服务、计划任务、DNS 等非注册表操作）。</summary>
    public static void RegisterUndo(string kind, Func<HistoryEntry, Task> handler) => UndoHandlers[kind] = handler;

    private static readonly Dictionary<string, Func<HistoryEntry, string>> UndoWarnings = new();

    /// <summary>注册某类记录撤销前必须二次确认的说明（如移除 winget）。</summary>
    public static void RegisterUndoWarning(string kind, Func<HistoryEntry, string> warning) => UndoWarnings[kind] = warning;

    /// <summary>即将撤销的记录里需要特别确认的说明（没有则为空）。</summary>
    public static List<string> GetUndoWarnings(IEnumerable<HistoryEntry> entries) =>
        entries.Where(e => !e.Undone && UndoWarnings.ContainsKey(e.Kind)).Select(e => $"「{e.Title}」：{UndoWarnings[e.Kind](e)}").ToList();

    public static void Load()
    {
        try
        {
            if (!File.Exists(AppInfo.HistoryFile)) return;
            var list = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(AppInfo.HistoryFile)) ?? new();
            Entries.Clear();
            foreach (var e in list.OrderByDescending(e => e.Time)) Entries.Add(e);
        }
        catch (Exception e)
        {
            // v1.8.0：文件损坏时先另存一份，避免下次保存把旧历史覆盖掉
            try { File.Copy(AppInfo.HistoryFile, AppInfo.HistoryFile + $".损坏-{DateTime.Now:yyyyMMdd-HHmmss}.bak", true); } catch { }
            Logger.Warn("读取操作历史失败（已备份原文件）：" + e.Message);
        }
    }

    private static readonly object WriteLock = new();
    private static List<HistoryEntry>? _pending;
    private static bool _writerScheduled;

    /// <summary>
    /// v1.8.0：后台合并保存。调用方（界面线程）只复制一份列表引用，序列化和写盘在后台进行；
    /// 500 毫秒内的多次修改只写一次；先写临时文件再替换，断电或崩溃不会把 history.json 写坏。
    /// </summary>
    public static void Save()
    {
        List<HistoryEntry> snapshot;
        try { snapshot = Entries.Take(1000).ToList(); }
        catch (Exception e) { Logger.Warn("保存操作历史失败：" + e.Message); return; }
        lock (WriteLock)
        {
            _pending = snapshot;
            if (_writerScheduled) return;
            _writerScheduled = true;
        }
        _ = Task.Run(async () =>
        {
            await Task.Delay(500);
            WritePending();
        });
    }

    /// <summary>立即写入还没写盘的历史（退出、崩溃时调用）。</summary>
    public static void Flush() => WritePending();

    private static void WritePending()
    {
        List<HistoryEntry>? snapshot;
        lock (WriteLock)
        {
            snapshot = _pending;
            _pending = null;
            _writerScheduled = false;
            if (snapshot == null) return;
            try
            {
                var tmp = AppInfo.HistoryFile + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, Json));
                File.Move(tmp, AppInfo.HistoryFile, true);
            }
            catch (Exception e)
            {
                Logger.Warn("保存操作历史失败：" + e.Message);
            }
        }
    }

    public static void Add(HistoryEntry entry)
    {
        void Do()
        {
            Entries.Insert(0, entry);
            Save();
        }
        var d = Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) Do(); else d.Invoke(Do);
    }

    /// <summary>撤销单条记录。</summary>
    public static async Task UndoAsync(HistoryEntry entry)
    {
        if (entry.Undone) return;
        await Gate.WaitAsync();
        try
        {
            await UndoCoreAsync(entry);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task UndoCoreAsync(HistoryEntry entry)
    {
        var tweak = entry.TweakId != null ? TweakCatalog.Find(entry.TweakId) : null;
        if (UndoHandlers.TryGetValue(entry.Kind, out var handler))
        {
            await handler(entry);
        }
        else if (entry.Snapshot != null && (tweak == null || tweak.SnapshotUndo))
        {
            await Task.Run(() => entry.Snapshot.Restore());
            tweak?.AfterChange?.Invoke();
            SystemActions.BroadcastSettingChange();
        }
        else if (tweak != null && entry.FromKey != null)
        {
            await tweak.ApplyAsync(entry.FromKey);
        }
        else
        {
            throw new FriendlyException(entry.Kind != "tweak" && entry.Snapshot == null
                ? $"「{entry.Title}」这条记录的类型（{entry.Kind}）在当前版本里没有撤销方法，可能来自更新版本或已移除的功能，请手动还原。"
                : $"「{entry.Title}」修改前的状态未知，无法自动撤销，请手动还原默认值。");
        }

        void Mark()
        {
            entry.Undone = true;
            entry.UndoneAt = DateTime.Now;
            Save();
        }
        var d = Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) Mark(); else d.Invoke(Mark);
        Logger.Success($"已撤销：{entry.Title}（{entry.ToLabel} → {entry.FromLabel}）");
    }

    /// <summary>批量撤销：按时间从新到旧依次撤销，保证多次修改同一项时能回到最初状态。</summary>
    public static async Task<(int Ok, List<string> Errors)> UndoManyAsync(IEnumerable<HistoryEntry> entries)
    {
        var ok = 0;
        var errors = new List<string>();
        await Gate.WaitAsync();
        try
        {
            foreach (var e in entries.Where(e => !e.Undone).OrderByDescending(e => e.Time).ToList())
            {
                try
                {
                    await UndoCoreAsync(e);
                    ok++;
                }
                catch (Exception ex)
                {
                    errors.Add($"{e.Title}：{ex.Message}");
                    Logger.Error($"撤销失败：{e.Title}：{ex.Message}");
                }
            }
        }
        finally
        {
            Gate.Release();
        }
        return (ok, errors);
    }

    /// <summary>回滚到某一步：撤销这一步以及之后的所有修改（回到这一步执行之前的状态）。</summary>
    public static Task<(int Ok, List<string> Errors)> RollbackToAsync(HistoryEntry target) =>
        UndoManyAsync(Entries.Where(e => e.Time >= target.Time));

    public static void Clear()
    {
        Entries.Clear();
        Save();
    }
}

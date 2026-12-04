using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Tweaks;

/// <summary>风险等级：界面上显示为彩色标签。</summary>
public enum RiskLevel
{
    /// <summary>安全：随时可还原，不影响系统稳定性与安全性。</summary>
    Safe,
    /// <summary>需重启 / 注销后生效。</summary>
    NeedRestart,
    /// <summary>有风险：可能降低安全性或影响功能，需要二次确认。</summary>
    Risky,
}

/// <summary>修改后需要的后续动作，用于改动完成后的提示。</summary>
public enum ApplyEffect { None, RestartExplorer, SignOut, Reboot }

public enum TweakCategory
{
    Explorer,
    Taskbar,
    Appearance,
    Privacy,
    System,
    Update,
    Performance,
    Defender,
}

public sealed record CategoryInfo(TweakCategory Category, string Title, string Subtitle, string Glyph);

public static class Categories
{
    public static readonly IReadOnlyList<CategoryInfo> All = new[]
    {
        new CategoryInfo(TweakCategory.Explorer, "资源管理器", "文件扩展名、隐藏文件、经典右键菜单、打开位置与图标缓存", Glyphs.Folder),
        new CategoryInfo(TweakCategory.Taskbar, "任务栏与开始", "任务栏对齐与按钮、合并方式、开始菜单推荐区", Glyphs.TaskView),
        new CategoryInfo(TweakCategory.Appearance, "外观", "深浅色模式、透明效果、经典窗口护眼色", Glyphs.Personalize),
        new CategoryInfo(TweakCategory.Privacy, "隐私与通知", "广告 ID、Web 搜索、诊断数据、锁屏广告与系统建议", Glyphs.Lock),
        new CategoryInfo(TweakCategory.System, "系统与电源", "电源计划、休眠、快速启动、开机磁盘检查、VBS、SmartScreen", Glyphs.Settings),
        new CategoryInfo(TweakCategory.Update, "Windows 更新", "暂停天数、锁定目标版本、驱动与恶意软件删除工具", Glyphs.Sync),
        new CategoryInfo(TweakCategory.Performance, "游戏与性能", "GPU 调度、游戏模式、鼠标加速、视觉效果、多媒体调度", Glyphs.Game),
        new CategoryInfo(TweakCategory.Defender, "Microsoft Defender", "安全中心入口、篡改防护说明、实时保护策略开关", Glyphs.Shield),
    };

    public static CategoryInfo Get(TweakCategory c) => All.First(x => x.Category == c);
}

public enum RegOpKind { Set, DeleteValue, DeleteKey }

/// <summary>一条注册表操作。读取状态时也用它来判断「当前是否处于该选项」。</summary>
public sealed record RegOp(RegOpKind Op, string Path, string? Name, RegKind Kind, object? Value)
{
    /// <summary>值不存在时按此值看待（例如 HideFileExt 缺省即为 1）。</summary>
    public object? MissingAs { get; init; }

    public static RegOp Dword(string path, string name, int value, int? missingAs = null) =>
        new(RegOpKind.Set, path, name, RegKind.DWord, value) { MissingAs = missingAs };

    public static RegOp Str(string path, string? name, string value, string? missingAs = null) =>
        new(RegOpKind.Set, path, name, RegKind.String, value) { MissingAs = missingAs };

    public static RegOp Bin(string path, string name, string hex) =>
        new(RegOpKind.Set, path, name, RegKind.Binary, hex);

    public static RegOp Del(string path, string name, object? equivalent = null, RegKind kind = RegKind.DWord) =>
        new(RegOpKind.DeleteValue, path, name, kind, equivalent);

    public static RegOp DelKey(string path) => new(RegOpKind.DeleteKey, path, null, RegKind.String, null);

    public bool Matches()
    {
        switch (Op)
        {
            case RegOpKind.DeleteKey:
                return !RegistryHelper.KeyExists(Path);
            case RegOpKind.DeleteValue:
            {
                var (exists, _, data) = RegistryHelper.GetValueEx(Path, Name);
                if (!exists) return true;
                // 值存在但等于 Windows 默认值时，也视为「默认」
                return Value != null && RegistryHelper.ValueEquals(data, Value, Kind);
            }
            default:
            {
                var (exists, _, data) = RegistryHelper.GetValueEx(Path, Name);
                if (!exists) return MissingAs != null && RegistryHelper.ValueEquals(MissingAs, Value!, Kind);
                return RegistryHelper.ValueEquals(data, Value!, Kind);
            }
        }
    }

    public void Execute(string? settingsUri)
    {
        switch (Op)
        {
            case RegOpKind.DeleteKey:
                RegistryHelper.DeleteKeyTree(Path, settingsUri);
                break;
            case RegOpKind.DeleteValue:
                RegistryHelper.DeleteValue(Path, Name, settingsUri);
                break;
            default:
                RegistryHelper.SetValue(Path, Name, Value!, Kind, settingsUri);
                break;
        }
    }

    public RegTarget Target => Op == RegOpKind.DeleteKey ? RegTarget.Tree(Path) : RegTarget.Values(Path, Name ?? "");

    public string Describe() => Op switch
    {
        RegOpKind.DeleteKey => $"删除键 {Path}",
        RegOpKind.DeleteValue => $"删除 {Path} → {(string.IsNullOrEmpty(Name) ? "(默认)" : Name)}",
        _ => $"{Path} → {(string.IsNullOrEmpty(Name) ? "(默认)" : Name)} = {FormatValue()}",
    };

    private string FormatValue() => Value switch
    {
        string s when Kind == RegKind.Binary => s,
        string s => $"\"{s}\"",
        int i => $"{i} (0x{unchecked((uint)i):X})",
        _ => Convert.ToString(Value) ?? "",
    };
}

public sealed record TweakOption(string Key, string Label, IReadOnlyList<RegOp> Ops)
{
    public TweakOption(string key, string label, params RegOp[] ops) : this(key, label, (IReadOnlyList<RegOp>)ops) { }
    public override string ToString() => Label;
}

public sealed record TweakAction(string Label, string Glyph, Func<Task<string?>> Run, bool Primary = false);

/// <summary>
/// 一个可调整的设置项。所有设置项集中定义在 <see cref="TweakCatalog"/>。
/// <para>开关类设置：选项 Key 固定为 "on"/"off"，"on" 表示标题所述功能处于开启状态。</para>
/// </summary>
public abstract class Tweak
{
    public required string Id { get; init; }
    public required TweakCategory Category { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.Safe;
    public ApplyEffect Effect { get; init; } = ApplyEffect.None;
    public string[] Keywords { get; init; } = Array.Empty<string>();
    public string Glyph { get; init; } = Glyphs.Settings;
    /// <summary>被系统拦截时，引导用户去的系统设置页（ms-settings:...）。</summary>
    public string? SettingsUri { get; init; }
    /// <summary>需要的最低系统内部版本号（如 22621 = 22H2）。</summary>
    public int MinBuild { get; init; }
    public string? MinBuildNote { get; init; }
    /// <summary>有风险项在应用前需要用户阅读并确认的说明。</summary>
    public string? ConfirmText { get; init; }
    /// <summary>Windows 默认值对应的选项 Key（用于「还原默认」）。为空表示无法定义默认值（纯动作）。</summary>
    public string? DefaultKey { get; init; }
    /// <summary>「推荐方案」中使用的选项 Key；为空表示不在推荐方案中。只有 Risk=Safe 的项才会被纳入。</summary>
    public string? RecommendedKey { get; init; }
    /// <summary>附加按钮（如「打开设置」「重启资源管理器」）。纯动作项只有按钮没有开关。</summary>
    public IReadOnlyList<TweakAction> Actions { get; init; } = Array.Empty<TweakAction>();
    /// <summary>应用或撤销后执行的刷新动作（如让鼠标设置立即生效）。</summary>
    public Action? AfterChange { get; init; }

    public abstract IReadOnlyList<TweakOption> Options { get; }

    public bool IsActionOnly => Options.Count == 0;
    public bool IsToggle => Options.Count == 2 && Options.Any(o => o.Key == "on") && Options.Any(o => o.Key == "off");
    public bool IsSupported => MinBuild == 0 || SystemActions.OsBuild >= MinBuild;
    public CategoryInfo CategoryInfo => Categories.Get(Category);

    private string? _initials;
    public string SearchInitials => _initials ??= Pinyin.Initials(Title + " " + string.Join(" ", Keywords));

    public TweakOption? Option(string? key) => Options.FirstOrDefault(o => o.Key == key);
    public string LabelOf(string? key) => key == null ? "未知 / 自定义" : Option(key)?.Label ?? key;

    /// <summary>读取当前状态，返回匹配的选项 Key；都不匹配返回 null（用户自定义过的值）。</summary>
    public abstract string? ReadState();

    /// <summary>应用指定选项。</summary>
    public abstract Task ApplyAsync(string key);

    /// <summary>该项涉及的注册表位置（用于自动备份与快照撤销）。</summary>
    public abstract IEnumerable<RegTarget> BackupTargets();

    /// <summary>撤销时能否只靠注册表快照恢复。命令类设置返回 false，改为重新应用旧选项。</summary>
    public virtual bool SnapshotUndo => true;

    /// <summary>附加的实时状态说明（如 VBS 当前是否在运行）。</summary>
    public Func<string?>? StatusProvider { get; init; }

    /// <summary>描述某个选项会做哪些修改（对比清单里展示）。</summary>
    public virtual IEnumerable<string> DescribeChanges(string key) =>
        Option(key)?.Ops.Select(o => o.Describe()) ?? Enumerable.Empty<string>();
}

/// <summary>纯注册表设置项：选项 = 一组注册表操作。</summary>
public sealed class RegistryTweak : Tweak
{
    public required IReadOnlyList<TweakOption> Choices { get; init; }
    public override IReadOnlyList<TweakOption> Options => Choices;

    public override string? ReadState()
    {
        foreach (var o in Choices)
            if (o.Ops.All(op => op.Matches())) return o.Key;
        return null;
    }

    public override Task ApplyAsync(string key) => Task.Run(() =>
    {
        var opt = Option(key) ?? throw new ArgumentException($"未知选项 {key}");
        foreach (var op in opt.Ops) op.Execute(SettingsUri);
        AfterChange?.Invoke();
        SystemActions.BroadcastSettingChange();
    });

    public override IEnumerable<RegTarget> BackupTargets() => Choices.SelectMany(c => c.Ops).Select(o => o.Target);
}

/// <summary>自定义逻辑的设置项（执行系统命令、需要动态值等）。</summary>
public sealed class CustomTweak : Tweak
{
    public IReadOnlyList<TweakOption> Choices { get; init; } = Array.Empty<TweakOption>();
    public override IReadOnlyList<TweakOption> Options => Choices;
    public Func<string?> Read { get; init; } = () => null;
    public Func<string, Task> Apply { get; init; } = _ => Task.CompletedTask;
    public IReadOnlyList<RegTarget> Targets { get; init; } = Array.Empty<RegTarget>();
    public bool UndoBySnapshot { get; init; }
    public Func<string, IEnumerable<string>>? Describe { get; init; }

    public override string? ReadState() => Read();
    public override async Task ApplyAsync(string key)
    {
        await Apply(key);
        AfterChange?.Invoke();
    }
    public override IEnumerable<RegTarget> BackupTargets() => Targets;
    public override bool SnapshotUndo => UndoBySnapshot;
    public override IEnumerable<string> DescribeChanges(string key) =>
        Describe?.Invoke(key) ?? new[] { $"设置为「{LabelOf(key)}」" };
}

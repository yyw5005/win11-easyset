using System.Text.RegularExpressions;
using YiWeiPCToolbox.Core;
using static YiWeiPCToolbox.Tweaks.RegOp;

namespace YiWeiPCToolbox.Tweaks;

/// <summary>
/// 全部设置项的集中定义（数据表）。
/// 每一项都写明：注册表位置与取值、Windows 默认值、风险、生效方式。
/// 只使用 Windows 11 23H2 / 24H2 上公开、已知有效的注册表键与系统命令；说明文字均为本项目原创。
/// </summary>
public static partial class TweakCatalog
{
    // ---- 常用注册表路径 ----
    private const string Adv = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string ExplorerCU = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer";
    private const string SearchCU = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Search";
    private const string SearchSettings = @"HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings";
    private const string Cdm = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string Personalize = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string WuPolicy = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string DeviceGuard = @"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard";
    private const string Hvci = @"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";
    private const string SessionManager = @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager";
    private const string SystemProfile = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string ClassicMenuClsid = @"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
    // v1.5.1：2026 年 11 月累积更新 KB5132061（24H2/25H2/26H2）换了新的可自定义右键菜单，只覆盖上面一个 CLSID 已不够，需同时覆盖这个（社区资料，未在真机验证）
    private const string ClassicMenuClsid2 = @"HKCU\Software\Classes\CLSID\{51668040-5e31-4023-bbe3-149163bd80f1}";

    // ---- 电源计划 GUID（Windows 内置方案） ----
    public const string PlanBalanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    public const string PlanHighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635b";
    public const string PlanUltimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";

    private static IReadOnlyList<Tweak>? _all;
    public static IReadOnlyList<Tweak> All => _all ??= Build();

    public static Tweak? Find(string id) => All.FirstOrDefault(t => t.Id == id);
    public static IEnumerable<Tweak> InCategory(TweakCategory c) => All.Where(t => t.Category == c);

    /// <summary>推荐方案：只包含风险为「安全」且定义了推荐值的项目。</summary>
    public static IEnumerable<Tweak> Recommended =>
        All.Where(t => t.Risk == RiskLevel.Safe && t.RecommendedKey != null && t.IsSupported);

    private static RegistryTweak Toggle(string id, TweakCategory cat, string title, string desc,
        RegOp[] on, RegOp[] off, string defaultKey = "off", string? recommended = null,
        RiskLevel risk = RiskLevel.Safe, ApplyEffect effect = ApplyEffect.None, string glyph = Glyphs.Settings,
        string[]? keywords = null, int minBuild = 0, string? settingsUri = null, string? confirm = null,
        IReadOnlyList<TweakAction>? actions = null, Action? after = null, Func<string?>? status = null) => new()
    {
        Id = id, Category = cat, Title = title, Description = desc, Risk = risk, Effect = effect, Glyph = glyph,
        Keywords = keywords ?? Array.Empty<string>(), MinBuild = minBuild, SettingsUri = settingsUri,
        ConfirmText = confirm, DefaultKey = defaultKey, RecommendedKey = recommended,
        Actions = actions ?? Array.Empty<TweakAction>(), AfterChange = after, StatusProvider = status,
        MinBuildNote = minBuild > 0 ? BuildName(minBuild) : null,
        Choices = new[] { new TweakOption("on", "开", on), new TweakOption("off", "关", off) },
    };

    private static RegistryTweak Choice(string id, TweakCategory cat, string title, string desc,
        TweakOption[] options, string defaultKey, string? recommended = null, RiskLevel risk = RiskLevel.Safe,
        ApplyEffect effect = ApplyEffect.None, string glyph = Glyphs.Settings, string[]? keywords = null,
        int minBuild = 0, string? settingsUri = null, IReadOnlyList<TweakAction>? actions = null) => new()
    {
        Id = id, Category = cat, Title = title, Description = desc, Risk = risk, Effect = effect, Glyph = glyph,
        Keywords = keywords ?? Array.Empty<string>(), MinBuild = minBuild, SettingsUri = settingsUri,
        DefaultKey = defaultKey, RecommendedKey = recommended, Actions = actions ?? Array.Empty<TweakAction>(),
        MinBuildNote = minBuild > 0 ? BuildName(minBuild) : null,
        Choices = options,
    };

    private static string BuildName(int build) => build switch
    {
        >= 26100 => "需要 Windows 11 24H2 及以上",
        >= 22631 => "需要 Windows 11 23H2 及以上",
        >= 22621 => "需要 Windows 11 22H2 及以上",
        _ => "需要 Windows 11",
    };

    private static TweakAction OpenSettings(string label, string uri) =>
        new(label, Glyphs.OpenInNewWindow, () => { ProcessRunner.ShellOpen(uri); return Task.FromResult<string?>(null); });

    private static List<Tweak> Build()
    {
        var list = new List<Tweak>();

        // =====================================================================
        // 资源管理器
        // =====================================================================
        const TweakCategory ex = TweakCategory.Explorer;

        list.Add(Toggle("explorer.classic_context_menu", ex, "使用 Win10 经典右键菜单",
            "右键直接显示完整菜单，不再需要点击「显示更多选项」。原理是在当前用户下注册空的 COM 服务器覆盖新菜单。v1.5.1 起同时覆盖 2026 年 11 月更新（KB5132061）后的新菜单；以前开过、更新后失效的，这里会显示为未开启，重新打开一次即可。",
            on: new[] { Str(ClassicMenuClsid + @"\InprocServer32", null, ""), Str(ClassicMenuClsid2 + @"\InprocServer32", null, "") },
            off: new[] { DelKey(ClassicMenuClsid), DelKey(ClassicMenuClsid2) },
            effect: ApplyEffect.RestartExplorer, glyph: Glyphs.BulletedList, minBuild: 22000,
            keywords: new[] { "右键", "菜单", "显示更多选项", "context menu" }));

        list.Add(Toggle("explorer.show_extensions", ex, "显示文件扩展名",
            "在文件名后显示 .txt、.exe 等扩展名，便于识别伪装成文档的可执行文件。修改后刷新窗口（F5）即可看到效果。",
            on: new[] { Dword(Adv, "HideFileExt", 0, 1) },
            off: new[] { Dword(Adv, "HideFileExt", 1, 1) },
            recommended: "on", glyph: Glyphs.Tag, keywords: new[] { "后缀", "扩展名", "extension" }));

        list.Add(Toggle("explorer.show_hidden", ex, "显示隐藏的文件和文件夹",
            "显示带有「隐藏」属性的文件与文件夹（如 AppData）。",
            on: new[] { Dword(Adv, "Hidden", 1, 2) },
            off: new[] { Dword(Adv, "Hidden", 2, 2) },
            glyph: Glyphs.View, keywords: new[] { "隐藏文件", "hidden" }));

        list.Add(Toggle("explorer.show_protected_os", ex, "显示受保护的操作系统文件",
            "显示 desktop.ini、pagefile.sys 等系统文件。看得见就可能被误删，平时建议保持关闭。",
            on: new[] { Dword(Adv, "ShowSuperHidden", 1, 0) },
            off: new[] { Dword(Adv, "ShowSuperHidden", 0, 0) },
            risk: RiskLevel.Risky, glyph: Glyphs.Hide,
            confirm: "开启后系统关键文件会出现在文件夹中，误删或移动可能导致系统无法启动。确定要显示吗？",
            keywords: new[] { "系统文件", "超级隐藏" }));

        list.Add(Choice("explorer.launch_to", ex, "打开资源管理器时显示",
            "按 Win+E 或点击任务栏文件夹图标时默认打开的位置。",
            new[]
            {
                new TweakOption("thispc", "此电脑", Dword(Adv, "LaunchTo", 1, 2)),
                new TweakOption("home", "主文件夹（默认）", Dword(Adv, "LaunchTo", 2, 2)),
                new TweakOption("downloads", "下载", Dword(Adv, "LaunchTo", 3, 2)),
            }, defaultKey: "home", glyph: Glyphs.FileExplorer, keywords: new[] { "此电脑", "快速访问", "主页" }));

        list.Add(Toggle("explorer.compact_mode", ex, "紧凑视图",
            "减小文件列表的行间距，一屏显示更多文件（与资源管理器「查看 > 紧凑视图」相同）。",
            on: new[] { Dword(Adv, "UseCompactMode", 1, 0) },
            off: new[] { Dword(Adv, "UseCompactMode", 0, 0) },
            glyph: Glyphs.Sort, keywords: new[] { "间距" }));

        list.Add(Toggle("explorer.item_checkboxes", ex, "使用复选框选择项目",
            "在文件图标左上角显示复选框，方便用鼠标或触屏多选。",
            on: new[] { Dword(Adv, "AutoCheckSelect", 1, 0) },
            off: new[] { Dword(Adv, "AutoCheckSelect", 0, 0) },
            glyph: Glyphs.CheckList, keywords: new[] { "勾选", "多选" }));

        list.Add(Toggle("explorer.show_recent", ex, "主文件夹显示最近使用的文件",
            "关闭后「主文件夹 / 快速访问」不再列出最近打开过的文件，保护隐私。",
            on: new[] { Dword(ExplorerCU, "ShowRecent", 1, 1) },
            off: new[] { Dword(ExplorerCU, "ShowRecent", 0, 1) },
            defaultKey: "on", glyph: Glyphs.Clock, keywords: new[] { "最近", "快速访问", "隐私" }));

        list.Add(Toggle("explorer.shortcut_suffix", ex, "新建快捷方式时不添加「- 快捷方式」",
            "创建快捷方式时直接使用原文件名，不再追加「- 快捷方式」字样。",
            on: new[] { Str(ExplorerCU + @"\NamingTemplates", "ShortcutNameTemplate", "\"%s.lnk\"") },
            off: new[] { Del(ExplorerCU + @"\NamingTemplates", "ShortcutNameTemplate", kind: RegKind.String) },
            effect: ApplyEffect.RestartExplorer, glyph: Glyphs.Link, keywords: new[] { "快捷方式", "后缀" }));

        list.Add(new CustomTweak
        {
            Id = "explorer.icon_cache", Category = ex, Title = "刷新图标缓存",
            Description = "图标显示错乱、变成白板时使用：结束资源管理器，删除图标与缩略图缓存数据库，清理托盘图标记忆后自动重启资源管理器。",
            Glyph = Glyphs.Refresh, Effect = ApplyEffect.None, Keywords = new[] { "白图标", "缩略图", "iconcache" },
            Actions = new[]
            {
                new TweakAction("立即刷新", Glyphs.Refresh, async () =>
                {
                    await SystemActions.RebuildIconCacheAsync();
                    return "图标缓存已重建";
                }, true),
            },
        });

        list.Add(new CustomTweak
        {
            Id = "explorer.restart", Category = ex, Title = "重启资源管理器",
            Description = "让任务栏、右键菜单等设置立即生效。桌面和任务栏会短暂消失后恢复，已打开的文件夹窗口会关闭。",
            Glyph = Glyphs.Sync, Keywords = new[] { "explorer", "任务栏卡死" },
            Actions = new[]
            {
                new TweakAction("立即重启", Glyphs.Sync, async () =>
                {
                    await SystemActions.RestartExplorerAsync();
                    return "资源管理器已重启";
                }, true),
            },
        });

        // =====================================================================
        // 任务栏与开始
        // =====================================================================
        const TweakCategory tb = TweakCategory.Taskbar;

        list.Add(Choice("taskbar.align", tb, "任务栏对齐方式",
            "任务栏图标靠左（Win10 风格）或居中（Win11 默认）。",
            new[]
            {
                new TweakOption("left", "靠左", Dword(Adv, "TaskbarAl", 0, 1)),
                new TweakOption("center", "居中（默认）", Dword(Adv, "TaskbarAl", 1, 1)),
            }, defaultKey: "center", glyph: Glyphs.TaskView, minBuild: 22000, settingsUri: "ms-settings:taskbar",
            keywords: new[] { "居左", "居中", "对齐" }));

        list.Add(Choice("taskbar.search", tb, "任务栏搜索",
            "任务栏上搜索入口的样式。「图标和标签」需要 24H2。",
            new[]
            {
                new TweakOption("hidden", "隐藏", Dword(SearchCU, "SearchboxTaskbarMode", 0, 2)),
                new TweakOption("icon", "仅图标", Dword(SearchCU, "SearchboxTaskbarMode", 1, 2)),
                new TweakOption("box", "搜索框（默认）", Dword(SearchCU, "SearchboxTaskbarMode", 2, 2)),
                new TweakOption("label", "图标和标签", Dword(SearchCU, "SearchboxTaskbarMode", 3, 2)),
            }, defaultKey: "box", glyph: Glyphs.Search, settingsUri: "ms-settings:taskbar",
            keywords: new[] { "搜索按钮", "搜索框" }));

        list.Add(Toggle("taskbar.task_view", tb, "显示「任务视图」按钮",
            "任务栏上的多桌面 / 任务视图按钮（Win+Tab 同样可用）。",
            on: new[] { Dword(Adv, "ShowTaskViewButton", 1, 1) },
            off: new[] { Dword(Adv, "ShowTaskViewButton", 0, 1) },
            defaultKey: "on", glyph: Glyphs.TaskView, settingsUri: "ms-settings:taskbar", keywords: new[] { "多桌面" }));

        list.Add(Toggle("taskbar.widgets", tb, "显示「小组件」按钮",
            "任务栏左侧的天气 / 资讯小组件按钮。注意：24H2 的 UCPD 保护可能拒绝修改此项，届时请用「打开系统设置」手动关闭，或使用下方「禁用小组件（组策略）」。",
            on: new[] { Dword(Adv, "TaskbarDa", 1, 1) },
            off: new[] { Dword(Adv, "TaskbarDa", 0, 1) },
            defaultKey: "on", glyph: Glyphs.Tiles, settingsUri: "ms-settings:taskbar",
            keywords: new[] { "天气", "资讯", "widgets", "ucpd" },
            actions: new[] { OpenSettings("打开系统设置", "ms-settings:taskbar") }));

        list.Add(Toggle("taskbar.widgets_policy", tb, "禁用小组件（组策略）",
            "通过官方策略「允许小组件」彻底关闭小组件功能及其后台进程，不受 UCPD 影响。注销后生效。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests") },
            effect: ApplyEffect.SignOut, glyph: Glyphs.Tiles, keywords: new[] { "小组件", "widgets", "资讯" }));

        list.Add(Toggle("taskbar.copilot_button", tb, "显示 Copilot 按钮",
            "23H2 任务栏上的 Copilot 按钮。24H2 起 Copilot 改为普通应用，此开关可能不再有效。",
            on: new[] { Dword(Adv, "ShowCopilotButton", 1, 1) },
            off: new[] { Dword(Adv, "ShowCopilotButton", 0, 1) },
            defaultKey: "on", glyph: Glyphs.Robot, minBuild: 22631, settingsUri: "ms-settings:taskbar",
            keywords: new[] { "copilot", "ai" }));

        list.Add(Toggle("taskbar.copilot_policy", tb, "关闭 Windows Copilot（策略）",
            "使用「关闭 Windows Copilot」用户策略，隐藏 Copilot 入口并阻止快捷键调用。",
            on: new[] { Dword(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1) },
            off: new[] { Del(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot") },
            effect: ApplyEffect.RestartExplorer, glyph: Glyphs.Robot, keywords: new[] { "copilot", "ai" }));

        list.Add(Choice("taskbar.combine", tb, "合并任务栏按钮并隐藏标签",
            "同一程序的多个窗口是否合并为一个按钮，以及是否显示窗口标题。同时作用于主屏和其它显示器。",
            new[]
            {
                new TweakOption("always", "始终合并（默认）", Dword(Adv, "TaskbarGlomLevel", 0, 0), Dword(Adv, "MMTaskbarGlomLevel", 0, 0)),
                new TweakOption("full", "任务栏占满时", Dword(Adv, "TaskbarGlomLevel", 1, 0), Dword(Adv, "MMTaskbarGlomLevel", 1, 0)),
                new TweakOption("never", "从不合并", Dword(Adv, "TaskbarGlomLevel", 2, 0), Dword(Adv, "MMTaskbarGlomLevel", 2, 0)),
            }, defaultKey: "always", glyph: Glyphs.TaskView, minBuild: 22631, settingsUri: "ms-settings:taskbar",
            keywords: new[] { "合并", "标签", "从不合并" }));

        list.Add(Toggle("taskbar.clock_seconds", tb, "系统托盘时钟显示秒",
            "在任务栏右下角时间中显示秒数（会略微增加耗电）。",
            on: new[] { Dword(Adv, "ShowSecondsInSystemClock", 1, 0) },
            off: new[] { Dword(Adv, "ShowSecondsInSystemClock", 0, 0) },
            glyph: Glyphs.Clock, minBuild: 22621, effect: ApplyEffect.RestartExplorer, keywords: new[] { "时钟", "秒" }));

        list.Add(Toggle("taskbar.end_task", tb, "任务栏右键「结束任务」",
            "在任务栏程序按钮的右键菜单中加入「结束任务」，无需打开任务管理器即可强制关闭无响应程序。",
            on: new[] { Dword(Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, 0) },
            off: new[] { Dword(Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 0, 0) },
            glyph: Glyphs.Cancel, minBuild: 22631, keywords: new[] { "结束任务", "强制关闭" }));

        list.Add(Choice("start.layout", tb, "开始菜单布局",
            "调整开始菜单中「已固定」与「推荐」两个区域的比例。",
            new[]
            {
                new TweakOption("default", "默认", Dword(Adv, "Start_Layout", 0, 0)),
                new TweakOption("pins", "更多固定项", Dword(Adv, "Start_Layout", 1, 0)),
                new TweakOption("recs", "更多推荐项", Dword(Adv, "Start_Layout", 2, 0)),
            }, defaultKey: "default", glyph: Glyphs.AllApps, minBuild: 22621, settingsUri: "ms-settings:personalization-start",
            keywords: new[] { "开始菜单", "推荐", "固定" }));

        list.Add(Toggle("start.recent_docs", tb, "推荐区显示最近打开的项目",
            "开始菜单推荐区、跳转列表与资源管理器中显示最近打开的文件。",
            on: new[] { Dword(Adv, "Start_TrackDocs", 1, 1) },
            off: new[] { Dword(Adv, "Start_TrackDocs", 0, 1) },
            defaultKey: "on", glyph: Glyphs.Clock, settingsUri: "ms-settings:personalization-start",
            keywords: new[] { "开始菜单", "推荐", "最近" }));

        list.Add(Toggle("start.iris", tb, "推荐区显示提示与应用推荐",
            "开始菜单推荐区中出现的技巧、快捷方式与新应用推广。",
            on: new[] { Dword(Adv, "Start_IrisRecommendations", 1, 1) },
            off: new[] { Dword(Adv, "Start_IrisRecommendations", 0, 1) },
            defaultKey: "on", recommended: "off", glyph: Glyphs.Lightbulb, minBuild: 22631,
            keywords: new[] { "开始菜单", "推荐", "广告" }));

        list.Add(Toggle("start.account_notifications", tb, "开始菜单显示账户相关通知",
            "开始菜单头像处的 Microsoft 账户提醒（如备份、订阅推广）。",
            on: new[] { Dword(Adv, "Start_AccountNotifications", 1, 1) },
            off: new[] { Dword(Adv, "Start_AccountNotifications", 0, 1) },
            defaultKey: "on", recommended: "off", glyph: Glyphs.Contact, minBuild: 22631,
            keywords: new[] { "账户", "通知", "广告" }));

        // =====================================================================
        // 外观
        // =====================================================================
        const TweakCategory ap = TweakCategory.Appearance;

        // v1.5：DPI 修复（对应「设置 → 显示 → 缩放 → 修复应用模糊」）
        list.Add(Toggle("appearance.fix_blurry", ap, "修复应用显示模糊",
            "让 Windows 尝试修复在高分辨率屏幕或多显示器下显示模糊的旧程序（系统自带功能，对应设置里的「修复应用，使其不模糊」）。重新打开程序后生效。",
            on: new[] { Dword(@"HKCU\Control Panel\Desktop", "EnablePerProcessSystemDPI", 1) },
            off: new[] { Dword(@"HKCU\Control Panel\Desktop", "EnablePerProcessSystemDPI", 0) },
            glyph: Glyphs.Display, settingsUri: "ms-settings:display-advanced", keywords: new[] { "dpi", "模糊", "缩放", "高分屏", "字体发虚" }));

        list.Add(Choice("appearance.app_mode", ap, "应用颜色模式",
            "应用窗口（设置、资源管理器、记事本等）使用浅色或深色。新版记事本也可在其「设置 > 应用主题」单独选择深色。",
            new[]
            {
                new TweakOption("light", "浅色（默认）", Dword(Personalize, "AppsUseLightTheme", 1, 1)),
                new TweakOption("dark", "深色", Dword(Personalize, "AppsUseLightTheme", 0, 1)),
            }, defaultKey: "light", glyph: Glyphs.Brightness, settingsUri: "ms-settings:colors",
            keywords: new[] { "深色模式", "暗黑", "dark", "记事本" }));

        list.Add(Choice("appearance.system_mode", ap, "Windows 颜色模式",
            "任务栏、开始菜单与操作中心使用浅色或深色。",
            new[]
            {
                new TweakOption("light", "浅色（默认）", Dword(Personalize, "SystemUsesLightTheme", 1, 1)),
                new TweakOption("dark", "深色", Dword(Personalize, "SystemUsesLightTheme", 0, 1)),
            }, defaultKey: "light", glyph: Glyphs.Brightness, settingsUri: "ms-settings:colors",
            keywords: new[] { "深色模式", "任务栏颜色", "dark" }));

        list.Add(Toggle("appearance.transparency", ap, "透明效果",
            "窗口与任务栏的亚克力 / 云母半透明效果。关闭可略微降低老显卡的负担。",
            on: new[] { Dword(Personalize, "EnableTransparency", 1, 1) },
            off: new[] { Dword(Personalize, "EnableTransparency", 0, 1) },
            defaultKey: "on", glyph: Glyphs.Color, keywords: new[] { "透明", "毛玻璃", "云母" }));

        list.Add(Toggle("appearance.accent_taskbar", ap, "在开始和任务栏上显示强调色",
            "使用系统强调色给任务栏和开始菜单着色（需要 Windows 颜色模式为深色）。",
            on: new[] { Dword(Personalize, "ColorPrevalence", 1, 0) },
            off: new[] { Dword(Personalize, "ColorPrevalence", 0, 0) },
            glyph: Glyphs.Color, keywords: new[] { "强调色", "主题色" }));

        list.Add(Choice("appearance.window_color", ap, "经典窗口背景色（护眼色）",
            "修改经典 Win32 窗口与旧版记事本的文本区背景色。新版记事本、浏览器不受影响。注销后完全生效。",
            new[]
            {
                new TweakOption("white", "白色（默认）", Str(@"HKCU\Control Panel\Colors", "Window", "255 255 255", "255 255 255")),
                new TweakOption("beige", "米黄", Str(@"HKCU\Control Panel\Colors", "Window", "239 231 217", "255 255 255")),
                new TweakOption("green", "豆沙绿", Str(@"HKCU\Control Panel\Colors", "Window", "202 234 206", "255 255 255")),
            }, defaultKey: "white", effect: ApplyEffect.SignOut, glyph: Glyphs.Color,
            keywords: new[] { "护眼", "记事本", "背景色", "豆沙绿" }));

        // =====================================================================
        // 隐私与通知
        // =====================================================================
        const TweakCategory pv = TweakCategory.Privacy;

        list.Add(Toggle("privacy.advertising_id", pv, "关闭广告 ID",
            "阻止应用使用广告 ID 为你推送个性化广告。",
            on: new[] { Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1) },
            off: new[] { Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1, 1) },
            recommended: "on", glyph: Glyphs.Megaphone, settingsUri: "ms-settings:privacy-general",
            keywords: new[] { "广告", "追踪" }));

        list.Add(Toggle("privacy.web_search", pv, "关闭开始菜单 Web 搜索",
            "开始菜单 / 任务栏搜索只搜本机，不再混入 Bing 网页结果与搜索建议。重启资源管理器后生效。",
            on: new[]
            {
                Dword(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1),
                Dword(SearchCU, "BingSearchEnabled", 0),
            },
            off: new[]
            {
                Del(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions"),
                Del(SearchCU, "BingSearchEnabled", 1),
            },
            recommended: "on", effect: ApplyEffect.RestartExplorer, glyph: Glyphs.Globe,
            keywords: new[] { "bing", "必应", "网页搜索" }));

        list.Add(Toggle("privacy.cloud_search", pv, "关闭云内容搜索",
            "Windows 搜索不再检索 OneDrive、Outlook 等 Microsoft 账户 / 工作账户中的云端内容。",
            on: new[] { Dword(SearchSettings, "IsMSACloudSearchEnabled", 0, 1), Dword(SearchSettings, "IsAADCloudSearchEnabled", 0, 1) },
            off: new[] { Dword(SearchSettings, "IsMSACloudSearchEnabled", 1, 1), Dword(SearchSettings, "IsAADCloudSearchEnabled", 1, 1) },
            recommended: "on", glyph: Glyphs.Cloud, settingsUri: "ms-settings:search-permissions",
            keywords: new[] { "云搜索", "onedrive" }));

        list.Add(Toggle("privacy.search_highlights", pv, "关闭搜索要点（热点）",
            "搜索框与搜索面板中不再显示节日插画、热门话题等动态内容。",
            on: new[] { Dword(SearchSettings, "IsDynamicSearchBoxEnabled", 0, 1) },
            off: new[] { Dword(SearchSettings, "IsDynamicSearchBoxEnabled", 1, 1) },
            recommended: "on", glyph: Glyphs.Lightbulb, settingsUri: "ms-settings:search-permissions",
            keywords: new[] { "热点", "搜索亮点", "热搜" }));

        list.Add(Toggle("privacy.telemetry", pv, "诊断数据仅发送「必需」级别",
            "通过策略把诊断数据限制为最低的必需（基础）级别，不再发送可选诊断数据。参与 Windows 预览体验计划需要可选数据。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry") },
            recommended: "on", glyph: Glyphs.Diagnostic, settingsUri: "ms-settings:privacy-feedback",
            keywords: new[] { "遥测", "诊断", "telemetry", "隐私" }));

        list.Add(Toggle("privacy.tailored", pv, "关闭量身定制的体验",
            "不允许 Microsoft 根据诊断数据向你推送个性化提示、广告与建议。",
            on: new[] { Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1) },
            off: new[] { Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 1, 1) },
            recommended: "on", glyph: Glyphs.People, keywords: new[] { "个性化", "广告" }));

        list.Add(Toggle("privacy.feedback", pv, "不再询问反馈",
            "Windows 不再弹出「你愿意推荐 Windows 吗」之类的反馈请求。",
            on: new[] { Dword(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0) },
            off: new[] { Del(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod") },
            recommended: "on", glyph: Glyphs.Feedback, keywords: new[] { "反馈", "问卷" }));

        list.Add(Toggle("privacy.activity_history", pv, "关闭活动历史记录",
            "不再在本机记录和上传你打开过的应用、文件与网页活动。",
            on: new[]
            {
                Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0),
                Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0),
            },
            off: new[]
            {
                Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities"),
                Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities"),
            },
            recommended: "on", glyph: Glyphs.History, keywords: new[] { "活动", "时间线" }));

        list.Add(Toggle("privacy.inking_typing", pv, "关闭墨迹书写与键入个性化",
            "不再收集手写与键入习惯来生成个人词典（对应设置中的「自定义墨迹书写和键入字典」）。",
            on: new[]
            {
                Dword(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0),
                Dword(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, 0),
                Dword(@"HKCU\Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, 1),
                Dword(@"HKCU\Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0, 1),
            },
            off: new[]
            {
                Dword(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 0, 0),
                Dword(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 0, 0),
                Dword(@"HKCU\Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 1, 1),
                Dword(@"HKCU\Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 1, 1),
            },
            recommended: "on", glyph: Glyphs.Edit, settingsUri: "ms-settings:privacy-speechtyping",
            keywords: new[] { "墨迹", "键入", "词典" }));

        list.Add(Toggle("privacy.recall", pv, "禁用 Recall 快照",
            "通过策略关闭 Copilot+ PC 上的「回顾（Recall）」屏幕快照功能。普通电脑上此项无副作用。",
            on: new[] { Dword(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1) },
            off: new[] { Del(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis") },
            recommended: "on", glyph: Glyphs.Robot, minBuild: 26100, keywords: new[] { "recall", "回顾", "快照", "ai" }));

        list.Add(Toggle("privacy.lockscreen_ads", pv, "关闭锁屏广告与趣味知识",
            "锁屏界面不再叠加「趣味知识、提示和技巧」等推广内容。Windows 聚焦壁纸本身不受影响。",
            on: new[] { Dword(Cdm, "RotatingLockScreenOverlayEnabled", 0, 1), Dword(Cdm, "SubscribedContent-338387Enabled", 0, 1) },
            off: new[] { Dword(Cdm, "RotatingLockScreenOverlayEnabled", 1, 1), Dword(Cdm, "SubscribedContent-338387Enabled", 1, 1) },
            recommended: "on", glyph: Glyphs.Lock, settingsUri: "ms-settings:lockscreen",
            keywords: new[] { "锁屏", "广告", "聚焦" }));

        list.Add(Toggle("privacy.tips", pv, "关闭系统提示与建议",
            "关闭使用 Windows 时的提示、设置应用中的建议内容、开始菜单建议以及「完成设备设置」提醒。",
            on: new[]
            {
                Dword(Cdm, "SubscribedContent-338389Enabled", 0, 1),
                Dword(Cdm, "SubscribedContent-338388Enabled", 0, 1),
                Dword(Cdm, "SubscribedContent-353694Enabled", 0, 1),
                Dword(Cdm, "SubscribedContent-353696Enabled", 0, 1),
                Dword(Cdm, "SubscribedContent-310093Enabled", 0, 1),
                Dword(Cdm, "SystemPaneSuggestionsEnabled", 0, 1),
                Dword(Cdm, "SoftLandingEnabled", 0, 1),
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1),
            },
            off: new[]
            {
                Dword(Cdm, "SubscribedContent-338389Enabled", 1, 1),
                Dword(Cdm, "SubscribedContent-338388Enabled", 1, 1),
                Dword(Cdm, "SubscribedContent-353694Enabled", 1, 1),
                Dword(Cdm, "SubscribedContent-353696Enabled", 1, 1),
                Dword(Cdm, "SubscribedContent-310093Enabled", 1, 1),
                Dword(Cdm, "SystemPaneSuggestionsEnabled", 1, 1),
                Dword(Cdm, "SoftLandingEnabled", 1, 1),
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 1, 1),
            },
            recommended: "on", glyph: Glyphs.Lightbulb, settingsUri: "ms-settings:notifications",
            keywords: new[] { "提示", "建议", "广告", "技巧" }));

        list.Add(Toggle("privacy.silent_apps", pv, "禁止自动安装推广应用",
            "阻止系统在后台静默安装推广的第三方应用（如游戏、社交软件）。",
            on: new[]
            {
                Dword(Cdm, "SilentInstalledAppsEnabled", 0, 1),
                Dword(Cdm, "PreInstalledAppsEnabled", 0, 1),
                Dword(Cdm, "OemPreInstalledAppsEnabled", 0, 1),
            },
            off: new[]
            {
                Dword(Cdm, "SilentInstalledAppsEnabled", 1, 1),
                Dword(Cdm, "PreInstalledAppsEnabled", 1, 1),
                Dword(Cdm, "OemPreInstalledAppsEnabled", 1, 1),
            },
            recommended: "on", glyph: Glyphs.Package, keywords: new[] { "推广", "自动安装", "流氓" }));

        list.Add(Toggle("notify.security_center_enhanced", pv, "隐藏安全中心非关键通知",
            "只隐藏「扫描完成、摘要」这类信息性通知，发现威胁等关键警报仍会显示。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender Security Center\Notifications", "DisableEnhancedNotifications", 1) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender Security Center\Notifications", "DisableEnhancedNotifications") },
            recommended: "on", glyph: Glyphs.Ringer, keywords: new[] { "安全中心", "通知", "defender" }));

        list.Add(Toggle("notify.security_center_all", pv, "隐藏安全中心所有通知",
            "通过策略「隐藏所有通知」关闭 Windows 安全中心的全部通知，包括发现威胁时的提醒。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender Security Center\Notifications", "DisableNotifications", 1) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender Security Center\Notifications", "DisableNotifications") },
            risk: RiskLevel.Risky, glyph: Glyphs.Ringer,
            confirm: "开启后，即使 Defender 发现病毒或拦截了威胁，你也不会收到任何通知。确定要隐藏所有安全通知吗？",
            keywords: new[] { "安全中心", "通知", "defender", "防火墙" }));

        list.Add(Toggle("notify.gamebar_link", pv, "去除 ms-gamingoverlay 链接弹窗",
            "卸载 Xbox Game Bar 后，按 Win+G 或手柄键会弹出「需要新应用打开此 ms-gamingoverlay 链接」。关闭游戏录制即可消除此弹窗。",
            on: new[]
            {
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1),
                Dword(@"HKCU\System\GameConfigStore", "GameDVR_Enabled", 0, 1),
            },
            off: new[]
            {
                Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 1, 1),
                Dword(@"HKCU\System\GameConfigStore", "GameDVR_Enabled", 1, 1),
            },
            glyph: Glyphs.Game, keywords: new[] { "game bar", "游戏栏", "录制", "弹窗", "xbox" }));

        // =====================================================================
        // 系统与电源
        // =====================================================================
        const TweakCategory sy = TweakCategory.System;

        // v1.5：蓝屏转储设置（CrashControl\CrashDumpEnabled）
        const string crash = @"HKLM\SYSTEM\CurrentControlSet\Control\CrashControl";
        list.Add(Choice("system.crash_dump", sy, "蓝屏时保存的转储文件",
            "蓝屏时系统写入的内存转储类型。「小内存转储」只保存几百 KB 的 Minidump，足够分析停止代码；「完整内存转储」需要与内存一样大的空间。重启后生效。",
            new[]
            {
                new TweakOption("7", "自动内存转储（系统默认）", Dword(crash, "CrashDumpEnabled", 7)),
                new TweakOption("3", "小内存转储（Minidump）", Dword(crash, "CrashDumpEnabled", 3)),
                new TweakOption("2", "内核内存转储", Dword(crash, "CrashDumpEnabled", 2)),
                new TweakOption("1", "完整内存转储", Dword(crash, "CrashDumpEnabled", 1)),
                new TweakOption("0", "不保存", Dword(crash, "CrashDumpEnabled", 0)),
            }, defaultKey: "7", effect: ApplyEffect.Reboot, glyph: Glyphs.Error,
            keywords: new[] { "蓝屏", "转储", "minidump", "dump", "crashcontrol" }));

        list.Add(PowerPlanTweak());

        list.Add(new CustomTweak
        {
            Id = "system.hibernate", Category = sy, Title = "休眠功能",
            Description = "关闭后删除 hiberfil.sys，可释放与内存大小相当的磁盘空间；但同时会让「快速启动」失效。",
            Glyph = Glyphs.Battery, Keywords = new[] { "休眠", "hiberfil", "powercfg" },
            DefaultKey = "on",
            Choices = new[] { new TweakOption("on", "开"), new TweakOption("off", "关") },
            Read = () => RegistryHelper.GetDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled") == 0 ? "off" : "on",
            Apply = async k => await ProcessRunner.RunCheckedAsync(Path.Combine(ProcessRunner.System32, "powercfg.exe"),
                k == "on" ? "/hibernate on" : "/hibernate off", "设置休眠"),
            Describe = k => new[] { $"powercfg /hibernate {(k == "on" ? "on" : "off")}" },
        });

        list.Add(Toggle("system.fast_startup", sy, "快速启动",
            "关机时把系统内核保存到休眠文件以加快下次开机。双系统、需要完全关机或遇到驱动问题时可关闭。",
            on: new[] { Dword(SessionManager + @"\Power", "HiberbootEnabled", 1, 1) },
            off: new[] { Dword(SessionManager + @"\Power", "HiberbootEnabled", 0, 1) },
            defaultKey: "on", glyph: Glyphs.LightningBolt, keywords: new[] { "快速启动", "关机" }));

        list.Add(new CustomTweak
        {
            Id = "system.skip_chkdsk", Category = sy, Title = "开机跳过系统盘磁盘检查",
            Description = "使用 chkntfs /x 把系统盘排除在开机自动检查（autochk）之外，避免每次开机都扫描磁盘。磁盘真的有错误时也不会自动修复，建议问题解决后还原。",
            Glyph = Glyphs.HardDrive, Risk = RiskLevel.Risky, Effect = ApplyEffect.Reboot,
            ConfirmText = "跳过开机磁盘检查后，文件系统错误将不会在开机时自动修复，可能导致数据进一步损坏。确定继续吗？",
            Keywords = new[] { "chkntfs", "chkdsk", "磁盘检查", "autochk" },
            DefaultKey = "off",
            Choices = new[] { new TweakOption("on", "开"), new TweakOption("off", "关") },
            Targets = new[] { RegTarget.Values(SessionManager, "BootExecute") },
            UndoBySnapshot = true,
            Read = () =>
            {
                var drive = SystemDrive.TrimEnd(':');
                var v = RegistryHelper.GetString(SessionManager, "BootExecute") ?? "";
                return Regex.IsMatch(v, $@"/k:{drive}\b", RegexOptions.IgnoreCase) ? "on" : "off";
            },
            Apply = async k => await ProcessRunner.RunCheckedAsync(Path.Combine(ProcessRunner.System32, "chkntfs.exe"),
                k == "on" ? $"/x {SystemDrive}" : "/d", "设置开机磁盘检查"),
            Describe = k => new[] { k == "on" ? $"chkntfs /x {SystemDrive}" : "chkntfs /d（恢复默认）" },
        });

        list.Add(new CustomTweak
        {
            Id = "system.disable_vbs", Category = sy, Title = "关闭基于虚拟化的安全性（VBS / 内存完整性）",
            Description = "VBS 与内存完整性（HVCI）利用硬件虚拟化隔离内核，能挡住相当一部分内核级攻击，但在部分 CPU 上会让游戏帧数下降约 5%~10%。" +
                          "关闭后安全性会降低；若 VBS 由 UEFI 锁定或组策略强制开启，本开关无效。重启后生效。",
            Glyph = Glyphs.Shield, Risk = RiskLevel.Risky, Effect = ApplyEffect.Reboot,
            ConfirmText = "关闭 VBS 与内存完整性会降低系统抵御内核级恶意软件、驱动漏洞攻击的能力，换取一定的游戏 / 虚拟机性能。\n" +
                          "• 企业设备或使用 Windows Hello 增强登录安全的设备不建议关闭\n• 需要重启后生效，可随时在此还原\n\n确定要关闭吗？",
            Keywords = new[] { "vbs", "hvci", "内存完整性", "虚拟化", "游戏性能", "device guard" },
            DefaultKey = "off",
            Choices = new[] { new TweakOption("on", "开"), new TweakOption("off", "关") },
            Targets = new[]
            {
                RegTarget.Values(DeviceGuard, "EnableVirtualizationBasedSecurity"),
                RegTarget.Values(Hvci, "Enabled"),
            },
            UndoBySnapshot = true,
            Read = () =>
            {
                var vbs = RegistryHelper.GetDword(DeviceGuard, "EnableVirtualizationBasedSecurity");
                var hvci = RegistryHelper.GetDword(Hvci, "Enabled");
                return vbs == 0 && hvci != 1 ? "on" : "off";
            },
            Apply = k => Task.Run(() =>
            {
                if (k == "on")
                {
                    RegistryHelper.SetValue(DeviceGuard, "EnableVirtualizationBasedSecurity", 0, RegKind.DWord);
                    RegistryHelper.SetValue(Hvci, "Enabled", 0, RegKind.DWord);
                }
                else
                {
                    RegistryHelper.DeleteValue(DeviceGuard, "EnableVirtualizationBasedSecurity");
                    RegistryHelper.SetValue(Hvci, "Enabled", 1, RegKind.DWord);
                }
            }),
            Describe = k => k == "on"
                ? new[] { $@"{DeviceGuard} → EnableVirtualizationBasedSecurity = 0", $@"{Hvci} → Enabled = 0" }
                : new[] { $@"删除 {DeviceGuard} → EnableVirtualizationBasedSecurity", $@"{Hvci} → Enabled = 1（开启内存完整性）" },
            StatusProvider = VbsStatus,
            Actions = new[] { OpenSettings("内核隔离设置", "windowsdefender://coreisolation") },
        });

        list.Add(Toggle("system.smartscreen", sy, "SmartScreen 检查应用和文件",
            "运行从网上下载的未知程序前进行信誉检查。关闭后可以直接运行，但更容易误运行恶意软件。",
            on: new[] { Str(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled", "Warn", "Warn") },
            off: new[] { Str(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled", "Off", "Warn") },
            defaultKey: "on", risk: RiskLevel.Risky, glyph: Glyphs.Shield,
            confirm: "关闭 SmartScreen 后，来源不明的下载程序将不再被拦截或提示。确定要关闭吗？",
            keywords: new[] { "smartscreen", "筛选器", "下载拦截" },
            actions: new[] { OpenSettings("应用和浏览器控制", "windowsdefender://appbrowser") },
            status: () => RegistryHelper.GetDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen") is { } p
                ? $"注意：组策略已将 SmartScreen 强制设为{(p == 0 ? "关闭" : "开启")}，以组策略为准。" : null));

        list.Add(Toggle("system.background_apps", sy, "禁止应用在后台运行（组策略）",
            "对应组策略「让 Windows 应用在后台运行 = 强制拒绝」，所有商店应用不能在后台运行，可省电省内存；但邮件、日历等应用将收不到后台通知。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 2) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground") },
            effect: ApplyEffect.SignOut, glyph: Glyphs.Stop, keywords: new[] { "后台", "组件", "省电" }));

        list.Add(Toggle("system.long_paths", sy, "启用 Win32 长路径",
            "允许支持的程序访问超过 260 个字符的路径（开发者、深层目录用户常用）。",
            on: new[] { Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1, 0) },
            off: new[] { Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 0, 0) },
            effect: ApplyEffect.Reboot, glyph: Glyphs.Folder, keywords: new[] { "长路径", "260", "maxpath" }));

        list.Add(Toggle("system.verbose_status", sy, "开关机显示详细状态",
            "开机、关机、注销时显示「正在停止服务…」等详细信息，便于排查卡在开关机界面的问题。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "VerboseStatus", 1) },
            off: new[] { Del(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "VerboseStatus", 0) },
            glyph: Glyphs.Info, keywords: new[] { "开机", "关机", "详细信息" }));

        list.Add(Toggle("system.numlock", sy, "开机自动打开数字锁定（NumLock）",
            "在登录界面就打开小键盘，输入 PIN / 密码更方便。",
            on: new[] { Str(@"HKU\.DEFAULT\Control Panel\Keyboard", "InitialKeyboardIndicators", "2", "2147483648") },
            off: new[] { Str(@"HKU\.DEFAULT\Control Panel\Keyboard", "InitialKeyboardIndicators", "2147483648", "2147483648") },
            glyph: Glyphs.Calculator, keywords: new[] { "小键盘", "numlock" }));

        // =====================================================================
        // Windows 更新
        // =====================================================================
        const TweakCategory up = TweakCategory.Update;
        const string uxSettings = @"HKLM\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";

        list.Add(Choice("update.max_pause_days", up, "延长「暂停更新」可选天数",
            "修改 FlightSettingsMaxPauseDays，让「设置 > Windows 更新 > 暂停更新」下拉框出现更长的期限。修改后需要在设置里重新选择暂停时长。",
            new[]
            {
                new TweakOption("default", "默认（5 周）", Del(uxSettings, "FlightSettingsMaxPauseDays")),
                new TweakOption("365", "1 年", Dword(uxSettings, "FlightSettingsMaxPauseDays", 365)),
                new TweakOption("1000", "约 3 年", Dword(uxSettings, "FlightSettingsMaxPauseDays", 1000)),
                new TweakOption("3650", "约 10 年", Dword(uxSettings, "FlightSettingsMaxPauseDays", 3650)),
            }, defaultKey: "default", glyph: Glyphs.Pause, settingsUri: "ms-settings:windowsupdate",
            keywords: new[] { "暂停更新", "更新周期", "flightsettings" },
            actions: new[] { OpenSettings("打开 Windows 更新", "ms-settings:windowsupdate") }));

        list.Add(new CustomTweak
        {
            Id = "update.target_release", Category = up, Title = "锁定功能更新版本（防止大版本升级）",
            Description = "使用策略 TargetReleaseVersion 把系统停留在当前功能版本（例如一直保持 23H2，不会被推送到 24H2），质量与安全更新照常安装。",
            Glyph = Glyphs.DisableUpdates, Keywords = new[] { "大版本", "24h2", "23h2", "targetreleaseversion", "禁止升级" },
            DefaultKey = "off",
            Choices = new[]
            {
                new TweakOption("off", "不锁定（默认）"),
                new TweakOption("lock", $"锁定在 {SafeDisplayVersion()}"),
            },
            Targets = new[] { RegTarget.Values(WuPolicy, "TargetReleaseVersion", "TargetReleaseVersionInfo", "ProductVersion") },
            UndoBySnapshot = true,
            Read = () => RegistryHelper.GetDword(WuPolicy, "TargetReleaseVersion") == 1 ? "lock" : "off",
            Apply = k => Task.Run(() =>
            {
                if (k == "lock")
                {
                    var ver = SystemActions.DisplayVersion;
                    if (string.IsNullOrWhiteSpace(ver)) throw new FriendlyException("无法读取当前系统版本号（DisplayVersion）。");
                    RegistryHelper.SetValue(WuPolicy, "TargetReleaseVersion", 1, RegKind.DWord);
                    RegistryHelper.SetValue(WuPolicy, "TargetReleaseVersionInfo", ver, RegKind.String);
                    RegistryHelper.SetValue(WuPolicy, "ProductVersion", SystemActions.OsBuild >= 22000 ? "Windows 11" : "Windows 10", RegKind.String);
                }
                else
                {
                    RegistryHelper.DeleteValue(WuPolicy, "TargetReleaseVersion");
                    RegistryHelper.DeleteValue(WuPolicy, "TargetReleaseVersionInfo");
                    RegistryHelper.DeleteValue(WuPolicy, "ProductVersion");
                }
            }),
            Describe = k => k == "lock"
                ? new[] { $@"{WuPolicy} → TargetReleaseVersion = 1", $@"TargetReleaseVersionInfo = ""{SafeDisplayVersion()}""", @"ProductVersion = ""Windows 11""" }
                : new[] { $@"删除 {WuPolicy} 下的 TargetReleaseVersion / TargetReleaseVersionInfo / ProductVersion" },
            StatusProvider = () => RegistryHelper.GetDword(WuPolicy, "TargetReleaseVersion") == 1
                ? $"当前锁定版本：{RegistryHelper.GetString(WuPolicy, "TargetReleaseVersionInfo")}" : null,
        });

        list.Add(Toggle("update.no_mrt", up, "更新不包含恶意软件删除工具",
            "Windows 更新不再每月推送「恶意软件删除工具（MRT）」。已安装 Defender 的电脑影响很小。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\MRT", "DontOfferThroughWUAU", 1) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\MRT", "DontOfferThroughWUAU") },
            glyph: Glyphs.Delete, keywords: new[] { "mrt", "恶意软件删除工具" }));

        list.Add(Toggle("update.no_drivers", up, "更新不包含驱动程序",
            "阻止 Windows 更新自动替换显卡等驱动（适合自行安装厂商驱动的用户）。",
            on: new[] { Dword(WuPolicy, "ExcludeWUDriversInQualityUpdate", 1) },
            off: new[] { Del(WuPolicy, "ExcludeWUDriversInQualityUpdate") },
            glyph: Glyphs.Devices, keywords: new[] { "驱动", "显卡驱动" }));

        list.Add(Toggle("update.no_auto_reboot", up, "有用户登录时不自动重启",
            "安装更新后，只要有用户处于登录状态就不会自动重启，避免未保存的工作丢失。",
            on: new[] { Dword(WuPolicy + @"\AU", "NoAutoRebootWithLoggedOnUsers", 1) },
            off: new[] { Del(WuPolicy + @"\AU", "NoAutoRebootWithLoggedOnUsers") },
            recommended: "on", glyph: Glyphs.PowerButton, keywords: new[] { "自动重启", "更新重启" }));

        list.Add(Toggle("update.delivery_p2p", up, "关闭传递优化 P2P 共享",
            "更新只从微软服务器下载，不再与局域网 / 互联网中的其它电脑互传更新包，节省上行带宽。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode") },
            recommended: "on", glyph: Glyphs.Network, keywords: new[] { "传递优化", "p2p", "上传" }));

        // v1.5：自动更新方式（官方组策略，不禁用更新服务）
        list.Add(Choice("update.au_mode", up, "自动更新方式",
            "使用官方组策略 AUOptions 控制更新的下载与安装方式：改为「仅通知」后，有更新时只提醒，由你决定何时下载和安装。不会禁用 Windows 更新服务，安全更新仍可手动安装。家庭版对该策略的支持可能不完整。",
            new[]
            {
                new TweakOption("default", "系统默认（自动下载并安装）", Del(WuPolicy + @"\AU", "NoAutoUpdate"), Del(WuPolicy + @"\AU", "AUOptions")),
                new TweakOption("notify", "仅通知（下载和安装都由我决定）", Dword(WuPolicy + @"\AU", "NoAutoUpdate", 0), Dword(WuPolicy + @"\AU", "AUOptions", 2)),
                new TweakOption("download", "自动下载，安装由我决定", Dword(WuPolicy + @"\AU", "NoAutoUpdate", 0), Dword(WuPolicy + @"\AU", "AUOptions", 3)),
            }, defaultKey: "default", glyph: Glyphs.Sync, settingsUri: "ms-settings:windowsupdate",
            keywords: new[] { "关闭自动更新", "自动更新", "auoptions", "仅通知", "更新方式" }));

        // =====================================================================
        // 游戏与性能
        // =====================================================================
        const TweakCategory pf = TweakCategory.Performance;

        list.Add(Choice("perf.hags", pf, "硬件加速 GPU 计划",
            "由显卡自行管理显存调度，可降低延迟；需要较新显卡与驱动（NVIDIA 10 系 / AMD 5000 系及以上）。重启后生效。",
            new[]
            {
                new TweakOption("default", "系统默认", Del(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode")),
                new TweakOption("on", "开启", Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)),
                new TweakOption("off", "关闭", Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1)),
            }, defaultKey: "default", risk: RiskLevel.NeedRestart, effect: ApplyEffect.Reboot, glyph: Glyphs.Display,
            settingsUri: "ms-settings:display-advancedgraphics", keywords: new[] { "hags", "gpu", "显卡", "延迟" }));

        list.Add(Toggle("perf.game_mode", pf, "游戏模式",
            "游戏运行时优先分配资源，并暂停 Windows 更新的驱动安装与重启提醒。",
            on: new[] { Dword(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 1) },
            off: new[] { Dword(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", 0, 1) },
            defaultKey: "on", glyph: Glyphs.Game, settingsUri: "ms-settings:gaming-gamemode", keywords: new[] { "游戏模式", "game mode" }));

        const string mouse = @"HKCU\Control Panel\Mouse";
        list.Add(Toggle("perf.mouse_accel", pf, "关闭鼠标加速（提高指针精确度）",
            "关闭「提高指针精确度」，鼠标移动距离与手部移动成正比，FPS 游戏玩家常用。立即生效。",
            on: new[] { Str(mouse, "MouseSpeed", "0", "1"), Str(mouse, "MouseThreshold1", "0", "6"), Str(mouse, "MouseThreshold2", "0", "10") },
            off: new[] { Str(mouse, "MouseSpeed", "1", "1"), Str(mouse, "MouseThreshold1", "6", "6"), Str(mouse, "MouseThreshold2", "10", "10") },
            glyph: Glyphs.Mouse, keywords: new[] { "鼠标", "加速", "指针精确度" }, after: ApplyMouseParams));

        const string desktop = @"HKCU\Control Panel\Desktop";
        list.Add(Choice("perf.visual_effects", pf, "视觉效果",
            "「最佳性能」会关闭窗口动画、阴影、平滑字体以外的大部分特效，老电脑更流畅。注销后完全生效。",
            new[]
            {
                new TweakOption("auto", "让 Windows 选择（默认）",
                    Dword(ExplorerCU + @"\VisualEffects", "VisualFXSetting", 0, 0),
                    Bin(desktop, "UserPreferencesMask", "9E1E078012000000"),
                    Str(desktop + @"\WindowMetrics", "MinAnimate", "1", "1"),
                    Dword(Adv, "TaskbarAnimations", 1, 1)),
                new TweakOption("performance", "最佳性能（保留字体平滑）",
                    Dword(ExplorerCU + @"\VisualEffects", "VisualFXSetting", 3, 0),
                    Bin(desktop, "UserPreferencesMask", "9012038010000000"),
                    Str(desktop + @"\WindowMetrics", "MinAnimate", "0", "1"),
                    Dword(Adv, "TaskbarAnimations", 0, 1)),
            }, defaultKey: "auto", effect: ApplyEffect.SignOut, glyph: Glyphs.SpeedHigh,
            keywords: new[] { "视觉效果", "动画", "最佳性能", "流畅" }));

        list.Add(Toggle("perf.menu_delay", pf, "加快菜单弹出速度",
            "把子菜单弹出延迟从 400 毫秒缩短到 100 毫秒。注销后生效。",
            on: new[] { Str(desktop, "MenuShowDelay", "100", "400") },
            off: new[] { Str(desktop, "MenuShowDelay", "400", "400") },
            effect: ApplyEffect.SignOut, glyph: Glyphs.SpeedHigh, keywords: new[] { "菜单", "延迟" }));

        list.Add(Toggle("perf.multimedia_games", pf, "提高游戏的多媒体调度优先级",
            "调整多媒体类调度服务（MMCSS）：取消网络节流、降低后台保留 CPU、提高「Games」任务的调度优先级。重启后生效。",
            on: new[]
            {
                Dword(SystemProfile, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF), 10),
                Dword(SystemProfile, "SystemResponsiveness", 10, 20),
                Dword(SystemProfile + @"\Tasks\Games", "Priority", 6, 2),
                Str(SystemProfile + @"\Tasks\Games", "Scheduling Category", "High", "Medium"),
                Str(SystemProfile + @"\Tasks\Games", "SFIO Priority", "High", "Normal"),
            },
            off: new[]
            {
                Dword(SystemProfile, "NetworkThrottlingIndex", 10, 10),
                Dword(SystemProfile, "SystemResponsiveness", 20, 20),
                Dword(SystemProfile + @"\Tasks\Games", "Priority", 2, 2),
                Str(SystemProfile + @"\Tasks\Games", "Scheduling Category", "Medium", "Medium"),
                Str(SystemProfile + @"\Tasks\Games", "SFIO Priority", "Normal", "Normal"),
            },
            risk: RiskLevel.NeedRestart, effect: ApplyEffect.Reboot, glyph: Glyphs.Game,
            keywords: new[] { "mmcss", "网络节流", "游戏优先级", "systemresponsiveness" }));

        // =====================================================================
        // Microsoft Defender（只提供官方入口与组策略开关，不做任何绕过保护的操作）
        // =====================================================================
        const TweakCategory df = TweakCategory.Defender;

        // v1.5：关闭自动播放（插入 U 盘、光盘时不自动运行，减少 U 盘病毒传播），对应「设置 → 蓝牙和其他设备 → 自动播放」
        list.Add(Toggle("defender.no_autoplay", df, "关闭自动播放（防 U 盘病毒）",
            "插入 U 盘、移动硬盘或光盘时不再弹出自动播放或自动运行，降低通过 U 盘传播病毒的风险。与系统设置里的「自动播放」开关是同一个设置。",
            on: new[] { Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", 1) },
            off: new[] { Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", 0) },
            recommended: "on", glyph: Glyphs.Shield, settingsUri: "ms-settings:autoplay", keywords: new[] { "自动播放", "autoplay", "u盘病毒", "自动运行" }));

        list.Add(new CustomTweak
        {
            Id = "defender.open", Category = df, Title = "Windows 安全中心",
            Description = "病毒和威胁防护、防火墙、应用和浏览器控制等全部官方设置都在这里。",
            Glyph = Glyphs.Shield, Keywords = new[] { "defender", "杀毒", "安全中心", "防火墙" },
            StatusProvider = DefenderStatus,
            Actions = new[]
            {
                new TweakAction("打开安全中心", Glyphs.OpenInNewWindow, () => { ProcessRunner.ShellOpen("windowsdefender:"); return Task.FromResult<string?>(null); }, true),
                OpenSettings("病毒和威胁防护设置", "windowsdefender://threatsettings"),
                OpenSettings("防火墙", "windowsdefender://network"),
            },
        });

        list.Add(new CustomTweak
        {
            Id = "defender.tamper_info", Category = df, Title = "关于「篡改防护」",
            Description = "篡改防护开启时，任何程序（包括本工具）都无法通过注册表或组策略修改 Defender 的设置，这是为了防止恶意软件关闭杀毒。" +
                          "如确需用下方的策略开关临时关闭实时保护，请先到「病毒和威胁防护设置」中手动关闭篡改防护，用完后记得重新打开。",
            Glyph = Glyphs.Permissions, Keywords = new[] { "篡改防护", "tamper" },
            Actions = new[] { OpenSettings("去关闭 / 开启篡改防护", "windowsdefender://threatsettings") },
        });

        list.Add(Toggle("defender.realtime_policy", df, "通过组策略临时关闭实时保护",
            "写入策略 DisableRealtimeMonitoring=1。仅在篡改防护已关闭时生效；Defender 可能把该策略本身报告为可疑设置更改。临时排查兼容性问题后请务必还原。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", 1) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring") },
            risk: RiskLevel.Risky, glyph: Glyphs.Shield,
            confirm: "关闭实时保护后，新下载或运行的恶意程序将不会被即时拦截，电脑处于无防护状态。\n• 篡改防护开启时该策略不会生效\n• 本工具不会以任何方式绕过 Defender 的自我保护\n\n确定只是临时关闭，并会在用完后还原吗？",
            keywords: new[] { "实时保护", "关闭杀毒", "defender", "组策略" },
            status: DefenderStatus));

        list.Add(new CustomTweak
        {
            Id = "defender.pua", Category = df, Title = "阻止潜在有害应用（PUA）",
            Description = "让 Defender 拦截捆绑安装、挖矿、广告插件等「潜在不需要的应用」。属于增强安全的设置。",
            Glyph = Glyphs.Shield, Keywords = new[] { "pua", "捆绑", "流氓软件" },
            DefaultKey = "off", RecommendedKey = "on",
            Choices = new[] { new TweakOption("on", "开"), new TweakOption("off", "关") },
            Read = () => Wmi.First(@"root\Microsoft\Windows\Defender", "SELECT PUAProtection FROM MSFT_MpPreference", "PUAProtection") switch
            {
                null => null,
                var v => Convert.ToInt32(v) == 1 ? "on" : "off",
            },
            Apply = async k =>
            {
                var r = await ProcessRunner.PowerShellAsync($"Set-MpPreference -PUAProtection {(k == "on" ? "Enabled" : "Disabled")}");
                if (!r.Ok || r.StdErr.Length > 0) throw new FriendlyException("设置失败（Defender 未运行或已被第三方杀软接管）：" + ProcessRunner.Shorten(r.Combined));
            },
            Describe = k => new[] { $"Set-MpPreference -PUAProtection {(k == "on" ? "Enabled" : "Disabled")}" },
        });

        AddV16(list);
        return list;
    }

    // ------------------------------------------------------------------
    // 辅助：电源计划、VBS 状态、Defender 状态、鼠标参数
    // ------------------------------------------------------------------

    private static string SystemDrive => Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";

    private static string SafeDisplayVersion()
    {
        try { return string.IsNullOrEmpty(SystemActions.DisplayVersion) ? "当前版本" : SystemActions.DisplayVersion; }
        catch { return "当前版本"; }
    }

    private static Tweak PowerPlanTweak()
    {
        var powercfg = Path.Combine(ProcessRunner.System32, "powercfg.exe");
        return new CustomTweak
        {
            Id = "system.power_plan", Category = TweakCategory.System, Title = "电源计划",
            Description = "「卓越性能」会取消 CPU 降频与硬盘、USB 节能，适合台式机与插电使用的游戏本；笔记本使用电池时会明显增加耗电。" +
                          "部分采用新式待机的笔记本只提供「平衡」。",
            Glyph = Glyphs.LightningBolt, Keywords = new[] { "卓越性能", "高性能", "电源", "powercfg", "ultimate" },
            DefaultKey = "balanced",
            Choices = new[]
            {
                new TweakOption("balanced", "平衡（默认）"),
                new TweakOption("high", "高性能"),
                new TweakOption("ultimate", "卓越性能"),
            },
            Read = () =>
            {
                var active = ActivePlan();
                if (active == null) return null;
                var (guid, name) = active.Value;
                var saved = AppSettings.Current.PowerPlanGuids;
                if (guid == PlanBalanced) return "balanced";
                if (guid == PlanHighPerformance || (saved.TryGetValue("high", out var h) && h == guid)) return "high";
                if (guid == PlanUltimate || (saved.TryGetValue("ultimate", out var u) && u == guid)
                    || name.Contains("卓越") || name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase)) return "ultimate";
                return null;
            },
            Apply = async k =>
            {
                var target = k switch { "high" => PlanHighPerformance, "ultimate" => PlanUltimate, _ => PlanBalanced };
                var plans = (await ProcessRunner.RunAsync(powercfg, "/list")).StdOut.ToLowerInvariant();
                string guid;
                if (plans.Contains(target)) guid = target;
                else if (AppSettings.Current.PowerPlanGuids.TryGetValue(k, out var saved) && plans.Contains(saved)) guid = saved;
                else if (k == "balanced") throw new FriendlyException("系统中没有找到「平衡」电源计划。");
                else
                {
                    var dup = await ProcessRunner.RunAsync(powercfg, $"-duplicatescheme {target}");
                    var m = Regex.Match(dup.StdOut, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                    if (!dup.Ok || !m.Success)
                        throw new FriendlyException("这台电脑不支持该电源计划（常见于采用新式待机的笔记本）：" + ProcessRunner.Shorten(dup.Combined));
                    guid = m.Value.ToLowerInvariant();
                    AppSettings.Current.PowerPlanGuids[k] = guid;
                    AppSettings.Current.Save();
                }
                await ProcessRunner.RunCheckedAsync(powercfg, $"/setactive {guid}", "切换电源计划");
            },
            Describe = k => new[] { $"powercfg /setactive <{k switch { "high" => "高性能", "ultimate" => "卓越性能", _ => "平衡" }}>（必要时先复制内置方案）" },
            StatusProvider = () => ActivePlan() is { } p ? $"当前使用：{p.Name}" : null,
        };
    }

    private static (string Guid, string Name)? ActivePlan()
    {
        try
        {
            var r = ProcessRunner.RunAsync(Path.Combine(ProcessRunner.System32, "powercfg.exe"), "/getactivescheme", 15000)
                .GetAwaiter().GetResult();
            var m = Regex.Match(r.StdOut, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*\((.*)\)");
            return m.Success ? (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.Trim()) : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? VbsStatus()
    {
        var v = Wmi.First(@"root\Microsoft\Windows\DeviceGuard", "SELECT VirtualizationBasedSecurityStatus FROM Win32_DeviceGuard",
            "VirtualizationBasedSecurityStatus");
        return v == null ? null : Convert.ToInt32(v) switch
        {
            2 => "当前运行状态：VBS 正在运行",
            1 => "当前运行状态：VBS 已启用但未运行",
            _ => "当前运行状态：VBS 未运行",
        };
    }

    private static string? DefenderStatus()
    {
        var rows = Wmi.Query(@"root\Microsoft\Windows\Defender",
            "SELECT RealTimeProtectionEnabled, IsTamperProtected, AntivirusEnabled FROM MSFT_MpComputerStatus");
        if (rows.Count == 0) return "无法读取 Defender 状态（可能已被第三方杀毒软件接管）";
        var r = rows[0];
        string B(string k) => r.TryGetValue(k, out var v) && v is bool b ? (b ? "开启" : "关闭") : "未知";
        return $"实时保护：{B("RealTimeProtectionEnabled")} · 篡改防护：{B("IsTamperProtected")}";
    }

    private static void ApplyMouseParams()
    {
        int Read(string name, int def) => int.TryParse(RegistryHelper.GetString(@"HKCU\Control Panel\Mouse", name), out var v) ? v : def;
        var p = new[] { Read("MouseThreshold1", 6), Read("MouseThreshold2", 10), Read("MouseSpeed", 1) };
        Native.SystemParametersInfo(Native.SPI_SETMOUSE, 0, p, Native.SPIF_SENDCHANGE);
    }
}

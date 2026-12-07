using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>
/// v1.10.0 任务栏透明按系统版本分路径（不注入资源管理器）：
/// | 系统 | 任务栏 | 本程序的方式 | 可用效果 |
/// | Windows 10 1709 及更早 | 旧任务栏 | SetWindowCompositionAttribute | 全透明 / 毛玻璃 / 半透明纯色 / 不透明纯色（亚克力自动改为毛玻璃） |
/// | Windows 10 1803 – 22H2（含 LTSC 2019 / 2021） | 旧任务栏 | 同上 | 全部 6 种（含亚克力） |
/// | Windows 11 21H2（22000） | 仍是 Shell_TrayWnd 窗口 | 同上 | 全部 6 种（未在真机验证） |
/// | Windows 11 22H2 及以后（22621+） | XAML 绘制 | 窗口合成属性对 XAML 任务栏背景无效，不注入就改不了 | 只提供系统自带的「透明效果」开关 |
/// 注册表增强（只对 Windows 10 有效，需要重启资源管理器）：
/// • HKCU\…\Explorer\Advanced\TaskbarAcrylicOpacity（0 全透明 – 10 不透明）：调节系统自己的亚克力任务栏，需要 1803+、系统「透明效果」打开、
///   本程序的任务栏效果为「系统默认」时才看得到；
/// • HKLM\…\Explorer\Advanced\UseOLEDTaskbarTransparency = 1：让系统任务栏更透明一些（需要管理员）。
/// 依据：独立测试（translucenttb.dev，Windows 11 24H2 / build 26100）显示这三项注册表在 Windows 11 上都没有可见效果，所以在 Windows 11 上不提供。
/// </summary>
public static class TaskbarCompat
{
    public const string AdvancedHkcu = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public const string AdvancedHklm = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public const string OpacityName = "TaskbarAcrylicOpacity";
    public const string OledName = "UseOLEDTaskbarTransparency";
    public const string HistoryKind = "taskbar_reg";

    public static int Build => SystemActions.OsBuild;
    public static bool IsWin11 => Build >= 22000;
    /// <summary>Windows 11 22H2 起的 XAML 任务栏：窗口合成属性改不了它的背景。</summary>
    public static bool IsXamlTaskbar => Build >= 22621;
    /// <summary>本程序的窗口合成方式是否可用。</summary>
    public static bool EngineSupported => !IsXamlTaskbar;
    /// <summary>亚克力（ACCENT_ENABLE_ACRYLICBLURBEHIND）从 Windows 10 1803（17134）开始才有。</summary>
    public static bool AcrylicSupported => EngineSupported && Build >= 17134;
    /// <summary>注册表增强只对 Windows 10 有效。</summary>
    public static bool RegistryTweaksSupported => !IsWin11 && Build >= 17134;

    static TaskbarCompat()
    {
        HistoryService.RegisterUndo(HistoryKind, e =>
        {
            if (!e.Data.TryGetValue("path", out var path) || !e.Data.TryGetValue("name", out var name)) throw new FriendlyException("记录不完整，无法撤销。");
            if (e.Data.TryGetValue("old", out var old) && int.TryParse(old, out var v)) RegistryHelper.SetValue(path, name, v, RegKind.DWord);
            else RegistryHelper.DeleteValue(path, name);
            Shell.RunOnUi(() => Shell.Toast.Info("任务栏", "已恢复原来的注册表值，重启资源管理器（或注销）后生效。"));
            return Task.CompletedTask;
        });
    }

    public static void EnsureRegistered() { }

    /// <summary>例如「Windows 10 企业版 LTSC 2021 · 21H2 · 内部版本 19044」。</summary>
    public static string VersionText
    {
        get
        {
            var name = RegistryHelper.GetString(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName") ?? "Windows";
            if (IsWin11) name = name.Replace("Windows 10", "Windows 11"); // Windows 11 的注册表里产品名仍写着 Windows 10
            var dv = SystemActions.DisplayVersion;
            if (dv.Length == 0) dv = RegistryHelper.GetString(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ReleaseId") ?? "";
            return $"{name}{(dv.Length > 0 ? " · " + dv : "")} · 内部版本 {Build}";
        }
    }

    /// <summary>当前系统用的是哪种方式。</summary>
    public static string MethodText => IsXamlTaskbar
        ? "Windows 11 22H2 起任务栏由 XAML 绘制，本程序自己的效果对它无效（本程序不注入资源管理器）。可以用下方的开源工具 TranslucentTB 实现透明，它由官方 GitHub 下载并校验。"
        : IsWin11
            ? "Windows 11 21H2：任务栏仍是传统窗口，使用窗口合成属性（SetWindowCompositionAttribute）设置效果，由后台线程保持。"
            : $"Windows 10：使用窗口合成属性（SetWindowCompositionAttribute）设置效果，由后台线程保持{(AcrylicSupported ? "" : "；本机版本低于 1803，没有亚克力，选亚克力时自动改用毛玻璃")}。";

    /// <summary>某种效果在本机是否可用；不可用时给出原因。</summary>
    public static bool IsAvailable(TaskbarMode mode, out string reason)
    {
        reason = "";
        if (mode == TaskbarMode.Default) return true;
        if (IsXamlTaskbar)
        {
            reason = "新版任务栏不支持，请用下方 TranslucentTB";
            return false;
        }
        if (mode == TaskbarMode.Acrylic && !AcrylicSupported)
        {
            reason = "需要 Windows 10 1803 及以上，本机会用毛玻璃代替";
            return true; // 仍可选，引擎自动降级
        }
        return true;
    }

    // ───────── 注册表增强（Windows 10） ─────────

    /// <summary>当前的 TaskbarAcrylicOpacity（null = 没有设置，系统默认）。</summary>
    public static int? AcrylicOpacity => RegistryHelper.GetDword(AdvancedHkcu, OpacityName);

    public static bool OledTransparency => RegistryHelper.GetDword(AdvancedHklm, OledName) == 1;

    /// <summary>写入（value = null 删除）并记入操作历史（可撤销）。</summary>
    public static void SetRegistry(string path, string name, int? value, string title, string toLabel)
    {
        var old = RegistryHelper.GetDword(path, name);
        if (old == value) return;
        if (value == null) RegistryHelper.DeleteValue(path, name);
        else RegistryHelper.SetValue(path, name, value.Value, RegKind.DWord);
        var data = new Dictionary<string, string> { ["path"] = path, ["name"] = name };
        if (old != null) data["old"] = old.Value.ToString();
        HistoryService.Add(new HistoryEntry
        {
            Kind = HistoryKind, Title = title, FromLabel = old == null ? "系统默认" : old.Value.ToString(), ToLabel = toLabel, Data = data,
        });
    }
}

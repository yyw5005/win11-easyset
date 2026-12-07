using System.Text.Json;

namespace YiWeiPCToolbox.Core;

/// <summary>程序自身的设置（主题、背景材质、确认偏好等），保存在 %LocalAppData%\YiWeiPCToolbox\settings.json。</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "system";        // system | light | dark
    public string Backdrop { get; set; } = "mica";       // mica | acrylic | tabbed | none
    public bool ConfirmEveryChange { get; set; }          // 每次修改前都显示对比清单
    public bool RestorePointBeforeBatch { get; set; } = true; // 批量应用前自动创建还原点
    public bool NavPaneOpen { get; set; } = true;
    /// <summary>v1.3：使用品牌蓝（#2563EB）作为强调色；关闭则跟随 Windows 强调色。</summary>
    public bool UseBrandAccent { get; set; } = true;
    /// <summary>v1.9.0：界面效果。glass = 液态玻璃（默认：系统背景模糊、玻璃折射与高光、弹簧动效）；simple = 简洁（v1.8 外观，无特效）。</summary>
    public string UiEffects { get; set; } = "glass";
    public Dictionary<string, string> PowerPlanGuids { get; set; } = new();

    // v1.1：任务栏效果
    public string TaskbarMode { get; set; } = "Default";   // Default | Clear | Acrylic | Blur | Tinted | Opaque（桌面 / 普通状态）
    public uint TaskbarColor { get; set; } = 0x40000000;    // ARGB，默认 25% 不透明黑色
    /// <summary>v1.8.0：该屏有最大化窗口时的效果（Same = 与普通状态相同）。默认亚克力，保证文字可读。</summary>
    public string TaskbarMaximizedMode { get; set; } = "Acrylic";
    /// <summary>v1.8.0：开始菜单 / 搜索 / 通知中心打开时的效果（默认交回系统，避免与资源管理器争抢造成闪烁）。</summary>
    public string TaskbarStartMode { get; set; } = "Default";
    /// <summary>v1.8.0：兜底保持间隔（毫秒）：30 / 50 / 100。</summary>
    public int TaskbarKeepAliveMs { get; set; } = 50;
    /// <summary>关闭主窗口时最小化到托盘（任务栏效果运行时总是如此）。</summary>
    public bool KeepInTray { get; set; }

    // v1.1：自动更新
    public bool AutoCheckUpdate { get; set; } = true;
    public bool AutoDownloadUpdate { get; set; }
    public string SkippedVersion { get; set; } = "";

    // v1.2：软件更新
    /// <summary>启动时在后台检查软件更新，并在托盘提示数量。</summary>
    public bool CheckSoftwareUpdatesOnStartup { get; set; }
    /// <summary>忽略更新的软件（winget ID）。</summary>
    public List<string> IgnoredSoftwareUpdates { get; set; } = new();
    public DateTime? SoftwareLastChecked { get; set; }
    public int SoftwareUpdateCount { get; set; } = -1;

    // v1.3：旧文件名 Win11EasySet.exe 的改名提示选了「不再提醒」
    public bool LegacyRenameDismissed { get; set; }
    /// <summary>v1.4：用户选择了不再提醒改成中文文件名（与 v1.3 的英文改名提醒分开记录）。</summary>
    public bool ChineseRenameDismissed { get; set; }

    // v1.3：首页显示上次完整体检的真实得分（-1 = 还没体检过）
    public int LastHealthScore { get; set; } = -1;
    public DateTime? LastHealthTime { get; set; }

    // v1.2：驱动
    public DateTime? DriverLastChecked { get; set; }
    public int DriverUpdateCount { get; set; } = -1;
    public int DriverProblemCount { get; set; } = -1;

    // v1.2：壁纸
    /// <summary>每天自动把桌面壁纸换成必应每日一图。</summary>
    public bool WallpaperDailyBing { get; set; }
    public string WallpaperLastDailyDate { get; set; } = "";
    /// <summary>壁纸填充方式：Fill | Fit | Stretch | Center | Tile | Span。</summary>
    public string WallpaperFit { get; set; } = "Fill";

    // v1.5：桌面悬浮网速窗
    public bool FloatingMonitor { get; set; }
    public double? FloatingX { get; set; }
    public double? FloatingY { get; set; }
    /// <summary>v1.7.0 悬浮监控：显示内容 net（只看网速）| standard（网速 + CPU + 内存）| full（再加 GPU 与内存用量）。</summary>
    public string FloatingMode { get; set; } = "standard";
    /// <summary>v1.7.0：锁定位置（不能拖动，防止误碰）。</summary>
    public bool FloatingLocked { get; set; }
    /// <summary>v1.7.0：不透明度 0.4 ~ 1。</summary>
    public double FloatingOpacity { get; set; } = 1.0;

    /// <summary>v1.8.0：上次提示「程序意外退出」的时间（只提示比它新的崩溃记录）。</summary>
    public DateTime? LastCrashNotified { get; set; }

    // v1.11.0
    /// <summary>驱动页「忽略此设备」的设备实例 ID：不计入角标与问题数，可在设置或驱动页恢复。</summary>
    public List<string> IgnoredDevices { get; set; } = new();
    /// <summary>被系统锁定（写入被拒绝）的设置项键：体检不扣分、界面标注「系统已锁定」。键形如 ad:search_highlights / tweak:xxx / reg:路径|值名。</summary>
    public List<string> LockedItems { get; set; } = new();
    /// <summary>「可安装 winget 获得更多软件」提示条点了「不再提示」。</summary>
    public bool WingetHintDismissed { get; set; }
    /// <summary>软件下载来源的顺序（越靠前越优先）：winget / official / github / scoop / choco。</summary>
    public List<string> SourceOrder { get; set; } = new() { "winget", "official", "github", "scoop", "choco" };
    /// <summary>被用户禁用的下载来源。</summary>
    public List<string> DisabledSources { get; set; } = new();
    /// <summary>GitHub 发布文件可走公开镜像加速（校验仍以 GitHub 官方摘要 / 签名为准）。</summary>
    public bool UseGithubMirror { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static AppSettings? _current;
    public static AppSettings Current => _current ??= Load();

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppInfo.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppInfo.SettingsFile)) ?? new AppSettings();
        }
        catch (Exception e)
        {
            Logger.Warn("读取程序设置失败，已使用默认设置：" + e.Message);
        }
        return new AppSettings();
    }

    private static readonly object SaveLock = new();
    private static System.Threading.Timer? _debounce;

    /// <summary>立即保存（先写临时文件再替换，断电或崩溃时不会把设置文件写坏）。</summary>
    public void Save()
    {
        lock (SaveLock)
        {
            _debounce?.Dispose();
            _debounce = null;
            try
            {
                var json = JsonSerializer.Serialize(this, Json);
                var tmp = AppInfo.SettingsFile + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, AppInfo.SettingsFile, true);
            }
            catch (Exception e) { Logger.Warn("保存程序设置失败：" + e.Message); }
        }
    }

    /// <summary>v1.8.0：节流保存（滑块拖动等高频修改用），最后一次修改后 400ms 才写盘。</summary>
    public void SaveSoon()
    {
        lock (SaveLock)
        {
            _debounce?.Dispose();
            _debounce = new System.Threading.Timer(_ => Save(), null, 400, System.Threading.Timeout.Infinite);
        }
    }

    /// <summary>退出前调用：把还没写盘的节流保存立即写入。</summary>
    public static void Flush()
    {
        bool pending;
        lock (SaveLock) pending = _debounce != null;
        if (pending) _current?.Save();
    }
}

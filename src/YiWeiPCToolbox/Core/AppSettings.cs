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
    public Dictionary<string, string> PowerPlanGuids { get; set; } = new();

    // v1.1：任务栏效果
    public string TaskbarMode { get; set; } = "Default";   // Default | Clear | Acrylic | Blur | Tinted
    public uint TaskbarColor { get; set; } = 0x40000000;    // ARGB，默认 25% 不透明黑色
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

    public void Save()
    {
        try { File.WriteAllText(AppInfo.SettingsFile, JsonSerializer.Serialize(this, Json)); }
        catch (Exception e) { Logger.Warn("保存程序设置失败：" + e.Message); }
    }
}

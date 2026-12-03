using System.Text.Json;

namespace Win11EasySet.Core;

/// <summary>程序自身的设置（主题、背景材质、确认偏好等），保存在 %LocalAppData%\Win11EasySet\settings.json。</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "system";        // system | light | dark
    public string Backdrop { get; set; } = "mica";       // mica | acrylic | tabbed | none
    public bool ConfirmEveryChange { get; set; }          // 每次修改前都显示对比清单
    public bool RestorePointBeforeBatch { get; set; } = true; // 批量应用前自动创建还原点
    public bool NavPaneOpen { get; set; } = true;
    public Dictionary<string, string> PowerPlanGuids { get; set; } = new();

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

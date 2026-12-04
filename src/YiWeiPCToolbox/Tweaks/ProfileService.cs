using System.Text.Json;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Tweaks;

/// <summary>「我的配置」方案：导出当前所有设置项的状态为 JSON，导入后可一键应用。</summary>
public sealed class ConfigProfile
{
    public string App { get; set; } = AppInfo.AssetPrefix;
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "我的配置";
    public DateTime Created { get; set; } = DateTime.Now;
    public string? Machine { get; set; }
    public Dictionary<string, string> Settings { get; set; } = new();
}

public static class ProfileService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static async Task<ConfigProfile> CaptureCurrentAsync(string name)
    {
        return await Task.Run(() =>
        {
            var p = new ConfigProfile { Name = name, Machine = Environment.MachineName };
            foreach (var t in TweakCatalog.All.Where(t => !t.IsActionOnly && t.IsSupported))
            {
                try
                {
                    var s = t.ReadState();
                    if (s != null) p.Settings[t.Id] = s;
                }
                catch { }
            }
            return p;
        });
    }

    public static void Save(ConfigProfile p, string file) => File.WriteAllText(file, JsonSerializer.Serialize(p, Json));

    public static ConfigProfile Load(string file)
    {
        try
        {
            var p = JsonSerializer.Deserialize<ConfigProfile>(File.ReadAllText(file))
                    ?? throw new FriendlyException("配置文件为空。");
            // 兼容 v1.2.0 及更早版本导出的配置文件（App 字段为旧名称）
            if (!string.Equals(p.App, AppInfo.AssetPrefix, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(p.App, AppInfo.LegacyName, StringComparison.OrdinalIgnoreCase))
                throw new FriendlyException("这不是一维PC工具箱的配置文件。");
            return p;
        }
        catch (JsonException e)
        {
            throw new FriendlyException("配置文件格式错误：" + e.Message);
        }
    }

    /// <summary>把配置转换为（设置项，目标值）列表，忽略未知项与不支持的项。</summary>
    public static IEnumerable<(Tweak, string)> ToWanted(ConfigProfile p) =>
        p.Settings.Select(kv => (TweakCatalog.Find(kv.Key), kv.Value))
            .Where(x => x.Item1 != null && x.Item1.Option(x.Value) != null)
            .Select(x => (x.Item1!, x.Value));
}

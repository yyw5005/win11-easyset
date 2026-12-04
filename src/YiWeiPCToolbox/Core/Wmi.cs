using System.Management;

namespace YiWeiPCToolbox.Core;

public static class Wmi
{
    public static List<Dictionary<string, object?>> Query(string scope, string wql, int timeoutMs = 8000)
    {
        var list = new List<Dictionary<string, object?>>();
        try
        {
            var options = new System.Management.EnumerationOptions { Timeout = TimeSpan.FromMilliseconds(timeoutMs), ReturnImmediately = true };
            using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql), options);
            foreach (ManagementBaseObject mo in searcher.Get())
            {
                using (mo)
                {
                    var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in mo.Properties) d[p.Name] = p.Value;
                    list.Add(d);
                }
            }
        }
        catch (Exception e)
        {
            Logger.Warn($"WMI 查询失败（{wql}）：{e.Message}");
        }
        return list;
    }

    public static object? First(string scope, string wql, string prop) =>
        Query(scope, wql).Select(d => d.TryGetValue(prop, out var v) ? v : null).FirstOrDefault(v => v != null);
}

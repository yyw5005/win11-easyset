using System.Runtime.InteropServices;
using System.Text;

namespace YiWeiPCToolbox.Core;

/// <summary>
/// v1.8.0：解析 Windows 的「间接字符串」。很多系统服务、计划任务、右键菜单的名称和描述存的是
/// <c>@%SystemRoot%\system32\xxx.dll,-123</c>（计划任务里是 <c>$(@%SystemRoot%\...,-123)</c>），
/// 需要用系统的 SHLoadIndirectString 从对应 DLL 读出当前语言的文字。解析失败返回 fallback（不显示原始 @ 串）。
/// </summary>
public static class IndirectString
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsIndirect(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s.Trim();
        return t.StartsWith('@') || (t.StartsWith("$(@") && t.EndsWith(')'));
    }

    /// <summary>是间接字符串就解析，否则原样返回。解析不了返回 fallback。</summary>
    public static string Resolve(string? s, string fallback = "")
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        var t = s.Trim();
        if (!IsIndirect(t)) return t;
        if (t.StartsWith("$(")) t = t[2..^1];
        var r = Cache.GetOrAdd(t, Load);
        return string.IsNullOrWhiteSpace(r) ? fallback : r!;
    }

    private static string? Load(string source)
    {
        try
        {
            var sb = new StringBuilder(1024);
            return SHLoadIndirectString(source, sb, sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString().Trim() : null;
        }
        catch { return null; }
    }
}

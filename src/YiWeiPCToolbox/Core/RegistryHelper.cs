using System.Security;
using Microsoft.Win32;

namespace YiWeiPCToolbox.Core;

/// <summary>注册表值类型（与 .reg 文件 / RegistryValueKind 对应）。</summary>
public enum RegKind { String, ExpandString, DWord, QWord, Binary, MultiString }

/// <summary>
/// 注册表读写的集中封装：统一使用 64 位视图，统一把「拒绝访问」转换为 <see cref="TweakBlockedException"/>。
/// 路径格式：HKCU\Software\...、HKLM\...、HKCR\...、HKU\...
/// </summary>
public static class RegistryHelper
{
    public static (RegistryHive Hive, string SubKey) Parse(string fullPath)
    {
        var idx = fullPath.IndexOf('\\');
        var root = idx < 0 ? fullPath : fullPath[..idx];
        var sub = idx < 0 ? string.Empty : fullPath[(idx + 1)..];
        var hive = root.ToUpperInvariant() switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
            "HKCR" or "HKEY_CLASSES_ROOT" => RegistryHive.ClassesRoot,
            "HKU" or "HKEY_USERS" => RegistryHive.Users,
            _ => throw new ArgumentException($"未知的注册表根键：{root}"),
        };
        return (hive, sub);
    }

    public static string LongRootName(string fullPath)
    {
        var (hive, sub) = Parse(fullPath);
        var root = hive switch
        {
            RegistryHive.CurrentUser => "HKEY_CURRENT_USER",
            RegistryHive.LocalMachine => "HKEY_LOCAL_MACHINE",
            RegistryHive.ClassesRoot => "HKEY_CLASSES_ROOT",
            RegistryHive.Users => "HKEY_USERS",
            _ => hive.ToString(),
        };
        return string.IsNullOrEmpty(sub) ? root : $"{root}\\{sub}";
    }

    public static RegistryKey BaseKey(RegistryHive hive) => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);

    public static RegistryKey? OpenRead(string fullPath)
    {
        var (hive, sub) = Parse(fullPath);
        try
        {
            using var b = BaseKey(hive);
            return string.IsNullOrEmpty(sub) ? BaseKey(hive) : b.OpenSubKey(sub, false);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static RegistryKey OpenWrite(string fullPath, string? settingsUri = null)
    {
        var (hive, sub) = Parse(fullPath);
        try
        {
            using var b = BaseKey(hive);
            return b.CreateSubKey(sub, true) ?? throw new FriendlyException($"无法打开注册表键：{fullPath}");
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
        {
            throw Blocked(fullPath, settingsUri, e);
        }
    }

    public static TweakBlockedException Blocked(string fullPath, string? settingsUri, Exception? inner) =>
        new($"系统拒绝修改「{fullPath}」。Windows 11 24H2 的 UCPD 保护或组策略会锁定部分设置（如小组件、默认应用），" +
            "本工具不会强行绕过。" + (settingsUri != null ? "可点击「打开系统设置」手动更改。" : "请在系统设置中手动更改。"),
            settingsUri, inner);

    public static bool KeyExists(string fullPath)
    {
        using var k = OpenRead(fullPath);
        return k != null;
    }

    public static object? GetValue(string fullPath, string? name)
    {
        using var k = OpenRead(fullPath);
        return k?.GetValue(name ?? string.Empty, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    public static (bool Exists, RegistryValueKind Kind, object? Data) GetValueEx(string fullPath, string? name)
    {
        using var k = OpenRead(fullPath);
        if (k == null) return (false, RegistryValueKind.Unknown, null);
        var n = name ?? string.Empty;
        var data = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (data == null)
        {
            // 默认值为空字符串时 GetValue 也会返回 ""，因此 null 即不存在
            return (false, RegistryValueKind.Unknown, null);
        }
        RegistryValueKind kind;
        try { kind = k.GetValueKind(n); } catch { kind = RegistryValueKind.Unknown; }
        return (true, kind, data);
    }

    public static int? GetDword(string fullPath, string name)
    {
        var v = GetValue(fullPath, name);
        return v switch
        {
            int i => i,
            long l => unchecked((int)l),
            string s when int.TryParse(s, out var r) => r,
            _ => null,
        };
    }

    public static string? GetString(string fullPath, string? name) => GetValue(fullPath, name) switch
    {
        null => null,
        string[] arr => string.Join("\n", arr),
        byte[] bytes => Convert.ToHexString(bytes),
        var o => Convert.ToString(o),
    };

    public static void SetValue(string fullPath, string? name, object value, RegKind kind, string? settingsUri = null)
    {
        try
        {
            using var k = OpenWrite(fullPath, settingsUri);
            k.SetValue(name ?? string.Empty, Normalize(value, kind), ToKind(kind));
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
        {
            throw Blocked(fullPath, settingsUri, e);
        }
    }

    public static void SetRaw(string fullPath, string? name, object value, RegistryValueKind kind)
    {
        try
        {
            using var k = OpenWrite(fullPath);
            k.SetValue(name ?? string.Empty, value, kind);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
        {
            throw Blocked(fullPath, null, e);
        }
    }

    public static void DeleteValue(string fullPath, string? name, string? settingsUri = null)
    {
        var (hive, sub) = Parse(fullPath);
        try
        {
            using var b = BaseKey(hive);
            using var k = b.OpenSubKey(sub, true);
            k?.DeleteValue(name ?? string.Empty, false);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
        {
            throw Blocked(fullPath, settingsUri, e);
        }
    }

    public static void DeleteKeyTree(string fullPath, string? settingsUri = null)
    {
        var (hive, sub) = Parse(fullPath);
        if (string.IsNullOrWhiteSpace(sub) || sub.Count(c => c == '\\') < 1)
            throw new InvalidOperationException("出于安全考虑，拒绝删除顶层注册表键。");
        try
        {
            using var b = BaseKey(hive);
            b.DeleteSubKeyTree(sub, false);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException)
        {
            throw Blocked(fullPath, settingsUri, e);
        }
    }

    public static IReadOnlyList<string> SubKeyNames(string fullPath)
    {
        using var k = OpenRead(fullPath);
        try { return k?.GetSubKeyNames() ?? Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    public static IReadOnlyList<string> ValueNames(string fullPath)
    {
        using var k = OpenRead(fullPath);
        try { return k?.GetValueNames() ?? Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    public static RegistryValueKind ToKind(RegKind kind) => kind switch
    {
        RegKind.String => RegistryValueKind.String,
        RegKind.ExpandString => RegistryValueKind.ExpandString,
        RegKind.DWord => RegistryValueKind.DWord,
        RegKind.QWord => RegistryValueKind.QWord,
        RegKind.Binary => RegistryValueKind.Binary,
        RegKind.MultiString => RegistryValueKind.MultiString,
        _ => RegistryValueKind.String,
    };

    public static object Normalize(object value, RegKind kind) => kind switch
    {
        RegKind.DWord => value switch
        {
            int i => i,
            uint u => unchecked((int)u),
            long l => unchecked((int)l),
            string s => int.Parse(s),
            _ => Convert.ToInt32(value),
        },
        RegKind.QWord => Convert.ToInt64(value),
        RegKind.MultiString => value as string[] ?? new[] { Convert.ToString(value) ?? string.Empty },
        RegKind.Binary => value as byte[] ?? Convert.FromHexString(Convert.ToString(value)!.Replace(" ", "").Replace(",", "")),
        _ => Convert.ToString(value) ?? string.Empty,
    };

    /// <summary>比较注册表中读到的值与期望值（DWORD 按无符号比较；字符串忽略大小写；二进制逐字节）。</summary>
    public static bool ValueEquals(object? actual, object expected, RegKind kind)
    {
        if (actual == null) return false;
        try
        {
            switch (kind)
            {
                case RegKind.DWord:
                    long a = actual switch { int i => unchecked((uint)i), long l => l, string s => long.Parse(s), _ => Convert.ToInt64(actual) };
                    long e = expected switch { int i => unchecked((uint)i), uint u => u, long l => l, string s => long.Parse(s), _ => Convert.ToInt64(expected) };
                    return a == e;
                case RegKind.QWord:
                    return Convert.ToInt64(actual) == Convert.ToInt64(expected);
                case RegKind.Binary:
                    var ab = actual as byte[];
                    var eb = (byte[])Normalize(expected, RegKind.Binary);
                    return ab != null && ab.AsSpan().SequenceEqual(eb);
                case RegKind.MultiString:
                    var am = actual as string[] ?? new[] { Convert.ToString(actual) ?? "" };
                    var em = (string[])Normalize(expected, RegKind.MultiString);
                    return am.SequenceEqual(em, StringComparer.OrdinalIgnoreCase);
                default:
                    return string.Equals(Convert.ToString(actual)?.Trim(), Convert.ToString(expected)?.Trim(),
                        StringComparison.OrdinalIgnoreCase);
            }
        }
        catch
        {
            return false;
        }
    }
}

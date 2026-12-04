using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace YiWeiPCToolbox.Core;

/// <summary>需要备份 / 快照的注册表目标：整个键（含子键）或键下的若干个值。</summary>
public sealed record RegTarget(string Path, IReadOnlyList<string>? ValueNames)
{
    public static RegTarget Tree(string path) => new(path, null);
    public static RegTarget Values(string path, params string[] names) => new(path, names);
    [JsonIgnore] public bool IsTree => ValueNames == null;
}

public sealed class SnapValue
{
    public string Name { get; set; } = "";
    public RegistryValueKind Kind { get; set; }
    public string? Text { get; set; }
    public string[]? Multi { get; set; }

    public static SnapValue From(string name, RegistryValueKind kind, object data) => new()
    {
        Name = name,
        Kind = kind,
        Text = data switch
        {
            byte[] b => Convert.ToHexString(b),
            string[] => null,
            int i => unchecked((uint)i).ToString(),
            long l => l.ToString(),
            _ => Convert.ToString(data),
        },
        Multi = data as string[],
    };

    public object ToData() => Kind switch
    {
        RegistryValueKind.DWord => unchecked((int)uint.Parse(Text ?? "0")),
        RegistryValueKind.QWord => long.Parse(Text ?? "0"),
        RegistryValueKind.Binary or RegistryValueKind.None or RegistryValueKind.Unknown => Convert.FromHexString(Text ?? ""),
        RegistryValueKind.MultiString => Multi ?? Array.Empty<string>(),
        _ => Text ?? "",
    };

    public string Display => Kind switch
    {
        RegistryValueKind.DWord => $"{Text} (0x{uint.Parse(Text ?? "0"):X})",
        RegistryValueKind.MultiString => string.Join(" | ", Multi ?? Array.Empty<string>()),
        RegistryValueKind.Binary => (Text?.Length ?? 0) > 32 ? Text![..32] + "…" : Text ?? "",
        _ => Text ?? "",
    };
}

public sealed class KeySnapshot
{
    public string Path { get; set; } = "";
    public bool Existed { get; set; }
    /// <summary>为 null 表示整键快照（含所有值与子键）；否则只记录这些值。</summary>
    public List<string>? CapturedNames { get; set; }
    public List<SnapValue> Values { get; set; } = new();
    public List<KeySnapshot> SubKeys { get; set; } = new();
}

/// <summary>
/// 注册表快照：修改前记录目标键 / 值的原始状态，撤销时精确恢复（包括「原本不存在」的情况）。
/// 历史记录中保存的就是它，因此可以回滚到任意一步。
/// </summary>
public sealed class RegSnapshot
{
    private const int MaxTreeValues = 5000;
    public List<KeySnapshot> Keys { get; set; } = new();

    public static RegSnapshot Capture(IEnumerable<RegTarget> targets)
    {
        var snap = new RegSnapshot();
        var all = targets.ToList();
        var trees = all.Where(t => t.IsTree).Select(t => t.Path.ToUpperInvariant() + "\\").ToList();
        // 已被整键快照覆盖的子键 / 值无需重复记录
        all = all.Where(t => t.IsTree || !trees.Any(tr => (t.Path.ToUpperInvariant() + "\\").StartsWith(tr, StringComparison.Ordinal))).ToList();
        foreach (var group in all.GroupBy(t => t.Path.ToUpperInvariant()))
        {
            var path = group.First().Path;
            if (group.Any(t => t.IsTree))
            {
                var budget = MaxTreeValues;
                snap.Keys.Add(CaptureTree(path, ref budget));
            }
            else
            {
                var names = group.SelectMany(t => t.ValueNames!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                snap.Keys.Add(CaptureValues(path, names));
            }
        }
        return snap;
    }

    private static KeySnapshot CaptureValues(string path, List<string> names)
    {
        var ks = new KeySnapshot { Path = path, CapturedNames = names };
        using var k = RegistryHelper.OpenRead(path);
        ks.Existed = k != null;
        if (k == null) return ks;
        foreach (var n in names)
        {
            var data = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (data == null) continue;
            ks.Values.Add(SnapValue.From(n, k.GetValueKind(n), data));
        }
        return ks;
    }

    private static KeySnapshot CaptureTree(string path, ref int budget)
    {
        var ks = new KeySnapshot { Path = path, CapturedNames = null };
        using var k = RegistryHelper.OpenRead(path);
        ks.Existed = k != null;
        if (k == null) return ks;
        foreach (var n in k.GetValueNames())
        {
            if (budget-- <= 0) break;
            var data = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (data != null) ks.Values.Add(SnapValue.From(n, k.GetValueKind(n), data));
        }
        foreach (var sub in k.GetSubKeyNames())
        {
            if (budget <= 0) break;
            ks.SubKeys.Add(CaptureTree(path + "\\" + sub, ref budget));
        }
        return ks;
    }

    /// <summary>把注册表恢复到快照时的状态。</summary>
    public void Restore()
    {
        foreach (var ks in Keys) RestoreKey(ks);
    }

    private static void RestoreKey(KeySnapshot ks)
    {
        if (ks.CapturedNames == null)
        {
            // 整键：先删除当前树，再按快照重建
            if (RegistryHelper.KeyExists(ks.Path)) RegistryHelper.DeleteKeyTree(ks.Path);
            if (ks.Existed) WriteTree(ks);
            return;
        }

        if (!ks.Existed)
        {
            foreach (var n in ks.CapturedNames) RegistryHelper.DeleteValue(ks.Path, n);
            // 仅当键已空时才删除我们创建的键，避免误删其它程序写入的内容
            using (var k = RegistryHelper.OpenRead(ks.Path))
            {
                if (k == null || k.ValueCount > 0 || k.SubKeyCount > 0) return;
            }
            try { RegistryHelper.DeleteKeyTree(ks.Path); } catch { /* 顶层键等情况忽略 */ }
            return;
        }

        foreach (var n in ks.CapturedNames)
        {
            var v = ks.Values.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
            if (v == null) RegistryHelper.DeleteValue(ks.Path, n);
            else RegistryHelper.SetRaw(ks.Path, v.Name, v.ToData(), v.Kind);
        }
    }

    private static void WriteTree(KeySnapshot ks)
    {
        using (RegistryHelper.OpenWrite(ks.Path)) { }
        foreach (var v in ks.Values) RegistryHelper.SetRaw(ks.Path, v.Name, v.ToData(), v.Kind);
        foreach (var s in ks.SubKeys) if (s.Existed) WriteTree(s);
    }

    /// <summary>生成可直接双击导入的 .reg 文本（导入即恢复到快照状态）。</summary>
    public string ToRegFile(string comment)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Windows Registry Editor Version 5.00");
        sb.AppendLine();
        foreach (var line in comment.Split('\n')) sb.AppendLine("; " + line.TrimEnd());
        sb.AppendLine();
        foreach (var ks in Keys) AppendKey(sb, ks);
        return sb.ToString();
    }

    private static void AppendKey(StringBuilder sb, KeySnapshot ks)
    {
        var longPath = RegistryHelper.LongRootName(ks.Path);
        if (ks.CapturedNames == null)
        {
            if (!ks.Existed)
            {
                sb.AppendLine("; 修改前该键不存在，导入本文件会删除它");
                sb.AppendLine($"[-{longPath}]");
                sb.AppendLine();
                return;
            }
            sb.AppendLine($"[{longPath}]");
            foreach (var v in ks.Values) sb.AppendLine(FormatValue(v));
            sb.AppendLine();
            foreach (var s in ks.SubKeys) AppendKey(sb, s);
            return;
        }

        if (!ks.Existed) sb.AppendLine("; 修改前该键不存在");
        sb.AppendLine($"[{longPath}]");
        foreach (var n in ks.CapturedNames)
        {
            var v = ks.Values.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
            sb.AppendLine(v == null ? $"{QuoteName(n)}=-" : FormatValue(v));
        }
        sb.AppendLine();
    }

    private static string QuoteName(string name) => string.IsNullOrEmpty(name) ? "@" : $"\"{Escape(name)}\"";
    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Hex(IEnumerable<byte> bytes) => string.Join(",", bytes.Select(b => b.ToString("x2")));

    public static string FormatValue(SnapValue v)
    {
        var name = QuoteName(v.Name);
        var data = v.ToData();
        return v.Kind switch
        {
            RegistryValueKind.String => $"{name}=\"{Escape((string)data)}\"",
            RegistryValueKind.DWord => $"{name}=dword:{unchecked((uint)(int)data):x8}",
            RegistryValueKind.QWord => $"{name}=hex(b):{Hex(BitConverter.GetBytes((long)data))}",
            RegistryValueKind.ExpandString => $"{name}=hex(2):{Hex(Encoding.Unicode.GetBytes((string)data + "\0"))}",
            RegistryValueKind.MultiString => $"{name}=hex(7):{Hex(Encoding.Unicode.GetBytes(string.Concat(((string[])data).Select(s => s + "\0")) + "\0"))}",
            _ => $"{name}=hex:{Hex((byte[])data)}",
        };
    }
}

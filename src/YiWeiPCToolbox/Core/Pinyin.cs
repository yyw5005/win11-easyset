using System.Text;

namespace YiWeiPCToolbox.Core;

/// <summary>
/// 汉字拼音首字母（用于搜索框支持「xswjkzm」→「显示文件扩展名」）。
/// 基于 GB2312 一级汉字按拼音排序的编码区间，覆盖 3755 个常用字；二级字使用少量补充表。
/// </summary>
public static class Pinyin
{
    private static readonly Encoding? Gb2312;

    // 每个首字母在 GB2312 一级字区的起始区位码
    private static readonly (int Code, char Letter)[] Table =
    {
        (0xB0A1, 'a'), (0xB0C5, 'b'), (0xB2C1, 'c'), (0xB4EE, 'd'), (0xB6EA, 'e'), (0xB7A2, 'f'),
        (0xB8C1, 'g'), (0xB9FE, 'h'), (0xBBF7, 'j'), (0xBFA6, 'k'), (0xC0AC, 'l'), (0xC2E8, 'm'),
        (0xC4C3, 'n'), (0xC5B6, 'o'), (0xC5BE, 'p'), (0xC6DA, 'q'), (0xC8BB, 'r'), (0xC8F6, 's'),
        (0xCBFA, 't'), (0xCDDA, 'w'), (0xCEF4, 'x'), (0xD1B9, 'y'), (0xD4D1, 'z'),
    };

    // 常见二级字 / 多音字修正
    private static readonly Dictionary<char, char> Extra = new()
    {
        ['芯'] = 'x', ['弈'] = 'y', ['钮'] = 'n', ['栏'] = 'l', ['屏'] = 'p', ['据'] = 'j', ['行'] = 'x',
        ['重'] = 'c', ['长'] = 'c', ['藏'] = 'c', ['调'] = 't', ['卸'] = 'x', ['载'] = 'z', ['缓'] = 'h',
        ['讯'] = 'x', ['钉'] = 'd', ['迅'] = 'x', ['盘'] = 'p', ['碟'] = 'd', ['驱'] = 'q', ['蔽'] = 'b',
        ['祖'] = 'z', ['臻'] = 'z', ['琐'] = 's', ['唤'] = 'h', ['暂'] = 'z', ['檔'] = 'd',
    };

    static Pinyin()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            Gb2312 = Encoding.GetEncoding("GB2312");
        }
        catch
        {
            Gb2312 = null;
        }
    }

    public static char? Initial(char c)
    {
        if (c < 0x80) return char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : null;
        if (Extra.TryGetValue(c, out var e)) return e;
        if (Gb2312 == null) return null;
        var bytes = Gb2312.GetBytes(new[] { c });
        if (bytes.Length != 2) return null;
        var code = bytes[0] << 8 | bytes[1];
        if (code < 0xB0A1 || code > 0xD7F9) return null;
        for (var i = Table.Length - 1; i >= 0; i--)
            if (code >= Table[i].Code) return Table[i].Letter;
        return null;
    }

    /// <summary>取字符串的首字母串，例如「显示文件扩展名」→「xswjkzm」。英文单词取每个单词首字母并保留原词。</summary>
    public static string Initials(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            var i = Initial(c);
            if (i != null) sb.Append(i.Value);
        }
        return sb.ToString();
    }

    /// <summary>搜索匹配：原文包含、或拼音首字母包含（忽略大小写与空格）。</summary>
    public static bool Match(string? text, string query, string? cachedInitials = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var q = query.Trim();
        if (q.Length == 0) return true;
        if (text.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        var qn = q.Replace(" ", "").ToLowerInvariant();
        if (!qn.All(ch => ch < 0x80)) return false;
        return (cachedInitials ?? Initials(text)).Contains(qn, StringComparison.Ordinal);
    }
}

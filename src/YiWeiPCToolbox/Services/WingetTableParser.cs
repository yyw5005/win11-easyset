using System.Globalization;
using System.Text;

namespace YiWeiPCToolbox.Services;

public sealed record WingetRow(string Name, string Id, string Version, string Available, string Source);

/// <summary>winget 表格输出解析（无界面依赖，便于单独测试）。</summary>
public static class WingetTableParser
{
    // ───────────────────────── winget 表格解析 ─────────────────────────

    /// <summary>
    /// 解析 winget upgrade 输出的表格。列名随系统语言变化，所以不依赖列名，而是：
    /// 找到「------」分隔线，取上一行作为表头，按表头中每个词的起始「显示列」切分后续每一行。
    /// winget 按显示宽度对齐（中文等宽字符占 2 列），所以这里也按显示宽度计算，而不是按字符数。
    /// 输出中可能有多张表（例如「需要明确指定版本」的软件），每遇到分隔线都会重新识别表头。
    /// </summary>
    public static List<WingetRow> Parse(string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n').Select(l =>
        {
            var i = l.LastIndexOf('\r');
            return (i >= 0 ? l[(i + 1)..] : l).TrimEnd();
        }).ToList();

        var result = new List<WingetRow>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (t.Length < 10 || t.Any(c => c != '-')) continue;
            // 表头：分隔线上方最近的非空行
            var h = i - 1;
            while (h >= 0 && lines[h].Trim().Length == 0) h--;
            if (h < 0) continue;
            var header = StripSpinner(lines[h]);
            var starts = ColumnStarts(header);
            if (starts.Count < 4) continue;

            for (var j = i + 1; j < lines.Count; j++)
            {
                var line = lines[j];
                if (line.Trim().Length == 0) break;
                if (line.Trim().All(c => c == '-')) break;
                var cells = SliceByDisplay(line, starts);
                if (cells.Count < 4) continue;
                var name = cells[0];
                var id = cells[1];
                var ver = cells[2];
                var avail = cells[3];
                var src = cells.Count > 4 ? cells[4] : "";
                // 有效行：ID 不含空格、可用版本非空。页脚（如「3 个升级可用」）在这里会被过滤掉
                if (id.Length < 2 || id.Contains(' ') || avail.Length == 0 || avail.Contains(' ')) continue;
                if (!seen.Add(id)) continue;
                result.Add(new WingetRow(name.Length > 0 ? name : id, id, ver, avail, src));
            }
        }
        return result;
    }

    private static string StripSpinner(string s)
    {
        // winget 在输出前会打印旋转进度符号（- \ | /），已在按 \r 切分时去掉大部分，这里再去掉行首残留
        var i = 0;
        while (i < s.Length && (s[i] is '-' or '\\' or '|' or '/' or ' ' or '\b')) i++;
        return i > 0 && i < s.Length && i < 4 ? new string(' ', DisplayWidth(s[..i])) + s[i..] : s;
    }

    /// <summary>表头中每个列名的起始显示列。</summary>
    private static List<int> ColumnStarts(string header)
    {
        var starts = new List<int>();
        var col = 0;
        var prevSpace = true;
        foreach (var r in header.EnumerateRunes())
        {
            var w = RuneWidth(r);
            var space = r.Value == ' ';
            if (!space && prevSpace) starts.Add(col);
            prevSpace = space;
            col += w;
        }
        return starts;
    }

    private static List<string> SliceByDisplay(string line, List<int> starts)
    {
        var cells = new List<StringBuilder>();
        for (var k = 0; k < starts.Count; k++) cells.Add(new StringBuilder());
        var col = 0;
        foreach (var r in line.EnumerateRunes())
        {
            var idx = 0;
            for (var k = starts.Count - 1; k >= 0; k--)
                if (col >= starts[k]) { idx = k; break; }
            cells[idx].Append(r.ToString());
            col += RuneWidth(r);
        }
        return cells.Select(c => c.ToString().Trim()).ToList();
    }

    public static int DisplayWidth(string s)
    {
        var w = 0;
        foreach (var r in s.EnumerateRunes()) w += RuneWidth(r);
        return w;
    }

    /// <summary>东亚宽字符占 2 列（与控制台显示一致）。</summary>
    private static int RuneWidth(Rune r)
    {
        var v = r.Value;
        if (v == 0x200B || Rune.GetUnicodeCategory(r) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format) return 0;
        if ((v >= 0x1100 && v <= 0x115F) || (v >= 0x2E80 && v <= 0x303E) || (v >= 0x3041 && v <= 0x33FF) ||
            (v >= 0x3400 && v <= 0x4DBF) || (v >= 0x4E00 && v <= 0x9FFF) || (v >= 0xA000 && v <= 0xA4CF) ||
            (v >= 0xAC00 && v <= 0xD7A3) || (v >= 0xF900 && v <= 0xFAFF) || (v >= 0xFE30 && v <= 0xFE4F) ||
            (v >= 0xFF00 && v <= 0xFF60) || (v >= 0xFFE0 && v <= 0xFFE6) || (v >= 0x1F300 && v <= 0x1F64F) ||
            (v >= 0x1F900 && v <= 0x1F9FF) || (v >= 0x20000 && v <= 0x3FFFD))
            return 2;
        return 1;
    }

}

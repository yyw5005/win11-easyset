using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using YiWeiPCToolbox.Controls;

namespace YiWeiPCToolbox.Core;

public enum SignState { Valid, Unsigned, Invalid, Missing, Unknown }

/// <summary>一个文件的数字签名检查结果。</summary>
public sealed record SignInfo(SignState State, string Signer, string Target = "")
{
    public string Text => State switch
    {
        SignState.Valid => Signer.Length > 0 ? "已签名：" + Signer : "已签名",
        SignState.Unsigned => "未签名",
        SignState.Invalid => "签名无效",
        SignState.Missing => "文件不存在",
        _ => "无法读取签名",
    };

    public PillTone Tone => State switch
    {
        SignState.Valid => PillTone.Success,
        SignState.Unsigned => PillTone.Caution,
        SignState.Invalid or SignState.Missing => PillTone.Critical,
        _ => PillTone.Neutral,
    };
}

/// <summary>
/// v1.7.0：批量检查数字签名。用系统自带的 Get-AuthenticodeSignature（同时认嵌入签名和系统目录签名，
/// 不会把 Windows 自带文件误报成「未签名」）；快捷方式先解析到目标程序再检查。结果按路径缓存，本次运行内有效。
/// 读不到时如实显示「无法读取签名」。
/// </summary>
public static class Authenticode
{
    private static readonly ConcurrentDictionary<string, SignInfo> Cache = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Row
    {
        public string? P { get; set; }
        public string? S { get; set; }
        public string? N { get; set; }
        public string? T { get; set; }
    }

    /// <summary>v1.11.0：签名者名称是否与期望的发布者一致（忽略大小写、逗号与多余空格；期望值可以是完整名称）。</summary>
    public static bool PublisherMatches(string signer, IEnumerable<string> expected)
    {
        static string Norm(string s) => string.Join(" ", s.Replace(",", " ").Replace(".", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        var n = Norm(signer);
        return n.Length > 0 && expected.Any(e => Norm(e) is { Length: > 0 } x && (n == x || n.StartsWith(x + " ")));
    }

    /// <summary>v1.11.0：检查下载的安装包：签名必须有效，且签名者是期望的发布者之一。返回 (是否通过, 说明)。</summary>
    public static async Task<(bool Ok, string Text)> VerifyPublisherAsync(string path, IReadOnlyList<string> expected, CancellationToken ct = default)
    {
        Cache.TryRemove(path, out _);
        var r = (await CheckAsync(new[] { path }, ct)).GetValueOrDefault(path) ?? new SignInfo(SignState.Unknown, "");
        Cache.TryRemove(path, out _);
        if (r.State != SignState.Valid) return (false, "数字签名" + r.Text.Replace("已签名：", "") + "，拒绝安装");
        if (!PublisherMatches(r.Signer, expected)) return (false, $"签名发布者是「{r.Signer}」，与清单要求的「{string.Join(" / ", expected)}」不一致，拒绝安装");
        return (true, "数字签名有效，发布者：" + r.Signer);
    }

    public static async Task<Dictionary<string, SignInfo>> CheckAsync(IEnumerable<string> paths, CancellationToken ct = default)
    {
        var result = new Dictionary<string, SignInfo>(StringComparer.OrdinalIgnoreCase);
        var todo = new List<string>();
        foreach (var raw in paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Cache.TryGetValue(raw, out var c)) { result[raw] = c; continue; }
            string full;
            try { full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(raw)); }
            catch { result[raw] = new SignInfo(SignState.Unknown, ""); continue; }
            if (!File.Exists(full)) { result[raw] = Cache[raw] = new SignInfo(SignState.Missing, ""); continue; }
            todo.Add(raw);
        }
        if (todo.Count == 0) return result;

        var list = Path.Combine(Path.GetTempPath(), $"yiwei-sign-{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllLinesAsync(list, todo.Select(Environment.ExpandEnvironmentVariables), new UTF8Encoding(false), ct);
            var script = $$"""
                $sh = New-Object -ComObject WScript.Shell
                $r = foreach ($f in (Get-Content -LiteralPath '{{list.Replace("'", "''")}}' -Encoding UTF8)) {
                  $t = $f
                  try {
                    if ($f.ToLower().EndsWith('.lnk')) { $x = $sh.CreateShortcut($f).TargetPath; if ($x) { $t = $x } }
                    if (-not (Test-Path -LiteralPath $t -PathType Leaf)) { [pscustomobject]@{P=$f;S='Missing';N='';T=$t}; continue }
                    $s = Get-AuthenticodeSignature -LiteralPath $t -ErrorAction Stop
                    $n = ''; if ($s.SignerCertificate) { $n = $s.SignerCertificate.GetNameInfo('SimpleName', $false) }
                    [pscustomobject]@{P=$f;S=[string]$s.Status;N=$n;T=$t}
                  } catch { [pscustomobject]@{P=$f;S='Error';N='';T=$t} }
                }
                if ($r) { @($r) | ConvertTo-Json -Compress } else { '[]' }
                """;
            var r = await ProcessRunner.PowerShellAsync(script, 120_000, null, ct);
            var json = r.StdOut.Trim();
            if (json.StartsWith("{")) json = "[" + json + "]";
            var rows = json.StartsWith("[") ? JsonSerializer.Deserialize<List<Row>>(json) ?? new() : new();
            var expanded = todo.ToDictionary(Environment.ExpandEnvironmentVariables, p => p, StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (row.P == null || !expanded.TryGetValue(row.P, out var key)) continue;
                var state = row.S switch
                {
                    "Valid" => SignState.Valid,
                    "NotSigned" => SignState.Unsigned,
                    "HashMismatch" or "NotTrusted" => SignState.Invalid,
                    "Missing" => SignState.Missing,
                    _ => SignState.Unknown,
                };
                result[key] = Cache[key] = new SignInfo(state, (row.N ?? "").Trim(), row.T ?? "");
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            Logger.Warn("检查数字签名失败：" + e.Message);
        }
        finally
        {
            try { File.Delete(list); } catch { }
        }
        foreach (var p in todo.Where(p => !result.ContainsKey(p))) result[p] = new SignInfo(SignState.Unknown, "");
        return result;
    }
}

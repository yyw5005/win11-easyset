using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace YiWeiPCToolbox.Core;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Ok => ExitCode == 0;
    public string Combined => string.IsNullOrWhiteSpace(StdErr) ? StdOut.Trim() : (StdOut + "\n" + StdErr).Trim();
}

/// <summary>运行外部命令（隐藏窗口、捕获输出、超时保护）。</summary>
public static class ProcessRunner
{
    private static Encoding OemEncoding
    {
        get
        {
            try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch { return Encoding.UTF8; }
        }
    }

    public static string System32 => Environment.GetFolderPath(Environment.SpecialFolder.System);

    public static async Task<ProcessResult> RunAsync(string file, string args, int timeoutMs = 120_000,
        Encoding? encoding = null, Action<string>? onOutput = null, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding ?? OemEncoding,
            StandardErrorEncoding = encoding ?? OemEncoding,
        };
        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var sbOut = new StringBuilder();
        var sbErr = new StringBuilder();
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (sbOut) sbOut.AppendLine(e.Data);
            onOutput?.Invoke(e.Data);
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (sbErr) sbErr.AppendLine(e.Data);
        };
        try
        {
            p.Start();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new FriendlyException($"无法启动 {file}：{e.Message}", e);
        }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw new FriendlyException(ct.IsCancellationRequested ? "操作已取消。" : $"{Path.GetFileName(file)} 执行超时。");
        }
        p.WaitForExit(); // 确保异步输出读取完毕
        return new ProcessResult(p.ExitCode, sbOut.ToString(), sbErr.ToString());
    }

    /// <summary>以 Windows PowerShell 执行脚本（-EncodedCommand，输出强制 UTF-8，避免中文乱码与转义问题）。</summary>
    public static Task<ProcessResult> PowerShellAsync(string script, int timeoutMs = 180_000,
        Action<string>? onOutput = null, CancellationToken ct = default)
    {
        var full = "$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[System.Text.Encoding]::UTF8;" +
                   "$OutputEncoding=[System.Text.Encoding]::UTF8;" + script;
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        var ps = Path.Combine(System32, "WindowsPowerShell", "v1.0", "powershell.exe");
        return RunAsync(ps, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            timeoutMs, new UTF8Encoding(false), onOutput, ct);
    }

    /// <summary>运行命令，失败时抛出 FriendlyException。</summary>
    public static async Task<ProcessResult> RunCheckedAsync(string file, string args, string what, int timeoutMs = 120_000)
    {
        var r = await RunAsync(file, args, timeoutMs);
        if (!r.Ok) throw new FriendlyException($"{what}失败（退出码 {r.ExitCode}）：{Shorten(r.Combined)}");
        return r;
    }

    public static string Shorten(string s, int max = 300) =>
        string.IsNullOrEmpty(s) ? "无输出" : (s.Length > max ? s[..max] + "…" : s);

    /// <summary>用系统外壳打开（文件、URL、ms-settings: 等）。</summary>
    public static void ShellOpen(string target, string? args = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Arguments = args ?? string.Empty });
        }
        catch (Exception e)
        {
            throw new FriendlyException($"无法打开「{target}」：{e.Message}", e);
        }
    }

    public static string QuoteArg(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";
}

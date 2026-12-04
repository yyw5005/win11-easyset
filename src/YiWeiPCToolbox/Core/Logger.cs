using System.Collections.ObjectModel;
using System.Windows;

namespace YiWeiPCToolbox.Core;

public enum LogLevel { Info, Success, Warning, Error }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Message)
{
    public string TimeText => Time.ToString("yyyy-MM-dd HH:mm:ss");
    public string LevelText => Level switch
    {
        LogLevel.Success => "成功",
        LogLevel.Warning => "警告",
        LogLevel.Error => "错误",
        _ => "信息",
    };
}

/// <summary>操作日志：内存中保留最近记录供「操作日志」页显示，同时按天写入文件。</summary>
public static class Logger
{
    private static readonly object FileLock = new();
    public static ObservableCollection<LogEntry> Entries { get; } = new();

    public static void Info(string msg) => Write(LogLevel.Info, msg);
    public static void Success(string msg) => Write(LogLevel.Success, msg);
    public static void Warn(string msg) => Write(LogLevel.Warning, msg);
    public static void Error(string msg) => Write(LogLevel.Error, msg);

    public static void Write(LogLevel level, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, message);
        try
        {
            lock (FileLock)
            {
                File.AppendAllText(Path.Combine(AppInfo.LogDir, $"{DateTime.Now:yyyy-MM-dd}.log"),
                    $"[{entry.TimeText}] [{entry.LevelText}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // 日志写入失败不影响主流程
        }

        void Add()
        {
            Entries.Insert(0, entry);
            while (Entries.Count > 2000) Entries.RemoveAt(Entries.Count - 1);
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess()) Add();
        else dispatcher.BeginInvoke(Add);
    }

    /// <summary>v1.7.0：日志按天一个文件，只保留最近 30 天，避免日志目录一直变大。</summary>
    public static void PruneOldLogs(int keepDays = 30)
    {
        try
        {
            var cutoff = DateTime.Now.Date.AddDays(-keepDays);
            foreach (var f in Directory.EnumerateFiles(AppInfo.LogDir, "????-??-??.log"))
            {
                if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var d) && d < cutoff)
                {
                    try { File.Delete(f); } catch { }
                }
            }
        }
        catch { }
    }

    public static void LoadToday()
    {
        PruneOldLogs();
        try
        {
            var file = Path.Combine(AppInfo.LogDir, $"{DateTime.Now:yyyy-MM-dd}.log");
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadAllLines(file).TakeLast(300))
            {
                // [time] [level] msg
                if (line.Length < 24 || line[0] != '[') continue;
                var t = line.IndexOf(']');
                var l2 = line.IndexOf(']', t + 1);
                if (t < 0 || l2 < 0) continue;
                DateTime.TryParse(line[1..t], out var time);
                var lv = line[(t + 3)..l2] switch
                {
                    "成功" => LogLevel.Success,
                    "警告" => LogLevel.Warning,
                    "错误" => LogLevel.Error,
                    _ => LogLevel.Info,
                };
                Entries.Insert(0, new LogEntry(time, lv, line[(l2 + 2)..]));
            }
        }
        catch { }
    }
}

using System.Reflection;
using System.Runtime.InteropServices;

namespace Win11EasySet.Core;

/// <summary>应用级常量与路径。</summary>
public static class AppInfo
{
    /// <summary>GitHub 仓库所有者（用于检查更新与链接）。</summary>
    public const string RepoOwner = "yyw5005";

    /// <summary>GitHub 仓库名（改名后仓库名保持不变，旧版本的自动更新依赖它）。</summary>
    public const string RepoName = "win11-easyset";

    public const string AppName = "一维PC工具箱";
    public const string AppNameCn = "一维PC工具箱";

    /// <summary>任务栏分组与系统通知使用的应用标识。</summary>
    public const string AppUserModelId = "yyw5005.YiWeiPCToolbox";

    /// <summary>
    /// 发布文件名前缀。必须保持 Win11EasySet：v1.1.0 的自动更新按「Win11EasySet-v版本-win-x64.zip」查找安装包，
    /// 并在压缩包中查找 Win11EasySet.exe。改了旧版本就无法自动升级。
    /// </summary>
    public const string AssetPrefix = "Win11EasySet";

    public static string RepoUrl => $"https://github.com/{RepoOwner}/{RepoName}";
    public static string ReleasesUrl => $"{RepoUrl}/releases";
    public static string LatestReleaseApi => $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    public static Version Version =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static string VersionText => $"v{Version.Major}.{Version.Minor}.{Version.Build}";

    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>旧版本（Win11 轻松调优）的数据目录。</summary>
    public static string LegacyDataDir { get; } = Path.Combine(LocalAppData, "Win11EasySet");

    /// <summary>数据目录：%LocalAppData%\YiWeiPCToolbox。首次运行时自动从旧目录复制备份、历史与设置。</summary>
    public static string DataDir { get; } = InitDataDir();

    /// <summary>本次启动是否从旧目录迁移了数据（供日志与提示使用）。</summary>
    public static bool MigratedFromLegacy { get; private set; }

    public static string BackupDir => Ensure(Path.Combine(DataDir, "backup"));
    public static string HostsBackupDir => Ensure(Path.Combine(DataDir, "backup", "hosts"));
    public static string LogDir => Ensure(Path.Combine(DataDir, "logs"));
    public static string HistoryFile => Path.Combine(Ensure(DataDir), "history.json");
    public static string SettingsFile => Path.Combine(Ensure(DataDir), "settings.json");
    public static string ProfilesDir => Ensure(Path.Combine(DataDir, "profiles"));
    public static string CacheDir => Ensure(Path.Combine(DataDir, "cache"));

    private static string InitDataDir()
    {
        var dir = Path.Combine(LocalAppData, "YiWeiPCToolbox");
        try
        {
            if (!Directory.Exists(dir) && Directory.Exists(LegacyDataDir))
            {
                CopyDir(LegacyDataDir, dir);
                File.WriteAllText(Path.Combine(dir, "migrated-from-Win11EasySet.txt"),
                    $"已于 {DateTime.Now:yyyy-MM-dd HH:mm:ss} 从 {LegacyDataDir} 复制数据。旧目录未删除，确认无误后可手动删除。");
                MigratedFromLegacy = true;
            }
        }
        catch
        {
            // 迁移失败不影响启动：继续使用新目录（旧数据仍在原处）
        }
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src))
        {
            try { File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), false); } catch { }
        }
        foreach (var d in Directory.GetDirectories(src))
            CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    private static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    public static void ApplyAppUserModelId()
    {
        try { SetCurrentProcessExplicitAppUserModelID(AppUserModelId); } catch { }
    }
}

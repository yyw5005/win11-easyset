using System.Reflection;
using System.Runtime.InteropServices;

namespace YiWeiPCToolbox.Core;

/// <summary>应用级常量与路径。</summary>
public static class AppInfo
{
    /// <summary>GitHub 仓库所有者（用于检查更新与链接）。</summary>
    public const string RepoOwner = "yyw5005";

    /// <summary>
    /// GitHub 仓库名。程序里所有指向仓库的地址都只从这里拼出来。
    /// 仓库在 GitHub 上改名（计划改为 yiwei-pc-toolbox）后，GitHub 会把旧地址自动跳转到新地址，
    /// 更新检查会跟随跳转，所以改名前后的版本都能继续检查更新；改名完成后把这里改成新名字即可。
    /// </summary>
    public const string RepoName = "win11-easyset";

    public const string AppName = "一维PC工具箱";
    public const string AppNameCn = "一维PC工具箱";

    /// <summary>任务栏分组与系统通知使用的应用标识。</summary>
    public const string AppUserModelId = "yyw5005.YiWeiPCToolbox";

    /// <summary>程序文件名（v1.4.0 起为中文名，桌面上直接显示「一维PC工具箱」）。</summary>
    public const string ExeName = "一维PC工具箱.exe";

    /// <summary>v1.3.0 的程序文件名（英文）。仍可正常运行，启动时会询问一次是否改成中文名。</summary>
    public const string AsciiExeName = "YiWeiPCToolbox.exe";

    /// <summary>新建快捷方式时使用的名称。</summary>
    public const string ShortcutName = "一维PC工具箱";

    /// <summary>
    /// 发布文件名前缀。v1.5.0 起每个版本只发布一个文件：YiWeiPCToolbox-v版本.exe（单文件程序）。
    /// 不用中文名，是因为 GitHub 会把资产名里的非字母数字字符替换掉；下载后由更新器 / 改名提示改成「一维PC工具箱.exe」。
    /// v1.3.0 ~ v1.4.0 为 YiWeiPCToolbox-v版本-win-x64.zip / .sha256.txt（新更新器仍兼容）。
    /// </summary>
    public const string AssetPrefix = "YiWeiPCToolbox";

    /// <summary>
    /// 旧名称（v1.0.0 ~ v1.2.0）。只用于兼容：旧版自动更新按「Win11EasySet-v版本-win-x64.zip」查找安装包、
    /// 在压缩包中查找 Win11EasySet.exe，所以发布时同时附带一份旧文件名的兼容包；以及迁移旧数据目录、旧计划任务、旧注册表键。
    /// </summary>
    public const string LegacyName = "Win11EasySet";
    public const string LegacyExeName = LegacyName + ".exe";

    public static string RepoUrl => $"https://github.com/{RepoOwner}/{RepoName}";
    public static string ReleasesUrl => $"{RepoUrl}/releases";
    public static string IssuesUrl => $"{RepoUrl}/issues";
    /// <summary>v1.5.0 起的发布文件名。</summary>
    public static string ExeAssetName(string tag) => $"{AssetPrefix}-{tag}.exe";

    public static string LatestReleaseApi => $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    /// <summary>
    /// 当前程序是否还在用旧文件名运行：Win11EasySet.exe（v1.1.0 / v1.2.0 自动更新升级上来）或 YiWeiPCToolbox.exe（v1.3.0）。
    /// </summary>
    public static bool RunningAsLegacyExe
    {
        get
        {
            var n = Path.GetFileName(Environment.ProcessPath ?? "");
            return string.Equals(n, LegacyExeName, StringComparison.OrdinalIgnoreCase) || string.Equals(n, AsciiExeName, StringComparison.OrdinalIgnoreCase)
                   // v1.5.0 起发布文件是 YiWeiPCToolbox-v版本.exe（GitHub 会改掉中文资产名），手动下载后也提议改成中文名
                   || (n.StartsWith(AssetPrefix + "-v", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>自动更新时在安装包里认这三种程序文件名（按顺序优先）。</summary>
    public static readonly string[] KnownExeNames = { ExeName, AsciiExeName, LegacyExeName };

    public static Version Version =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static string VersionText => $"v{Version.Major}.{Version.Minor}.{Version.Build}";

    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>旧版本（v1.1.0 及更早）的数据目录。</summary>
    public static string LegacyDataDir { get; } = Path.Combine(LocalAppData, LegacyName);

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
                File.WriteAllText(Path.Combine(dir, $"migrated-from-{LegacyName}.txt"),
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

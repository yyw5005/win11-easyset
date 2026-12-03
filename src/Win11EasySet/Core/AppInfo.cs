using System.Reflection;

namespace Win11EasySet.Core;

/// <summary>应用级常量与路径。</summary>
public static class AppInfo
{
    /// <summary>GitHub 仓库所有者（用于检查更新与链接）。</summary>
    public const string RepoOwner = "yyw5005";

    /// <summary>GitHub 仓库名。</summary>
    public const string RepoName = "win11-easyset";

    public const string AppName = "Win11 EasySet";
    public const string AppNameCn = "Win11 EasySet · Windows 11 调优助手";

    public static string RepoUrl => $"https://github.com/{RepoOwner}/{RepoName}";
    public static string ReleasesUrl => $"{RepoUrl}/releases";
    public static string LatestReleaseApi => $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    public static Version Version =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public static string VersionText => $"v{Version.Major}.{Version.Minor}.{Version.Build}";

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Win11EasySet");

    public static string BackupDir => Ensure(Path.Combine(DataDir, "backup"));
    public static string HostsBackupDir => Ensure(Path.Combine(DataDir, "backup", "hosts"));
    public static string LogDir => Ensure(Path.Combine(DataDir, "logs"));
    public static string HistoryFile => Path.Combine(Ensure(DataDir), "history.json");
    public static string SettingsFile => Path.Combine(Ensure(DataDir), "settings.json");
    public static string ProfilesDir => Ensure(Path.Combine(DataDir, "profiles"));

    private static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }
}

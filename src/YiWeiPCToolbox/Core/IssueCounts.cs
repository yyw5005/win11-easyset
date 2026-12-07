using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Core;

/// <summary>
/// v1.10.0 共享的「待处理问题数」状态：顶栏模块角标、侧栏角标、首页卡片、各页面统计都只从这里读，
/// 操作成功后由执行操作的服务立即写回，避免各页面各自缓存导致数字不一致。数字都来自真实检查结果，-1 表示还没检查过。
/// </summary>
public static class IssueCounts
{
    /// <summary>任意计数变化时触发（已切到界面线程）。</summary>
    public static event Action? Changed;

    public static int DriverProblems => AppSettings.Current.DriverProblemCount;
    public static int DriverUpdates => AppSettings.Current.DriverUpdateCount;
    public static int SoftwareUpdates => AppSettings.Current.SoftwareUpdateCount;

    /// <summary>驱动角标 = 需要处理的问题设备（不含「已禁用」「未连接」）+ 还没安装的驱动更新。</summary>
    public static int DriverBadge => Math.Max(0, DriverProblems) + Math.Max(0, DriverUpdates);

    public static void SetDriverProblems(int n) => Set(() => AppSettings.Current.DriverProblemCount = Math.Max(0, n));
    public static void SetDriverUpdates(int n) => Set(() => AppSettings.Current.DriverUpdateCount = Math.Max(0, n));

    private static void Set(Action write)
    {
        write();
        AppSettings.Current.SaveSoon();
        Shell.RunOnUi(() => Changed?.Invoke());
        Shell.RaiseBadgesChanged();
    }
}

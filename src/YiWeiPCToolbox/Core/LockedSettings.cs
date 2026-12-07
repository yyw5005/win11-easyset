namespace YiWeiPCToolbox.Core;

/// <summary>
/// v1.11.0「系统已锁定」状态：Windows 11 24H2 的 UCPD、受保护注册表、组策略会拒绝第三方程序修改少数设置。
/// 写入被拒绝时记下这一项（键见 <see cref="AppSettings.LockedItems"/>），之后：
///  • 体检不再为它扣分，单独标注「系统已锁定，无法自动修改」，并给「打开系统设置」；
///  • 设置卡片显示「系统已锁定」，而不是每次都弹错误。
/// 只记录真实发生过的拒绝；同一项以后修改成功会自动解除。
/// </summary>
public static class LockedSettings
{
    public static event Action? Changed;

    public static bool IsLocked(string key)
    {
        lock (AppSettings.Current.LockedItems)
            return AppSettings.Current.LockedItems.Contains(key, StringComparer.OrdinalIgnoreCase);
    }

    public static void Mark(string key)
    {
        var list = AppSettings.Current.LockedItems;
        lock (list)
        {
            if (list.Contains(key, StringComparer.OrdinalIgnoreCase)) return;
            list.Add(key);
        }
        AppSettings.Current.SaveSoon();
        Changed?.Invoke();
    }

    public static void Clear(string key)
    {
        var list = AppSettings.Current.LockedItems;
        int removed;
        lock (list) removed = list.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) return;
        AppSettings.Current.SaveSoon();
        Changed?.Invoke();
    }

    public static void ClearAll()
    {
        lock (AppSettings.Current.LockedItems) AppSettings.Current.LockedItems.Clear();
        AppSettings.Current.SaveSoon();
        Changed?.Invoke();
    }

    public static int Count
    {
        get { lock (AppSettings.Current.LockedItems) return AppSettings.Current.LockedItems.Count; }
    }

    /// <summary>这个异常是不是「系统拒绝修改」（UCPD / 受保护键 / 组策略 / 拒绝访问）。</summary>
    public static bool IsLockError(Exception e) => e switch
    {
        TweakBlockedException => true,
        UnauthorizedAccessException or System.Security.SecurityException => true,
        AggregateException a => a.InnerExceptions.Any(IsLockError),
        _ => e.InnerException != null && IsLockError(e.InnerException),
    };

    /// <summary>界面上统一使用的短句。</summary>
    public const string ShortText = "系统已锁定，无法自动修改";
    public const string Explain = "Windows 不允许第三方程序修改这一项（UCPD 保护、受保护的注册表或组策略），本工具不会强行绕过。可以在系统设置里手动更改。";
}

namespace YiWeiPCToolbox.Core;

/// <summary>
/// 写入被系统拒绝（常见于 Windows 11 24H2 的 UCPD「用户选择保护驱动」保护的键，
/// 或被组策略 / 篡改防护锁定的键）。界面捕获后给出友好提示，不会让程序崩溃。
/// </summary>
public sealed class TweakBlockedException : Exception
{
    public string? SettingsUri { get; }

    public TweakBlockedException(string message, string? settingsUri = null, Exception? inner = null)
        : base(message, inner) => SettingsUri = settingsUri;
}

/// <summary>可预期的业务错误（命令执行失败等），消息直接展示给用户。</summary>
public sealed class FriendlyException : Exception
{
    public FriendlyException(string message, Exception? inner = null) : base(message, inner) { }
}

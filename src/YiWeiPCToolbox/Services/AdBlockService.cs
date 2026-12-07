using Microsoft.Win32;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

public sealed record AdValue(string Path, string Name, int Off);

/// <summary>一项系统内置的广告 / 推荐 / 提示。全部是 Windows「设置」里本来就有的开关对应的当前用户注册表值。</summary>
public sealed record AdItem(string Id, string Title, string Description, AdValue[] Values)
{
    /// <summary>已拦截 = 所有值都等于关闭值。值不存在时 Windows 默认是开启状态。</summary>
    public bool IsBlocked => Values.All(v => RegistryHelper.GetDword(v.Path, v.Name) == v.Off);

    /// <summary>v1.11.0：锁定状态的键（写入曾被系统拒绝）。</summary>
    public string LockKey => "ad:" + Id;
    public bool IsLocked => LockedSettings.IsLocked(LockKey);

    /// <summary>对应的系统设置页（被系统锁定时引导用户手动关闭）。</summary>
    public string SettingsUri => Id switch
    {
        "start_suggest" or "start_iris" => "ms-settings:personalization-start",
        "lock_tips" => "ms-settings:lockscreen",
        "tips" or "toast_suggest" or "welcome" or "scoobe" => "ms-settings:notifications",
        "settings_suggest" or "ad_id" => "ms-settings:privacy-general",
        "search_highlights" => "ms-settings:search-permissions",
        "sync_ads" => "ms-settings:privacy-general",
        "tailored" => "ms-settings:privacy-feedback",
        _ => "ms-settings:privacy",
    };
}

/// <summary>逐项拦截的结果：成功的、被系统锁定的、其他原因失败的。</summary>
public sealed record AdBlockOutcome(List<AdItem> Done, List<AdItem> Locked, List<(AdItem Item, string Error)> Failed);

public sealed record AppNotification(string Key, string DisplayName, bool Enabled);

public sealed record DefaultBrowserInfo(string ProgId, string Name, string Note);

/// <summary>
/// 弹窗与广告：关闭 Windows 自带的推荐、提示与广告；管理各应用的通知（右下角弹窗）；检查默认浏览器。
/// 只修改当前用户的设置项，每次修改都先快照 + 导出 .reg，可在操作历史中撤销。
/// </summary>
public static class AdBlockService
{
    private const string Cdm = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string Adv = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string NotifSettings = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

    public static readonly IReadOnlyList<AdItem> Items = new[]
    {
        new AdItem("start_suggest", "开始菜单中的推荐应用", "开始菜单里偶尔出现的「推荐」应用与广告",
            new[] { new AdValue(Cdm, "SystemPaneSuggestionsEnabled", 0), new AdValue(Cdm, "SubscribedContent-338388Enabled", 0) }),
        new AdItem("start_iris", "开始菜单中的提示与新应用推荐", "Windows 11 开始菜单「推荐」区域中的提示、快捷方式和新应用",
            new[] { new AdValue(Adv, "Start_IrisRecommendations", 0) }),
        new AdItem("lock_tips", "锁屏界面的趣味知识与提示", "锁屏上叠加显示的「趣味知识、提示、技巧」",
            new[] { new AdValue(Cdm, "RotatingLockScreenOverlayEnabled", 0), new AdValue(Cdm, "SubscribedContent-338387Enabled", 0) }),
        new AdItem("tips", "使用 Windows 时的提示和建议", "右下角不定期弹出的使用技巧通知",
            new[] { new AdValue(Cdm, "SubscribedContent-338389Enabled", 0) }),
        new AdItem("settings_suggest", "「设置」中的推荐内容", "系统设置页面顶部的推荐与广告卡片",
            new[] { new AdValue(Cdm, "SubscribedContent-338393Enabled", 0), new AdValue(Cdm, "SubscribedContent-353694Enabled", 0), new AdValue(Cdm, "SubscribedContent-353696Enabled", 0) }),
        new AdItem("welcome", "更新后的欢迎页", "大版本更新后打开的「新功能介绍」页面",
            new[] { new AdValue(Cdm, "SubscribedContent-310093Enabled", 0) }),
        new AdItem("scoobe", "「完成设备设置」提醒", "开机后弹出的「让我们完成设备设置」全屏提示（推销微软账户和服务）",
            new[] { new AdValue(@"HKCU\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0) }),
        new AdItem("silent_apps", "自动安装推荐应用", "系统在后台自动安装的推荐应用（如部分游戏、社交软件）",
            new[] { new AdValue(Cdm, "SilentInstalledAppsEnabled", 0) }),
        new AdItem("sync_ads", "资源管理器中的 OneDrive 推广", "文件资源管理器顶部的同步服务提供商通知",
            new[] { new AdValue(Adv, "ShowSyncProviderNotifications", 0) }),
        new AdItem("search_highlights", "搜索框中的「搜索要点」", "任务栏搜索框和搜索页面中的热点图片与推荐",
            new[] { new AdValue(@"HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0) }),
        new AdItem("toast_suggest", "通知中心的「建议」", "以系统通知形式出现的建议",
            new[] { new AdValue(NotifSettings + @"\Windows.SystemToast.Suggested", "Enabled", 0) }),
        new AdItem("ad_id", "个性化广告（广告 ID）", "允许应用使用广告 ID 推送个性化广告",
            new[] { new AdValue(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0) }),
        new AdItem("tailored", "定制体验", "根据诊断数据推送个性化提示、广告和推荐",
            new[] { new AdValue(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0) }),
    };

    public static async Task SetBlockedAsync(IReadOnlyList<AdItem> items, bool block)
    {
        if (items.Count == 0) return;
        var targets = items.SelectMany(i => i.Values).GroupBy(v => v.Path).Select(g => RegTarget.Values(g.Key, g.Select(v => v.Name).ToArray()));
        var title = items.Count == 1 ? items[0].Title : $"广告与推荐（{items.Count} 项）";
        await TweakEngine.RecordRegistryChangeAsync(title, block ? "显示" : "拦截", block ? "拦截" : "显示", targets, () => Task.Run(() =>
        {
            foreach (var v in items.SelectMany(i => i.Values))
            {
                if (block) RegistryHelper.SetValue(v.Path, v.Name, v.Off, RegKind.DWord);
                else RegistryHelper.DeleteValue(v.Path, v.Name); // 删除 = 恢复 Windows 默认（开启）
            }
            SystemActions.BroadcastSettingChange();
        }));
    }

    /// <summary>
    /// v1.11.0：逐项拦截 / 恢复。被系统拒绝的项（24H2 UCPD、受保护键、组策略）记为「系统已锁定」，其余照常修改；
    /// 只有真正改成功的项写进同一条操作历史（快照只含这些项，撤销不会去碰锁定的键）。
    /// </summary>
    public static async Task<AdBlockOutcome> SetBlockedEachAsync(IReadOnlyList<AdItem> items, bool block)
    {
        var done = new List<AdItem>();
        var locked = new List<AdItem>();
        var failed = new List<(AdItem, string)>();
        if (items.Count == 0) return new(done, locked, failed);
        // 先快照全部，逐项写；写完后只保留成功项的快照
        var all = items.SelectMany(i => i.Values).GroupBy(v => v.Path).Select(g => RegTarget.Values(g.Key, g.Select(v => v.Name).ToArray())).ToList();
        var snapshot = await Task.Run(() => RegSnapshot.Capture(all));
        await Task.Run(() =>
        {
            foreach (var item in items)
            {
                try
                {
                    foreach (var v in item.Values)
                    {
                        if (block) RegistryHelper.SetValue(v.Path, v.Name, v.Off, RegKind.DWord);
                        else RegistryHelper.DeleteValue(v.Path, v.Name);
                    }
                    done.Add(item);
                }
                catch (Exception e) when (LockedSettings.IsLockError(e)) { locked.Add(item); }
                catch (Exception e) { failed.Add((item, e.Message)); }
            }
            if (done.Count > 0) SystemActions.BroadcastSettingChange();
        });
        foreach (var l in locked) LockedSettings.Mark(l.LockKey);
        foreach (var d in done) LockedSettings.Clear(d.LockKey);
        if (done.Count > 0)
        {
            var keep = done.SelectMany(i => i.Values).Select(v => v.Path.ToUpperInvariant()).ToHashSet();
            var names = done.SelectMany(i => i.Values).Select(v => (v.Path.ToUpperInvariant(), v.Name.ToUpperInvariant())).ToHashSet();
            snapshot.Keys.RemoveAll(k => !keep.Contains(k.Path.ToUpperInvariant()));
            foreach (var k in snapshot.Keys.Where(k => k.CapturedNames != null))
            {
                k.CapturedNames = k.CapturedNames!.Where(n => names.Contains((k.Path.ToUpperInvariant(), n.ToUpperInvariant()))).ToList();
                k.Values.RemoveAll(v => !names.Contains((k.Path.ToUpperInvariant(), v.Name.ToUpperInvariant())));
            }
            var title = done.Count == 1 ? done[0].Title : $"广告与推荐（{done.Count} 项）";
            var file = TweakEngine.WriteBackup(snapshot, "registry", $"一维PC工具箱 自动备份\n{title}\n时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            HistoryService.Add(new HistoryEntry
            {
                Kind = "registry", Title = title, FromLabel = block ? "显示" : "拦截", ToLabel = block ? "拦截" : "显示",
                Snapshot = snapshot, BackupFile = file,
            });
        }
        return new(done, locked, failed);
    }

    // ───────────── 应用通知 ─────────────

    public static List<AppNotification> LoadNotifications()
    {
        var list = new List<AppNotification>();
        foreach (var key in RegistryHelper.SubKeyNames(NotifSettings))
        {
            if (key.StartsWith("Windows.SystemToast.", StringComparison.OrdinalIgnoreCase) && key != "Windows.SystemToast.Suggested") continue;
            var enabled = RegistryHelper.GetDword($@"{NotifSettings}\{key}", "Enabled") != 0;
            list.Add(new AppNotification(key, FriendlyName(key), enabled));
        }
        return list.OrderBy(n => n.DisplayName, StringComparer.CurrentCulture).ToList();
    }

    private static string FriendlyName(string aumid)
    {
        var s = aumid;
        var bang = s.IndexOf('!');
        if (bang > 0) s = s[..bang];
        var underscore = s.IndexOf('_');
        if (underscore > 0 && s.Contains('.')) s = s[..underscore];
        if (s.StartsWith("{")) s = Path.GetFileNameWithoutExtension(s.Split('\\').Last());
        return s.Length == 0 ? aumid : s;
    }

    public static Task SetNotificationAsync(AppNotification n, bool enabled)
    {
        var path = $@"{NotifSettings}\{n.Key}";
        return TweakEngine.RecordRegistryChangeAsync($"应用通知：{n.DisplayName}", n.Enabled ? "允许" : "关闭", enabled ? "允许" : "关闭",
            new[] { RegTarget.Values(path, "Enabled") }, () => Task.Run(() =>
            {
                if (enabled) RegistryHelper.DeleteValue(path, "Enabled");
                else RegistryHelper.SetValue(path, "Enabled", 0, RegKind.DWord);
            }));
    }

    public static bool? GlobalToastEnabled() =>
        RegistryHelper.GetDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled") is { } v ? v != 0 : true;

    // ───────────── 默认浏览器 ─────────────

    public static DefaultBrowserInfo ReadDefaultBrowser()
    {
        var progId = RegistryHelper.GetString(@"HKCU\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", "ProgId")
                     ?? RegistryHelper.GetString(@"HKCU\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice", "ProgId");
        if (string.IsNullOrEmpty(progId)) return new DefaultBrowserInfo("", "无法读取", "没有找到用户选择的默认浏览器记录。");
        var appName = RegistryHelper.GetString($@"HKCR\{progId}\Application", "ApplicationName");
        if (appName != null && IndirectString.IsIndirect(appName)) appName = IndirectString.Resolve(appName) is { Length: > 0 } r0 ? r0 : null; // v1.8.0：资源字符串解析成文字
        var name = appName ?? progId switch
        {
            "MSEdgeHTM" => "Microsoft Edge",
            "ChromeHTML" => "Google Chrome",
            "BraveHTML" => "Brave",
            "IE.HTTP" or "IE.HTTPS" => "Internet Explorer",
            _ when progId.StartsWith("FirefoxURL", StringComparison.OrdinalIgnoreCase) => "Firefox",
            _ when progId.StartsWith("Opera", StringComparison.OrdinalIgnoreCase) => "Opera",
            _ => progId,
        };
        return new DefaultBrowserInfo(progId, name, "默认浏览器受 Windows 保护（UserChoice 校验），本工具只读取不修改，如需更改请在系统设置中操作。");
    }
}

using YiWeiPCToolbox.Core;
using static YiWeiPCToolbox.Tweaks.RegOp;

namespace YiWeiPCToolbox.Tweaks;

/// <summary>
/// v1.6.0 新增设置项（来自 GitHub / X / 中文社区调研里的高频痛点，均为可撤销的注册表开关）。
/// 标注「社区资料」的键值不是微软文档里的，未在真机验证；读不到时状态显示为默认值。
/// </summary>
public static partial class TweakCatalog
{
    private const string Ime = @"HKCU\Software\Microsoft\InputMethod\Settings\CHS";
    private const string Acc = @"HKCU\Control Panel\Accessibility";

    private static void AddV16(List<Tweak> list)
    {
        const TweakCategory sy = TweakCategory.System, ex = TweakCategory.Explorer, pf = TweakCategory.Performance, pv = TweakCategory.Privacy;

        // ───── 声音 ─────
        list.Add(Choice("system.audio_ducking", sy, "通话时其他声音自动变小",
            "微信 / QQ / 腾讯会议 / 钉钉一通话，游戏、视频、音乐会被系统自动压低 80%。可改成「不执行任何操作」。对应「声音控制面板 → 通信」。",
            new[]
            {
                new TweakOption("1", "降低 80%（系统默认）", Dword(@"HKCU\Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", 1, 1)),
                new TweakOption("2", "降低 50%", Dword(@"HKCU\Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", 2, 1)),
                new TweakOption("0", "其他声音全部静音", Dword(@"HKCU\Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", 0, 1)),
                new TweakOption("3", "不执行任何操作", Dword(@"HKCU\Software\Microsoft\Multimedia\Audio", "UserDuckingPreference", 3, 1)),
            }, defaultKey: "1", recommended: "3", glyph: Glyphs.Ringer,
            keywords: new[] { "闪避", "通话", "音量变小", "声音变小", "微信", "会议", "ducking" }));

        // ───── 微软拼音省心包 ─────
        list.Add(Toggle("system.ime_cloud", sy, "微软拼音：关闭必应云候选",
            "关闭后输入时不再联网请求云候选，也不会弹出「启用必应建议」。",
            on: new[] { Dword(Ime, "Enable Cloud Candidate", 0, 1) },
            off: new[] { Dword(Ime, "Enable Cloud Candidate", 1, 1) },
            defaultKey: "off", recommended: "on", glyph: Glyphs.Cloud, settingsUri: "ms-settings:regionlanguage-chsime-pinyin",
            keywords: new[] { "输入法", "拼音", "云候选", "必应建议", "ime" }));
        list.Add(Toggle("system.ime_default_en", sy, "微软拼音：默认英文模式",
            "切换到微软拼音时默认是英文模式（按 Shift 切中文），写代码、打游戏时不再误打出中文。",
            on: new[] { Dword(Ime, "Default Mode", 1, 0) },
            off: new[] { Dword(Ime, "Default Mode", 0, 0) },
            glyph: Glyphs.Edit, settingsUri: "ms-settings:regionlanguage-chsime-pinyin",
            keywords: new[] { "输入法", "拼音", "英文模式", "中英文", "ime" }));
        list.Add(Toggle("system.ime_legacy", sy, "微软拼音：使用以前版本",
            "新版候选框不显示、全屏游戏被输入法挤出时，可改用以前版本的微软拼音（微软官方提供的兼容开关）。注册表位置来自社区资料，未在真机验证；无效时请点「打开拼音设置」在「常规 → 兼容性」里手动打开。",
            on: new[] { Dword(@"HKCU\Software\Microsoft\Input\TSF\Tsf3Override\{81d4e9c9-1d3b-41bc-9e6c-4b40bf79e35e}", "NoTsf3Override2", 1, 0) },
            off: new[] { Del(@"HKCU\Software\Microsoft\Input\TSF\Tsf3Override\{81d4e9c9-1d3b-41bc-9e6c-4b40bf79e35e}", "NoTsf3Override2", 0) },
            glyph: Glyphs.Undo, settingsUri: "ms-settings:regionlanguage-chsime-pinyin", effect: ApplyEffect.SignOut,
            actions: new[] { OpenSettings("打开拼音设置", "ms-settings:regionlanguage-chsime-pinyin") },
            keywords: new[] { "输入法", "拼音", "以前版本", "旧版", "候选框", "ime" }));

        // ───── 粘滞键等快捷键误触 ─────
        list.Add(Toggle("system.sticky_hotkeys", sy, "关闭粘滞键 / 筛选键 / 切换键的快捷键",
            "打游戏连按 5 次 Shift 不再弹出粘滞键，按住右 Shift 8 秒不再打开筛选键。只关闭快捷键触发，辅助功能本身仍可在设置里打开。",
            on: new[] { Str(Acc + @"\StickyKeys", "Flags", "506", "510"), Str(Acc + @"\ToggleKeys", "Flags", "58", "62"), Str(Acc + @"\Keyboard Response", "Flags", "122", "126") },
            off: new[] { Str(Acc + @"\StickyKeys", "Flags", "510", "510"), Str(Acc + @"\ToggleKeys", "Flags", "62", "62"), Str(Acc + @"\Keyboard Response", "Flags", "126", "126") },
            recommended: "on", glyph: Glyphs.Game, effect: ApplyEffect.SignOut,
            keywords: new[] { "粘滞键", "筛选键", "Shift", "游戏", "误触", "sticky" }));
        list.Add(Toggle("system.narrator_hotkey", sy, "关闭讲述人快捷键（Win + Ctrl + Enter）",
            "避免误按后突然开始朗读屏幕。讲述人仍可在设置里打开。",
            on: new[] { Dword(@"HKCU\Software\Microsoft\Narrator\NoRoam", "WinEnterLaunchEnabled", 0, 1) },
            off: new[] { Dword(@"HKCU\Software\Microsoft\Narrator\NoRoam", "WinEnterLaunchEnabled", 1, 1) },
            recommended: "on", glyph: Glyphs.Megaphone, keywords: new[] { "讲述人", "朗读", "误触", "narrator" }));
        list.Add(Toggle("system.printscreen_snip", sy, "PrtScn 键打开截图工具",
            "开：按 PrtScn 打开「截图工具」框选截图；关：PrtScn 恢复为整屏复制到剪贴板（适合用 QQ / 微信 / Snipaste 截图的人）。",
            on: new[] { Dword(@"HKCU\Control Panel\Keyboard", "PrintScreenKeyForSnippingEnabled", 1, 1) },
            off: new[] { Dword(@"HKCU\Control Panel\Keyboard", "PrintScreenKeyForSnippingEnabled", 0, 1) },
            defaultKey: "on", glyph: Glyphs.Display, keywords: new[] { "截图", "PrtScn", "PrintScreen", "截屏" }));

        // ───── 开机与资源管理器 ─────
        list.Add(Toggle("performance.startup_delay", pf, "取消开机后启动项的人为延迟",
            "Windows 登录后会故意等几秒才运行开机启动项。关闭这个等待，托盘软件更快出现。键值来自社区资料（非微软文档），系统更新可能重置。",
            on: new[] { Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0), Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState", 0) },
            off: new[] { DelKey(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize") },
            glyph: Glyphs.Speed, keywords: new[] { "开机", "启动延迟", "启动项", "startup delay" }));
        list.Add(Toggle("explorer.folder_type_off", ex, "关闭文件夹类型自动识别",
            "打开放了大量图片 / 音乐的文件夹时，资源管理器会先「识别类型」导致卡顿、绿条慢慢走。关闭后所有文件夹按「常规项目」显示。关闭此项时只删除该设置，已单独保存过视图的文件夹不会自动恢复。",
            on: new[] { Str(@"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell", "FolderType", "NotSpecified") },
            off: new[] { Del(@"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell", "FolderType", null, RegKind.String) },
            glyph: Glyphs.FolderOpen, effect: ApplyEffect.RestartExplorer, keywords: new[] { "文件夹", "打开慢", "卡顿", "绿条", "folder type" }));
        list.Add(Toggle("explorer.confirm_delete", ex, "删除文件时弹出确认框",
            "按 Delete 删除到回收站前先确认，防止误删。",
            on: new[] { Dword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "ConfirmFileDelete", 1) },
            off: new[] { Del(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "ConfirmFileDelete", 0) },
            glyph: Glyphs.Delete, keywords: new[] { "删除确认", "误删", "回收站" }));
        list.Add(Toggle("explorer.restore_folders", ex, "开机后恢复上次打开的文件夹窗口",
            "注销 / 重启前开着的资源管理器窗口，登录后自动重新打开。",
            on: new[] { Dword(Adv, "PersistBrowsers", 1, 0) },
            off: new[] { Dword(Adv, "PersistBrowsers", 0, 0) },
            glyph: Glyphs.History, keywords: new[] { "恢复文件夹", "重新打开", "窗口" }));
        list.Add(Toggle("explorer.hide_home_gallery", ex, "导航栏隐藏「主文件夹」与「图库」",
            "Win11 资源管理器左侧的「主文件夹」「图库」用不上时可以隐藏，导航栏更清爽。",
            on: new[]
            {
                Dword(@"HKCU\Software\Classes\CLSID\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}", "System.IsPinnedToNameSpaceTree", 0),
                Dword(@"HKCU\Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", "System.IsPinnedToNameSpaceTree", 0),
            },
            off: new[] { DelKey(@"HKCU\Software\Classes\CLSID\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}"), DelKey(@"HKCU\Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}") },
            glyph: Glyphs.Folder, minBuild: 22621, effect: ApplyEffect.RestartExplorer,
            keywords: new[] { "导航栏", "主文件夹", "图库", "gallery", "home" }));

        // ───── 右键菜单（v1.6.0：复制路径 / 记事本打开 / 此处打开 PowerShell） ─────
        const string fileShell = @"HKCU\Software\Classes\*\shell", dirShell = @"HKCU\Software\Classes\Directory\shell", bgShell = @"HKCU\Software\Classes\Directory\Background\shell";
        const string copyCmd = "cmd.exe /c echo|set /p=\"%1\"|clip";
        list.Add(Toggle("explorer.menu_copy_path", ex, "右键菜单：复制路径",
            "在文件和文件夹的右键菜单里加「复制路径」，点一下把完整路径复制到剪贴板（会一闪而过一个命令行窗口）。Win11 也可以选中后按 Ctrl + Shift + C。",
            on: new[]
            {
                Str(fileShell + @"\YiWei.CopyPath", "MUIVerb", "复制路径"), Str(fileShell + @"\YiWei.CopyPath", "Icon", "imageres.dll,-5302"),
                Str(fileShell + @"\YiWei.CopyPath\command", null, copyCmd),
                Str(dirShell + @"\YiWei.CopyPath", "MUIVerb", "复制路径"), Str(dirShell + @"\YiWei.CopyPath", "Icon", "imageres.dll,-5302"),
                Str(dirShell + @"\YiWei.CopyPath\command", null, copyCmd),
            },
            off: new[] { DelKey(fileShell + @"\YiWei.CopyPath"), DelKey(dirShell + @"\YiWei.CopyPath") },
            glyph: Glyphs.Copy, keywords: new[] { "右键", "复制路径", "copy path", "路径" }));
        list.Add(Toggle("explorer.menu_notepad", ex, "右键菜单：用记事本打开",
            "任意文件右键直接用记事本打开（查看 .ini、.log、无扩展名文件很方便）。",
            on: new[]
            {
                Str(fileShell + @"\YiWei.Notepad", "MUIVerb", "用记事本打开"), Str(fileShell + @"\YiWei.Notepad", "Icon", "notepad.exe"),
                Str(fileShell + @"\YiWei.Notepad\command", null, "notepad.exe \"%1\""),
            },
            off: new[] { DelKey(fileShell + @"\YiWei.Notepad") },
            glyph: Glyphs.Edit, keywords: new[] { "右键", "记事本", "notepad" }));
        list.Add(Toggle("explorer.menu_powershell_here", ex, "右键菜单：在此处打开 PowerShell",
            "在文件夹空白处右键打开当前目录的 PowerShell 窗口（普通权限）。",
            on: new[]
            {
                Str(bgShell + @"\YiWei.PowerShell", "MUIVerb", "在此处打开 PowerShell"), Str(bgShell + @"\YiWei.PowerShell", "Icon", "powershell.exe"),
                Str(bgShell + @"\YiWei.PowerShell\command", null, "powershell.exe -NoExit -NoLogo -Command \"Set-Location -LiteralPath '%V'\""),
            },
            off: new[] { DelKey(bgShell + @"\YiWei.PowerShell") },
            glyph: Glyphs.CommandPrompt, keywords: new[] { "右键", "PowerShell", "终端", "命令行" }));

        // ───── 显示 ─────
        list.Add(Toggle("performance.mpo_off", pf, "关闭多平面叠加（MPO）",
            "Chrome / Discord 硬件加速或游戏时画面闪黑、闪烁、掉帧，常见原因之一是 MPO。只建议在出现闪烁时使用；新驱动上可能无效。需要重启。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5) },
            off: new[] { Del(@"HKLM\SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode") },
            risk: RiskLevel.NeedRestart, effect: ApplyEffect.Reboot, glyph: Glyphs.Display,
            keywords: new[] { "闪烁", "闪黑", "黑屏", "MPO", "多平面" }));

        // ───── 厂商软件推装 ─────
        list.Add(Toggle("privacy.block_wpbt", pv, "阻止主板固件自动安装厂商软件（WPBT）",
            "部分主板会通过固件（WPBT）在重装系统后自动装上厂商的驱动助手 / 软件中心。开启后阻止。少数防盗追踪软件也用这个机制，界面如实提醒。",
            on: new[] { Dword(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager", "DisableWpbtExecution", 1, 0) },
            off: new[] { Del(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager", "DisableWpbtExecution", 0) },
            risk: RiskLevel.NeedRestart, effect: ApplyEffect.Reboot, glyph: Glyphs.Shield,
            keywords: new[] { "主板", "厂商软件", "自动安装", "WPBT", "推装" }));
        list.Add(Toggle("privacy.block_device_apps", pv, "阻止设备配套应用自动安装",
            "插入鼠标、耳机等设备时，不再自动从网络下载安装厂商的配套应用（设备元数据）。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Device Metadata", "PreventDeviceMetadataFromNetwork", 1, 0) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Device Metadata", "PreventDeviceMetadataFromNetwork", 0) },
            glyph: Glyphs.Devices, keywords: new[] { "配套应用", "外设", "自动安装", "设备元数据" }));

        // ───── v1.7.0：关机与网络（调研清单第 18、24 条） ─────
        const string desk = @"HKCU\Control Panel\Desktop";
        list.Add(Toggle("system.fast_shutdown", sy, "关机时不再卡在「仍要关闭」",
            "关机 / 重启时，没响应或不肯退出的程序 5 秒后自动结束，不再停在「这些应用阻止关机」的界面。注意：没保存的文档会丢失，请养成先保存再关机的习惯。注销后生效。",
            on: new[] { Str(desk, "AutoEndTasks", "1"), Str(desk, "WaitToKillAppTimeout", "5000"), Str(desk, "HungAppTimeout", "3000") },
            off: new[] { Del(desk, "AutoEndTasks", "0", RegKind.String), Del(desk, "WaitToKillAppTimeout", "20000", RegKind.String), Del(desk, "HungAppTimeout", "5000", RegKind.String) },
            effect: ApplyEffect.SignOut, glyph: Glyphs.PowerButton,
            keywords: new[] { "关机", "关机慢", "仍要关闭", "阻止关机", "AutoEndTasks", "重启慢" }));
        list.Add(Toggle("system.prefer_ipv4", sy, "网络优先使用 IPv4",
            "宽带的 IPv6 不稳定时（网页时快时慢、某些网站打不开），让系统优先走 IPv4，IPv6 仍保留可用。这是微软文档里的官方设置（DisabledComponents = 0x20）。需要重启。",
            on: new[] { Dword(@"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters", "DisabledComponents", 0x20) },
            off: new[] { Del(@"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters", "DisabledComponents", 0) },
            risk: RiskLevel.NeedRestart, effect: ApplyEffect.Reboot, glyph: Glyphs.Network,
            keywords: new[] { "IPv4", "IPv6", "网络慢", "网页打不开", "优先", "DisabledComponents" }));

        // ───── Edge 收敛（不卸载） ─────
        const string edge = @"HKLM\SOFTWARE\Policies\Microsoft\Edge";
        list.Add(Toggle("privacy.edge_quiet", pv, "Edge：关闭启动加速与后台运行",
            "关闭 Edge 的「启动加速」和「关闭后继续在后台运行」，开机更快、少占内存。设置后 Edge 会显示「由你的组织管理」，这是策略生效的正常提示。",
            on: new[] { Dword(edge, "StartupBoostEnabled", 0), Dword(edge, "BackgroundModeEnabled", 0) },
            off: new[] { Del(edge, "StartupBoostEnabled"), Del(edge, "BackgroundModeEnabled") },
            glyph: Glyphs.Globe, keywords: new[] { "Edge", "启动加速", "后台", "浏览器" }));
        list.Add(Toggle("privacy.edge_sidebar", pv, "Edge：隐藏侧边栏",
            "隐藏 Edge 右侧的边栏（Copilot、购物等按钮）。设置后 Edge 会显示「由你的组织管理」。",
            on: new[] { Dword(edge, "HubsSidebarEnabled", 0) },
            off: new[] { Del(edge, "HubsSidebarEnabled") },
            glyph: Glyphs.Globe, keywords: new[] { "Edge", "侧边栏", "Copilot" }));
        list.Add(Toggle("privacy.edge_no_shortcut", pv, "Edge 更新后不再创建桌面快捷方式",
            "Edge 每次大版本更新不再往桌面放快捷方式。",
            on: new[] { Dword(@"HKLM\SOFTWARE\Policies\Microsoft\EdgeUpdate", "CreateDesktopShortcutDefault", 0) },
            off: new[] { Del(@"HKLM\SOFTWARE\Policies\Microsoft\EdgeUpdate", "CreateDesktopShortcutDefault") },
            glyph: Glyphs.Globe, keywords: new[] { "Edge", "桌面快捷方式", "图标" }));
    }
}

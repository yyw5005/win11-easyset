using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

public sealed partial class AppxItem : ObservableObject
{
    public required string Name { get; init; }
    public required string FullName { get; init; }
    public string DisplayName { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    /// <summary>包安装目录（读取 AppxManifest.xml 里的 Logo 作为图标）。</summary>
    public string InstallLocation { get; init; } = "";
    private YiWeiPCToolbox.Core.IconSource? _iconSrc;
    public YiWeiPCToolbox.Core.IconSource IconSrc => _iconSrc ??= new YiWeiPCToolbox.Core.IconSource(AppxLocation: InstallLocation, Name: Title);
    /// <summary>系统关键包：界面上置灰，禁止勾选。</summary>
    public bool IsProtected { get; init; }
    public string ProtectReason { get; init; } = "";
    /// <summary>常见预装应用，卸载通常无副作用。</summary>
    public bool IsCommonBloat { get; init; }
    public string Note { get; init; } = "";

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _state = "";

    public bool CanSelect => !IsProtected;
    public string Title => string.IsNullOrEmpty(DisplayName) ? Name : DisplayName;
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "?";
}

/// <summary>预装应用（Appx / MSIX）列表与卸载。系统关键包被保护，不能被选中。</summary>
public static class AppxService
{
    /// <summary>系统关键组件：卸载会导致开始菜单、设置、商店、登录等功能损坏。</summary>
    private static readonly string[] CriticalPrefixes =
    {
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller",
        "Microsoft.VCLibs", "Microsoft.UI.Xaml", "Microsoft.NET.", "Microsoft.WindowsAppRuntime", "Microsoft.Services.Store",
        "Microsoft.SecHealthUI", "Microsoft.Windows.SecHealthUI", "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.Windows.StartMenuExperienceHost", "Microsoft.AAD.BrokerPlugin", "Microsoft.AccountsControl",
        "Microsoft.Windows.CloudExperienceHost", "Microsoft.Windows.Search", "windows.immersivecontrolpanel",
        "MicrosoftWindows.Client.", "Microsoft.Windows.ContentDeliveryManager", "Microsoft.LockApp", "Microsoft.Windows.OOBE",
        "Microsoft.LanguageExperiencePack", "Microsoft.Windows.AugLoop", "Microsoft.WebExperience", "Microsoft.Windows.Apprep",
        "Microsoft.Windows.AssignedAccessLockApp", "Microsoft.Windows.CapturePicker", "Microsoft.Windows.PeopleExperienceHost",
        "Microsoft.Windows.PinningConfirmationDialog", "Microsoft.Windows.XGpuEjectDialog", "Microsoft.CredDialogHost",
        "Microsoft.ECApp", "Microsoft.Win32WebViewHost", "Microsoft.WindowsAppSDK", "Microsoft.Windows.ParentalControls",
        "Microsoft.BioEnrollment", "Microsoft.Windows.NarratorQuickStart", "Microsoft.Windows.PrintQueueActionCenter",
        "Microsoft.AsyncTextService", "MicrosoftWindows.UndockedDevKit", "Microsoft.MicrosoftEdge", "NcsiUwpApp",
        "Windows.CBSPreview", "windows.", "1527c705-839a-4832-9118-54d4Bd6a0c89", "c5e2524a-ea46-4f67-841f-6a9465d9d515",
        "E2A4F912-2574-4A75-9BB0-0D023378592B", "F46D4000-FD22-4DB4-AC8E-4E1DDDE828FE",
    };

    /// <summary>常见预装应用的中文名与说明。</summary>
    private static readonly Dictionary<string, (string Name, string Note, bool Bloat)> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.BingNews"] = ("资讯", "Microsoft Start 新闻", true),
        ["Microsoft.BingWeather"] = ("天气", "MSN 天气", true),
        ["Microsoft.BingSearch"] = ("Bing 搜索", "Bing 搜索组件", true),
        ["Microsoft.GetHelp"] = ("获取帮助", "在线支持应用", true),
        ["Microsoft.Getstarted"] = ("使用技巧", "Windows 入门提示", true),
        ["Microsoft.MicrosoftOfficeHub"] = ("Microsoft 365 (Office)", "Office 订阅推广入口，不影响已安装的 Office", true),
        ["Microsoft.MicrosoftSolitaireCollection"] = ("纸牌合集", "游戏（含广告）", true),
        ["Microsoft.People"] = ("人脉", "联系人", true),
        ["Microsoft.PowerAutomateDesktop"] = ("Power Automate", "自动化流程工具", true),
        ["Microsoft.Todos"] = ("Microsoft To Do", "待办事项", false),
        ["Microsoft.WindowsAlarms"] = ("时钟", "闹钟、计时器与专注", false),
        ["Microsoft.WindowsFeedbackHub"] = ("反馈中心", "向微软提交反馈", true),
        ["Microsoft.WindowsMaps"] = ("地图", "离线地图", true),
        ["Microsoft.WindowsSoundRecorder"] = ("录音机", "", false),
        ["Microsoft.ZuneMusic"] = ("媒体播放器", "音乐 / 视频播放器", false),
        ["Microsoft.ZuneVideo"] = ("电影和电视", "", true),
        ["Microsoft.YourPhone"] = ("手机连接", "与 Android / iPhone 联动", false),
        ["Microsoft.GamingApp"] = ("Xbox", "Xbox / Game Pass 应用", false),
        ["Microsoft.XboxGamingOverlay"] = ("Xbox Game Bar", "卸载后按 Win+G 可能出现链接弹窗，可在隐私页消除", false),
        ["Microsoft.XboxGameOverlay"] = ("Xbox Game Bar 插件", "", false),
        ["Microsoft.XboxSpeechToTextOverlay"] = ("Xbox 语音转文字", "", true),
        ["Microsoft.XboxIdentityProvider"] = ("Xbox 身份提供程序", "部分商店游戏登录需要", false),
        ["Microsoft.Xbox.TCUI"] = ("Xbox TCUI", "Xbox 社交界面组件", false),
        ["Clipchamp.Clipchamp"] = ("Clipchamp", "视频编辑器", true),
        ["MicrosoftCorporationII.QuickAssist"] = ("快速助手", "远程协助", false),
        ["Microsoft.549981C3F5F10"] = ("Cortana", "已停止服务的语音助手", true),
        ["MicrosoftTeams"] = ("Teams（个人版）", "", true),
        ["MSTeams"] = ("Microsoft Teams", "", true),
        ["Microsoft.OutlookForWindows"] = ("Outlook（新）", "", false),
        ["microsoft.windowscommunicationsapps"] = ("邮件和日历", "已停止支持的旧版邮件应用", true),
        ["Microsoft.MicrosoftStickyNotes"] = ("便笺", "", false),
        ["Microsoft.WindowsCamera"] = ("相机", "", false),
        ["Microsoft.Windows.Photos"] = ("照片", "默认看图工具，卸载前请准备替代软件", false),
        ["Microsoft.Paint"] = ("画图", "", false),
        ["Microsoft.WindowsNotepad"] = ("记事本", "", false),
        ["Microsoft.WindowsCalculator"] = ("计算器", "", false),
        ["Microsoft.ScreenSketch"] = ("截图工具", "Win+Shift+S 截图依赖它", false),
        ["Microsoft.Windows.DevHome"] = ("Dev Home", "开发人员主页（已停止更新）", true),
        ["Microsoft.Copilot"] = ("Copilot", "", false),
        ["Microsoft.WindowsTerminal"] = ("Windows 终端", "", false),
        ["Microsoft.MicrosoftJournal"] = ("Journal 手写笔记", "", true),
        ["Microsoft.Whiteboard"] = ("Whiteboard 白板", "", true),
        ["Microsoft.SkypeApp"] = ("Skype", "已停止服务", true),
        ["Microsoft.Microsoft3DViewer"] = ("3D 查看器", "", true),
        ["Microsoft.MixedReality.Portal"] = ("混合现实门户", "", true),
        ["Microsoft.Wallet"] = ("钱包", "", true),
        ["Microsoft.WindowsCalculator.Preview"] = ("计算器（预览）", "", false),
        ["Microsoft.OneDriveSync"] = ("OneDrive 同步组件", "", false),
        ["MicrosoftWindows.CrossDevice"] = ("跨设备体验", "手机连接相关组件", false),
        ["Microsoft.Edge.GameAssist"] = ("Edge 游戏助手", "", true),
        ["Microsoft.HEIFImageExtension"] = ("HEIF 图像扩展", "照片应用打开 HEIC 需要", false),
        ["Microsoft.WebpImageExtension"] = ("WebP 图像扩展", "", false),
        ["Microsoft.VP9VideoExtensions"] = ("VP9 视频扩展", "", false),
        ["Microsoft.HEVCVideoExtension"] = ("HEVC 视频扩展", "", false),
        ["Microsoft.RawImageExtension"] = ("RAW 图像扩展", "", false),
        ["Microsoft.WebMediaExtensions"] = ("Web 媒体扩展", "", false),
        ["Microsoft.AV1VideoExtension"] = ("AV1 视频扩展", "", false),
        ["Microsoft.MPEG2VideoExtension"] = ("MPEG-2 视频扩展", "", false),
        ["Microsoft.ApplicationCompatibilityEnhancements"] = ("应用兼容性增强", "", false),
        ["Microsoft.StartExperiencesApp"] = ("开始菜单体验组件", "", false),
        ["Microsoft.Windows.Ai.Copilot.Provider"] = ("Copilot 组件", "", false),
    };

    private sealed class Dto
    {
        public string? Name { get; set; }
        public string? PackageFullName { get; set; }
        public string? Publisher { get; set; }
        public string? Version { get; set; }
        public string? InstallLocation { get; set; }
        public bool NonRemovable { get; set; }
        public int SignatureKind { get; set; }
        public bool IsFramework { get; set; }
    }

    public static async Task<List<AppxItem>> LoadAsync()
    {
        const string script = """
            $p = Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage } |
              ForEach-Object { [pscustomobject]@{ Name=$_.Name; PackageFullName=$_.PackageFullName; Publisher=$_.Publisher;
                Version=[string]$_.Version; InstallLocation=[string]$_.InstallLocation; NonRemovable=[bool]$_.NonRemovable; SignatureKind=[int]$_.SignatureKind; IsFramework=[bool]$_.IsFramework } }
            if ($p) { @($p) | ConvertTo-Json -Compress } else { '[]' }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 120_000);
        var json = r.StdOut.Trim();
        if (json.Length == 0) throw new FriendlyException("读取应用列表失败：" + ProcessRunner.Shorten(r.StdErr));
        if (json.StartsWith("{")) json = "[" + json + "]";
        var dtos = JsonSerializer.Deserialize<List<Dto>>(json) ?? new();
        return dtos.Where(d => !string.IsNullOrEmpty(d.Name) && !string.IsNullOrEmpty(d.PackageFullName))
            .GroupBy(d => d.PackageFullName)
            .Select(g => g.First())
            .Select(d =>
            {
                var name = d.Name!;
                Known.TryGetValue(name, out var k);
                var critical = CriticalPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                // SignatureKind: 0 None, 1 Developer, 2 Enterprise, 3 Store, 4 System
                var isSystem = d.SignatureKind == 4 && k.Name == null;
                var prot = d.NonRemovable || critical || isSystem || d.IsFramework;
                return new AppxItem
                {
                    Name = name,
                    FullName = d.PackageFullName!,
                    DisplayName = k.Name ?? "",
                    Note = k.Note ?? "",
                    IsCommonBloat = k.Bloat,
                    Publisher = PublisherName(d.Publisher),
                    Version = d.Version ?? "",
                    InstallLocation = d.InstallLocation ?? "",
                    IsProtected = prot,
                    ProtectReason = d.NonRemovable ? "系统标记为不可移除" : critical ? "系统关键组件" : isSystem ? "系统组件" : "",
                };
            })
            .OrderBy(a => a.IsProtected)
            .ThenByDescending(a => a.IsCommonBloat)
            .ThenBy(a => a.Title, StringComparer.CurrentCulture)
            .ToList();
    }

    private static string PublisherName(string? publisher)
    {
        if (string.IsNullOrEmpty(publisher)) return "";
        var cn = publisher.Split(',').Select(s => s.Trim()).FirstOrDefault(s => s.StartsWith("CN=", StringComparison.OrdinalIgnoreCase));
        return cn?[3..] ?? publisher;
    }

    /// <summary>卸载（当前用户）。removeProvisioned=true 时同时移除预配包，新建用户也不会再安装。</summary>
    public static async Task UninstallAsync(AppxItem item, bool removeProvisioned)
    {
        if (item.IsProtected) throw new FriendlyException($"「{item.Title}」是系统关键组件，已被保护。");
        var full = item.FullName.Replace("'", "''");
        var name = item.Name.Replace("'", "''");
        var script = $"try {{ Remove-AppxPackage -Package '{full}' -ErrorAction Stop; 'OK' }} catch {{ 'ERR:' + $_.Exception.Message }}";
        if (removeProvisioned)
        {
            script += $"; Get-AppxProvisionedPackage -Online | Where-Object {{ $_.DisplayName -eq '{name}' }} | " +
                      "ForEach-Object { try { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName -ErrorAction Stop | Out-Null } catch {} }";
        }
        var r = await ProcessRunner.PowerShellAsync(script, 300_000);
        var o = r.StdOut.Trim();
        if (o.Contains("ERR:")) throw new FriendlyException(o[(o.IndexOf("ERR:") + 4)..].Trim());
        Logger.Success($"已卸载应用：{item.Title}（{item.Name}）");
    }
}

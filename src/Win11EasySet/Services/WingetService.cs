using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Win11EasySet.Core;

namespace Win11EasySet.Services;

public sealed partial class SoftwareItem : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Category { get; init; }
    public string Description { get; init; } = "";

    [ObservableProperty] private bool? _installed;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _progress = "";
    [ObservableProperty] private bool _isSelected;

    public string Initial => Name[..1];
    public string StateText => Installed switch { true => "已安装", false => "未安装", _ => "检测中" };
    partial void OnInstalledChanged(bool? value) => OnPropertyChanged(nameof(StateText));
}

/// <summary>通过 Windows 包管理器（winget）安装 / 卸载常用软件。软件来自 winget 官方源，安装包由各软件官方提供。</summary>
public static class WingetService
{
    public static readonly IReadOnlyList<SoftwareItem> Catalog = new[]
    {
        new SoftwareItem { Id = "Tencent.WeChat", Name = "微信", Category = "社交通讯", Description = "腾讯即时通讯" },
        new SoftwareItem { Id = "Tencent.QQ.NT", Name = "QQ", Category = "社交通讯", Description = "QQ NT 新版" },
        new SoftwareItem { Id = "Alibaba.DingTalk", Name = "钉钉", Category = "社交通讯", Description = "办公协同" },
        new SoftwareItem { Id = "Tencent.TencentMeeting", Name = "腾讯会议", Category = "社交通讯", Description = "视频会议" },
        new SoftwareItem { Id = "Telegram.TelegramDesktop", Name = "Telegram", Category = "社交通讯", Description = "跨平台即时通讯" },
        new SoftwareItem { Id = "Google.Chrome", Name = "Google Chrome", Category = "浏览器", Description = "谷歌浏览器" },
        new SoftwareItem { Id = "Microsoft.Edge", Name = "Microsoft Edge", Category = "浏览器", Description = "系统自带浏览器（修复 / 重装）" },
        new SoftwareItem { Id = "Mozilla.Firefox", Name = "Firefox", Category = "浏览器", Description = "火狐浏览器" },
        new SoftwareItem { Id = "7zip.7zip", Name = "7-Zip", Category = "实用工具", Description = "开源压缩软件" },
        new SoftwareItem { Id = "Bandisoft.Bandizip", Name = "Bandizip", Category = "实用工具", Description = "压缩 / 解压" },
        new SoftwareItem { Id = "voidtools.Everything", Name = "Everything", Category = "实用工具", Description = "秒搜本地文件" },
        new SoftwareItem { Id = "Microsoft.PowerToys", Name = "PowerToys", Category = "实用工具", Description = "微软官方效率工具集" },
        new SoftwareItem { Id = "ShareX.ShareX", Name = "ShareX", Category = "实用工具", Description = "截图 / 录屏" },
        new SoftwareItem { Id = "Baidu.BaiduNetdisk", Name = "百度网盘", Category = "实用工具", Description = "云存储" },
        new SoftwareItem { Id = "Alibaba.Quark", Name = "夸克", Category = "实用工具", Description = "夸克浏览器 / 网盘" },
        new SoftwareItem { Id = "Daum.PotPlayer", Name = "PotPlayer", Category = "影音娱乐", Description = "全能视频播放器" },
        new SoftwareItem { Id = "VideoLAN.VLC", Name = "VLC", Category = "影音娱乐", Description = "开源媒体播放器" },
        new SoftwareItem { Id = "NetEase.CloudMusic", Name = "网易云音乐", Category = "影音娱乐", Description = "音乐播放器" },
        new SoftwareItem { Id = "Valve.Steam", Name = "Steam", Category = "影音娱乐", Description = "游戏平台" },
        new SoftwareItem { Id = "Kingsoft.WPSOffice.CN", Name = "WPS Office", Category = "办公", Description = "金山办公套件" },
        new SoftwareItem { Id = "Notepad++.Notepad++", Name = "Notepad++", Category = "开发", Description = "文本 / 代码编辑器" },
        new SoftwareItem { Id = "Microsoft.VisualStudioCode", Name = "VS Code", Category = "开发", Description = "代码编辑器" },
        new SoftwareItem { Id = "Git.Git", Name = "Git", Category = "开发", Description = "版本控制" },
        new SoftwareItem { Id = "Python.Python.3.12", Name = "Python 3.12", Category = "开发", Description = "Python 运行环境" },
        new SoftwareItem { Id = "Microsoft.WindowsTerminal", Name = "Windows 终端", Category = "开发", Description = "现代命令行终端" },
        new SoftwareItem { Id = "Microsoft.VCRedist.2015+.x64", Name = "VC++ 运行库 (x64)", Category = "系统必备", Description = "多数软件和游戏需要" },
        new SoftwareItem { Id = "Microsoft.DotNet.DesktopRuntime.8", Name = ".NET 8 桌面运行时", Category = "系统必备", Description = "运行 .NET 桌面程序" },
    };

    private static string? _wingetPath;

    public static string? FindWinget()
    {
        if (_wingetPath != null) return _wingetPath;
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"),
        };
        foreach (var c in candidates)
            if (File.Exists(c)) return _wingetPath = c;
        // 在 PATH 中查找
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "winget.exe");
                if (File.Exists(p)) return _wingetPath = p;
            }
            catch { }
        }
        return null;
    }

    public static bool IsAvailable => FindWinget() != null;

    /// <summary>用 winget export 一次性取得已安装（且能在 winget 源中匹配到）的软件 ID。</summary>
    public static async Task<HashSet<string>> GetInstalledIdsAsync()
    {
        var winget = FindWinget() ?? throw new FriendlyException("未找到 winget。");
        var tmp = Path.Combine(Path.GetTempPath(), $"w11es_winget_{Guid.NewGuid():N}.json");
        try
        {
            await ProcessRunner.RunAsync(winget,
                $"export -o \"{tmp}\" --accept-source-agreements --disable-interactivity --source winget", 180_000);
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(tmp)) return set;
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(tmp));
            if (doc.RootElement.TryGetProperty("Sources", out var sources))
            {
                foreach (var s in sources.EnumerateArray())
                {
                    if (!s.TryGetProperty("Packages", out var pkgs)) continue;
                    foreach (var p in pkgs.EnumerateArray())
                        if (p.TryGetProperty("PackageIdentifier", out var id)) set.Add(id.GetString() ?? "");
                }
            }
            return set;
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    public static async Task InstallAsync(SoftwareItem item, Action<string> progress) =>
        await RunAsync(item, $"install --id {item.Id} -e --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", "安装", progress);

    public static async Task UninstallAsync(SoftwareItem item, Action<string> progress) =>
        await RunAsync(item, $"uninstall --id {item.Id} -e --silent --accept-source-agreements --disable-interactivity", "卸载", progress);

    private static async Task RunAsync(SoftwareItem item, string args, string verb, Action<string> progress)
    {
        var winget = FindWinget() ?? throw new FriendlyException("未找到 winget，请先安装「应用安装程序」。");
        Logger.Info($"winget {verb}：{item.Name}（{item.Id}）");
        var r = await ProcessRunner.RunAsync(winget, args, 1_800_000, new System.Text.UTF8Encoding(false), line =>
        {
            var l = line.Trim();
            // 过滤进度条字符，保留有意义的文字
            if (l.Length > 0 && l.Any(char.IsLetterOrDigit) && !l.All(c => "█▒-\\|/ ".Contains(c))) progress(l.Length > 80 ? l[..80] : l);
        });
        // 0x8A15002B = 已安装且无可用升级，视为成功
        if (r.ExitCode != 0 && r.ExitCode != unchecked((int)0x8A15002B))
        {
            var hint = r.ExitCode == unchecked((int)0x8A150014) ? "在 winget 源中找不到该软件" : $"退出码 0x{r.ExitCode:X8}";
            throw new FriendlyException($"{verb}「{item.Name}」失败：{hint}");
        }
        Logger.Success($"winget {verb}完成：{item.Name}");
    }

    public static void OpenAppInstallerInStore() => ProcessRunner.ShellOpen("ms-windows-store://pdp/?ProductId=9NBLGGH4NNS1");
}

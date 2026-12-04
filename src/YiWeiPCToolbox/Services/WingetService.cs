using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

public sealed partial class SoftwareItem : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Category { get; init; }
    public string Description { get; init; } = "";
    /// <summary>是否开源（false 表示「免费非开源」或商业软件，界面上如实标注）。</summary>
    public bool IsOpenSource { get; init; }
    public string Homepage { get; init; } = "";

    [ObservableProperty] private bool? _installed;
    [ObservableProperty] private string _availableVersion = "";
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _progress = "";
    [ObservableProperty] private bool _isSelected;

    public string Initial => Name[..1];
    public string StateText => Installed switch
    {
        true when AvailableVersion.Length > 0 => $"可更新到 {AvailableVersion}",
        true => "已安装",
        false => "未安装",
        _ => "未检测",
    };
    public string LicenseText => IsOpenSource ? "开源" : "免费非开源 / 商业";
    public bool HasUpdate => Installed == true && AvailableVersion.Length > 0;
    partial void OnInstalledChanged(bool? value) { OnPropertyChanged(nameof(StateText)); OnPropertyChanged(nameof(HasUpdate)); }
    partial void OnAvailableVersionChanged(string value) { OnPropertyChanged(nameof(StateText)); OnPropertyChanged(nameof(HasUpdate)); }
}

/// <summary>通过 Windows 包管理器（winget）安装 / 卸载常用软件。软件来自 winget 官方源，安装包由各软件官方提供。</summary>
public static class WingetService
{
    public static readonly IReadOnlyList<SoftwareItem> Catalog = new[]
    {
        new SoftwareItem { Id = "Mozilla.Firefox", Name = "Firefox 火狐浏览器", Category = "浏览器", Description = "注重隐私的开源浏览器", IsOpenSource = true, Homepage = "https://www.mozilla.org/firefox/" },
        new SoftwareItem { Id = "Brave.Brave", Name = "Brave 浏览器", Category = "浏览器", Description = "自带广告拦截的开源浏览器", IsOpenSource = true, Homepage = "https://brave.com" },
        new SoftwareItem { Id = "Alex313031.Thorium", Name = "Thorium 浏览器", Category = "浏览器", Description = "性能优化的 Chromium 分支", IsOpenSource = true, Homepage = "https://thorium.rocks" },
        new SoftwareItem { Id = "Hibbiki.Chromium", Name = "Chromium", Category = "浏览器", Description = "谷歌浏览器的开源基础版本", IsOpenSource = true, Homepage = "https://www.chromium.org" },
        new SoftwareItem { Id = "LibreWolf.LibreWolf", Name = "LibreWolf", Category = "浏览器", Description = "强化隐私的 Firefox 分支", IsOpenSource = true, Homepage = "https://librewolf.net" },
        new SoftwareItem { Id = "Google.Chrome", Name = "Google Chrome", Category = "浏览器", Description = "谷歌浏览器", IsOpenSource = false, Homepage = "https://www.google.com/chrome/" },
        new SoftwareItem { Id = "Microsoft.Edge", Name = "Microsoft Edge", Category = "浏览器", Description = "系统自带浏览器（修复 / 重装）", IsOpenSource = false, Homepage = "https://www.microsoft.com/edge" },
        new SoftwareItem { Id = "7zip.7zip", Name = "7-Zip", Category = "压缩解压", Description = "高压缩率的开源压缩工具", IsOpenSource = true, Homepage = "https://www.7-zip.org" },
        new SoftwareItem { Id = "M2Team.NanaZip", Name = "NanaZip", Category = "压缩解压", Description = "适配 Windows 11 右键菜单的 7-Zip 分支", IsOpenSource = true, Homepage = "https://github.com/M2Team/NanaZip" },
        new SoftwareItem { Id = "Giorgiotani.Peazip", Name = "PeaZip", Category = "压缩解压", Description = "支持 200 多种格式的开源压缩工具", IsOpenSource = true, Homepage = "https://peazip.github.io" },
        new SoftwareItem { Id = "Bandisoft.Bandizip", Name = "Bandizip", Category = "压缩解压", Description = "压缩 / 解压（免费版含广告）", IsOpenSource = false, Homepage = "https://www.bandisoft.com/bandizip/" },
        new SoftwareItem { Id = "TheDocumentFoundation.LibreOffice", Name = "LibreOffice", Category = "办公", Description = "开源办公套件（文档 / 表格 / 演示）", IsOpenSource = true, Homepage = "https://www.libreoffice.org" },
        new SoftwareItem { Id = "ONLYOFFICE.DesktopEditors", Name = "ONLYOFFICE 桌面编辑器", Category = "办公", Description = "兼容微软格式的开源办公套件", IsOpenSource = true, Homepage = "https://www.onlyoffice.com" },
        new SoftwareItem { Id = "Joplin.Joplin", Name = "Joplin", Category = "办公", Description = "开源笔记与待办，支持同步", IsOpenSource = true, Homepage = "https://joplinapp.org" },
        new SoftwareItem { Id = "Logseq.Logseq", Name = "Logseq", Category = "办公", Description = "开源大纲笔记 / 知识库", IsOpenSource = true, Homepage = "https://logseq.com" },
        new SoftwareItem { Id = "Zettlr.Zettlr", Name = "Zettlr", Category = "办公", Description = "开源 Markdown 写作工具", IsOpenSource = true, Homepage = "https://www.zettlr.com" },
        new SoftwareItem { Id = "SumatraPDF.SumatraPDF", Name = "SumatraPDF", Category = "办公", Description = "轻量开源 PDF / 电子书阅读器", IsOpenSource = true, Homepage = "https://www.sumatrapdfreader.org" },
        new SoftwareItem { Id = "Xournal++.Xournal++", Name = "Xournal++", Category = "办公", Description = "开源手写笔记与 PDF 批注", IsOpenSource = true, Homepage = "https://xournalpp.github.io" },
        new SoftwareItem { Id = "calibre.calibre", Name = "calibre", Category = "办公", Description = "开源电子书管理与转换", IsOpenSource = true, Homepage = "https://calibre-ebook.com" },
        new SoftwareItem { Id = "Anki.Anki", Name = "Anki", Category = "办公", Description = "开源记忆卡片", IsOpenSource = true, Homepage = "https://apps.ankiweb.net" },
        new SoftwareItem { Id = "DigitalScholar.Zotero", Name = "Zotero", Category = "办公", Description = "开源文献管理", IsOpenSource = true, Homepage = "https://www.zotero.org" },
        new SoftwareItem { Id = "Obsidian.Obsidian", Name = "Obsidian", Category = "办公", Description = "本地 Markdown 知识库（免费，非开源）", IsOpenSource = false, Homepage = "https://obsidian.md" },
        new SoftwareItem { Id = "Kingsoft.WPSOffice.CN", Name = "WPS Office", Category = "办公", Description = "金山办公套件", IsOpenSource = false, Homepage = "https://www.wps.cn" },
        new SoftwareItem { Id = "VideoLAN.VLC", Name = "VLC 媒体播放器", Category = "影音", Description = "几乎能播放所有格式的开源播放器", IsOpenSource = true, Homepage = "https://www.videolan.org" },
        new SoftwareItem { Id = "mpv.net", Name = "mpv.net", Category = "影音", Description = "基于 mpv 的开源播放器", IsOpenSource = true, Homepage = "https://github.com/mpvnet-player/mpv.net" },
        new SoftwareItem { Id = "clsid2.mpc-hc", Name = "MPC-HC", Category = "影音", Description = "经典轻量开源播放器", IsOpenSource = true, Homepage = "https://github.com/clsid2/mpc-hc" },
        new SoftwareItem { Id = "OBSProject.OBSStudio", Name = "OBS Studio", Category = "影音", Description = "开源录屏与直播软件", IsOpenSource = true, Homepage = "https://obsproject.com" },
        new SoftwareItem { Id = "HandBrake.HandBrake", Name = "HandBrake", Category = "影音", Description = "开源视频转码工具", IsOpenSource = true, Homepage = "https://handbrake.fr" },
        new SoftwareItem { Id = "Audacity.Audacity", Name = "Audacity", Category = "影音", Description = "开源音频录制与编辑", IsOpenSource = true, Homepage = "https://www.audacityteam.org" },
        new SoftwareItem { Id = "KDE.Kdenlive", Name = "Kdenlive", Category = "影音", Description = "开源视频剪辑", IsOpenSource = true, Homepage = "https://kdenlive.org" },
        new SoftwareItem { Id = "Meltytech.Shotcut", Name = "Shotcut", Category = "影音", Description = "开源视频剪辑", IsOpenSource = true, Homepage = "https://shotcut.org" },
        new SoftwareItem { Id = "ShareX.ShareX", Name = "ShareX", Category = "影音", Description = "开源截图 / 录屏 / 上传工具", IsOpenSource = true, Homepage = "https://getsharex.com" },
        new SoftwareItem { Id = "NickeManarin.ScreenToGif", Name = "ScreenToGif", Category = "影音", Description = "开源录屏转 GIF", IsOpenSource = true, Homepage = "https://www.screentogif.com" },
        new SoftwareItem { Id = "MusicBrainz.Picard", Name = "MusicBrainz Picard", Category = "影音", Description = "开源音乐标签整理", IsOpenSource = true, Homepage = "https://picard.musicbrainz.org" },
        new SoftwareItem { Id = "BlenderFoundation.Blender", Name = "Blender", Category = "影音", Description = "开源 3D 建模与动画", IsOpenSource = true, Homepage = "https://www.blender.org" },
        new SoftwareItem { Id = "Gyan.FFmpeg", Name = "FFmpeg", Category = "影音", Description = "开源音视频处理命令行工具", IsOpenSource = true, Homepage = "https://ffmpeg.org" },
        new SoftwareItem { Id = "Daum.PotPlayer", Name = "PotPlayer", Category = "影音", Description = "全能视频播放器（免费，非开源）", IsOpenSource = false, Homepage = "https://potplayer.daum.net" },
        new SoftwareItem { Id = "NetEase.CloudMusic", Name = "网易云音乐", Category = "影音", Description = "音乐播放器", IsOpenSource = false, Homepage = "https://music.163.com" },
        new SoftwareItem { Id = "GIMP.GIMP", Name = "GIMP", Category = "图像", Description = "开源图像编辑（类似 Photoshop）", IsOpenSource = true, Homepage = "https://www.gimp.org" },
        new SoftwareItem { Id = "Inkscape.Inkscape", Name = "Inkscape", Category = "图像", Description = "开源矢量绘图", IsOpenSource = true, Homepage = "https://inkscape.org" },
        new SoftwareItem { Id = "KDE.Krita", Name = "Krita", Category = "图像", Description = "开源数字绘画", IsOpenSource = true, Homepage = "https://krita.org" },
        new SoftwareItem { Id = "DuongDieuPhap.ImageGlass", Name = "ImageGlass", Category = "图像", Description = "轻量开源看图软件", IsOpenSource = true, Homepage = "https://imageglass.org" },
        new SoftwareItem { Id = "Greenshot.Greenshot", Name = "Greenshot", Category = "图像", Description = "开源截图与标注", IsOpenSource = true, Homepage = "https://getgreenshot.org" },
        new SoftwareItem { Id = "darktable.darktable", Name = "darktable", Category = "图像", Description = "开源 RAW 照片处理", IsOpenSource = true, Homepage = "https://www.darktable.org" },
        new SoftwareItem { Id = "Upscayl.Upscayl", Name = "Upscayl", Category = "图像", Description = "开源 AI 图片放大", IsOpenSource = true, Homepage = "https://upscayl.org" },
        new SoftwareItem { Id = "Flameshot.Flameshot", Name = "Flameshot", Category = "图像", Description = "开源截图工具", IsOpenSource = true, Homepage = "https://flameshot.org" },
        new SoftwareItem { Id = "Microsoft.VisualStudioCode", Name = "VS Code", Category = "开发", Description = "代码编辑器（源码开源，官方安装包为微软许可、含遥测）", IsOpenSource = false, Homepage = "https://code.visualstudio.com" },
        new SoftwareItem { Id = "VSCodium.VSCodium", Name = "VSCodium", Category = "开发", Description = "无遥测的 VS Code 开源构建", IsOpenSource = true, Homepage = "https://vscodium.com" },
        new SoftwareItem { Id = "Git.Git", Name = "Git", Category = "开发", Description = "分布式版本控制", IsOpenSource = true, Homepage = "https://git-scm.com" },
        new SoftwareItem { Id = "Notepad++.Notepad++", Name = "Notepad++", Category = "开发", Description = "开源文本 / 代码编辑器", IsOpenSource = true, Homepage = "https://notepad-plus-plus.org" },
        new SoftwareItem { Id = "Python.Python.3.13", Name = "Python 3.13", Category = "开发", Description = "Python 运行环境", IsOpenSource = true, Homepage = "https://www.python.org" },
        new SoftwareItem { Id = "OpenJS.NodeJS.LTS", Name = "Node.js 长期支持版", Category = "开发", Description = "JavaScript 运行环境", IsOpenSource = true, Homepage = "https://nodejs.org" },
        new SoftwareItem { Id = "Microsoft.PowerToys", Name = "PowerToys", Category = "开发", Description = "微软开源效率工具集", IsOpenSource = true, Homepage = "https://github.com/microsoft/PowerToys" },
        new SoftwareItem { Id = "Microsoft.WindowsTerminal", Name = "Windows 终端", Category = "开发", Description = "微软开源现代命令行终端", IsOpenSource = true, Homepage = "https://github.com/microsoft/terminal" },
        new SoftwareItem { Id = "Microsoft.PowerShell", Name = "PowerShell 7", Category = "开发", Description = "跨平台开源命令行", IsOpenSource = true, Homepage = "https://github.com/PowerShell/PowerShell" },
        new SoftwareItem { Id = "WinMerge.WinMerge", Name = "WinMerge", Category = "开发", Description = "开源文件 / 文件夹对比", IsOpenSource = true, Homepage = "https://winmerge.org" },
        new SoftwareItem { Id = "HeidiSQL.HeidiSQL", Name = "HeidiSQL", Category = "开发", Description = "开源数据库管理（MySQL / SQL Server 等）", IsOpenSource = true, Homepage = "https://www.heidisql.com" },
        new SoftwareItem { Id = "DBeaver.DBeaver.Community", Name = "DBeaver 社区版", Category = "开发", Description = "开源通用数据库工具", IsOpenSource = true, Homepage = "https://dbeaver.io" },
        new SoftwareItem { Id = "GitHub.GitHubDesktop", Name = "GitHub Desktop", Category = "开发", Description = "GitHub 官方开源图形化 Git", IsOpenSource = true, Homepage = "https://desktop.github.com" },
        new SoftwareItem { Id = "Neovim.Neovim", Name = "Neovim", Category = "开发", Description = "开源 Vim 增强版编辑器", IsOpenSource = true, Homepage = "https://neovim.io" },
        new SoftwareItem { Id = "vim.vim", Name = "Vim", Category = "开发", Description = "经典开源文本编辑器", IsOpenSource = true, Homepage = "https://www.vim.org" },
        new SoftwareItem { Id = "WinSCP.WinSCP", Name = "WinSCP", Category = "开发", Description = "开源 SFTP / FTP 客户端", IsOpenSource = true, Homepage = "https://winscp.net" },
        new SoftwareItem { Id = "PuTTY.PuTTY", Name = "PuTTY", Category = "开发", Description = "开源 SSH 客户端", IsOpenSource = true, Homepage = "https://www.chiark.greenend.org.uk/~sgtatham/putty/" },
        new SoftwareItem { Id = "TortoiseGit.TortoiseGit", Name = "TortoiseGit", Category = "开发", Description = "开源资源管理器集成 Git 客户端", IsOpenSource = true, Homepage = "https://tortoisegit.org" },
        new SoftwareItem { Id = "WiresharkFoundation.Wireshark", Name = "Wireshark", Category = "开发", Description = "开源网络抓包分析", IsOpenSource = true, Homepage = "https://www.wireshark.org" },
        new SoftwareItem { Id = "Bruno.Bruno", Name = "Bruno", Category = "开发", Description = "开源接口调试工具", IsOpenSource = true, Homepage = "https://www.usebruno.com" },
        new SoftwareItem { Id = "Microsoft.DotNet.SDK.8", Name = ".NET 8 SDK", Category = "开发", Description = "微软开源 .NET 开发包", IsOpenSource = true, Homepage = "https://dotnet.microsoft.com" },
        new SoftwareItem { Id = "EclipseAdoptium.Temurin.21.JDK", Name = "Java 21（Temurin）", Category = "开发", Description = "开源 OpenJDK 发行版", IsOpenSource = true, Homepage = "https://adoptium.net" },
        new SoftwareItem { Id = "Docker.DockerDesktop", Name = "Docker Desktop", Category = "开发", Description = "容器开发环境（个人免费，非开源）", IsOpenSource = false, Homepage = "https://www.docker.com" },
        new SoftwareItem { Id = "Postman.Postman", Name = "Postman", Category = "开发", Description = "接口调试工具（非开源）", IsOpenSource = false, Homepage = "https://www.postman.com" },
        new SoftwareItem { Id = "JetBrains.Toolbox", Name = "JetBrains Toolbox", Category = "开发", Description = "JetBrains IDE 管理器（非开源）", IsOpenSource = false, Homepage = "https://www.jetbrains.com/toolbox-app/" },
        new SoftwareItem { Id = "BleachBit.BleachBit", Name = "BleachBit", Category = "系统工具", Description = "开源磁盘清理与隐私清除", IsOpenSource = true, Homepage = "https://www.bleachbit.org" },
        new SoftwareItem { Id = "CrystalDewWorld.CrystalDiskInfo", Name = "CrystalDiskInfo", Category = "系统工具", Description = "开源硬盘健康检测", IsOpenSource = true, Homepage = "https://crystalmark.info" },
        new SoftwareItem { Id = "CrystalDewWorld.CrystalDiskMark", Name = "CrystalDiskMark", Category = "系统工具", Description = "开源硬盘测速", IsOpenSource = true, Homepage = "https://crystalmark.info" },
        new SoftwareItem { Id = "Rufus.Rufus", Name = "Rufus", Category = "系统工具", Description = "开源 U 盘启动盘制作", IsOpenSource = true, Homepage = "https://rufus.ie" },
        new SoftwareItem { Id = "Ventoy.Ventoy", Name = "Ventoy", Category = "系统工具", Description = "开源多系统启动 U 盘", IsOpenSource = true, Homepage = "https://www.ventoy.net" },
        new SoftwareItem { Id = "LocalSend.LocalSend", Name = "LocalSend", Category = "系统工具", Description = "开源局域网文件互传", IsOpenSource = true, Homepage = "https://localsend.org" },
        new SoftwareItem { Id = "Flow-Launcher.Flow-Launcher", Name = "Flow Launcher", Category = "系统工具", Description = "开源快速启动器", IsOpenSource = true, Homepage = "https://www.flowlauncher.com" },
        new SoftwareItem { Id = "CharlesMilette.TranslucentTB", Name = "TranslucentTB", Category = "系统工具", Description = "开源任务栏透明工具", IsOpenSource = true, Homepage = "https://github.com/TranslucentTB/TranslucentTB" },
        new SoftwareItem { Id = "xanderfrangos.twinkletray", Name = "Twinkle Tray", Category = "系统工具", Description = "开源多显示器亮度调节", IsOpenSource = true, Homepage = "https://twinkletray.com" },
        new SoftwareItem { Id = "File-New-Project.EarTrumpet", Name = "EarTrumpet", Category = "系统工具", Description = "开源按应用调节音量", IsOpenSource = true, Homepage = "https://eartrumpet.app" },
        new SoftwareItem { Id = "FilesCommunity.Files", Name = "Files 文件管理器", Category = "系统工具", Description = "开源现代文件管理器", IsOpenSource = true, Homepage = "https://files.community" },
        new SoftwareItem { Id = "QL-Win.QuickLook", Name = "QuickLook", Category = "系统工具", Description = "开源空格键快速预览", IsOpenSource = true, Homepage = "https://github.com/QL-Win/QuickLook" },
        new SoftwareItem { Id = "AutoHotkey.AutoHotkey", Name = "AutoHotkey", Category = "系统工具", Description = "开源键盘鼠标自动化脚本", IsOpenSource = true, Homepage = "https://www.autohotkey.com" },
        new SoftwareItem { Id = "KeePassXCTeam.KeePassXC", Name = "KeePassXC", Category = "系统工具", Description = "开源本地密码管理器", IsOpenSource = true, Homepage = "https://keepassxc.org" },
        new SoftwareItem { Id = "Bitwarden.Bitwarden", Name = "Bitwarden", Category = "系统工具", Description = "开源云端密码管理器", IsOpenSource = true, Homepage = "https://bitwarden.com" },
        new SoftwareItem { Id = "qBittorrent.qBittorrent", Name = "qBittorrent", Category = "系统工具", Description = "开源 BT 下载", IsOpenSource = true, Homepage = "https://www.qbittorrent.org" },
        new SoftwareItem { Id = "agalwood.Motrix", Name = "Motrix", Category = "系统工具", Description = "开源全能下载器", IsOpenSource = true, Homepage = "https://motrix.app" },
        new SoftwareItem { Id = "Syncthing.Syncthing", Name = "Syncthing", Category = "系统工具", Description = "开源多设备文件同步", IsOpenSource = true, Homepage = "https://syncthing.net" },
        new SoftwareItem { Id = "WireGuard.WireGuard", Name = "WireGuard", Category = "系统工具", Description = "开源 VPN 客户端", IsOpenSource = true, Homepage = "https://www.wireguard.com" },
        new SoftwareItem { Id = "Rclone.Rclone", Name = "Rclone", Category = "系统工具", Description = "开源网盘挂载与同步命令行", IsOpenSource = true, Homepage = "https://rclone.org" },
        new SoftwareItem { Id = "WinDirStat.WinDirStat", Name = "WinDirStat", Category = "系统工具", Description = "开源磁盘占用可视化", IsOpenSource = true, Homepage = "https://windirstat.net" },
        new SoftwareItem { Id = "Klocman.BulkCrapUninstaller", Name = "BCUninstaller", Category = "系统工具", Description = "开源批量卸载工具", IsOpenSource = true, Homepage = "https://www.bcuninstaller.com" },
        new SoftwareItem { Id = "namazso.OpenHashTab", Name = "OpenHashTab", Category = "系统工具", Description = "开源文件哈希校验（右键属性页）", IsOpenSource = true, Homepage = "https://github.com/namazso/OpenHashTab" },
        new SoftwareItem { Id = "LibreHardwareMonitor.LibreHardwareMonitor", Name = "Libre Hardware Monitor", Category = "系统工具", Description = "开源硬件温度监控", IsOpenSource = true, Homepage = "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor" },
        new SoftwareItem { Id = "Stellarium.Stellarium", Name = "Stellarium", Category = "系统工具", Description = "开源天文馆软件", IsOpenSource = true, Homepage = "https://stellarium.org" },
        new SoftwareItem { Id = "Ditto.Ditto", Name = "Ditto", Category = "系统工具", Description = "开源剪贴板历史", IsOpenSource = true, Homepage = "https://ditto-cp.sourceforge.io" },
        new SoftwareItem { Id = "Kopia.KopiaUI", Name = "Kopia", Category = "系统工具", Description = "开源加密备份工具", IsOpenSource = true, Homepage = "https://kopia.io" },
        new SoftwareItem { Id = "IDRIX.VeraCrypt", Name = "VeraCrypt", Category = "系统工具", Description = "开源磁盘加密", IsOpenSource = true, Homepage = "https://www.veracrypt.fr" },
        new SoftwareItem { Id = "LGUG2Z.komorebi", Name = "komorebi", Category = "系统工具", Description = "开源平铺窗口管理器", IsOpenSource = true, Homepage = "https://github.com/LGUG2Z/komorebi" },
        new SoftwareItem { Id = "Nilesoft.Shell", Name = "Nilesoft Shell", Category = "系统工具", Description = "开源右键菜单美化", IsOpenSource = true, Homepage = "https://nilesoft.org" },
        new SoftwareItem { Id = "voidtools.Everything", Name = "Everything", Category = "系统工具", Description = "秒搜本地文件（免费，非开源）", IsOpenSource = false, Homepage = "https://www.voidtools.com" },
        new SoftwareItem { Id = "AntibodySoftware.WizTree", Name = "WizTree", Category = "系统工具", Description = "极速磁盘空间分析（免费，非开源）", IsOpenSource = false, Homepage = "https://diskanalyzer.com" },
        new SoftwareItem { Id = "liule.Snipaste", Name = "Snipaste", Category = "系统工具", Description = "截图与贴图（免费，非开源）", IsOpenSource = false, Homepage = "https://www.snipaste.com" },
        new SoftwareItem { Id = "Microsoft.Sysinternals.ProcessExplorer", Name = "Process Explorer", Category = "系统工具", Description = "微软增强版任务管理器（免费，非开源）", IsOpenSource = false, Homepage = "https://learn.microsoft.com/sysinternals/" },
        new SoftwareItem { Id = "Telegram.TelegramDesktop", Name = "Telegram", Category = "社交通讯", Description = "开源客户端的即时通讯", IsOpenSource = true, Homepage = "https://desktop.telegram.org" },
        new SoftwareItem { Id = "OpenWhisperSystems.Signal", Name = "Signal", Category = "社交通讯", Description = "开源端到端加密通讯", IsOpenSource = true, Homepage = "https://signal.org" },
        new SoftwareItem { Id = "Element.Element", Name = "Element", Category = "社交通讯", Description = "开源 Matrix 协议通讯", IsOpenSource = true, Homepage = "https://element.io" },
        new SoftwareItem { Id = "Mozilla.Thunderbird", Name = "Thunderbird", Category = "社交通讯", Description = "开源邮件客户端", IsOpenSource = true, Homepage = "https://www.thunderbird.net" },
        new SoftwareItem { Id = "Tencent.WeChat", Name = "微信", Category = "社交通讯", Description = "腾讯即时通讯", IsOpenSource = false, Homepage = "https://weixin.qq.com" },
        new SoftwareItem { Id = "Tencent.QQ.NT", Name = "QQ", Category = "社交通讯", Description = "QQ NT 新版", IsOpenSource = false, Homepage = "https://im.qq.com" },
        new SoftwareItem { Id = "Alibaba.DingTalk.Mainland", Name = "钉钉", Category = "社交通讯", Description = "办公协同", IsOpenSource = false, Homepage = "https://www.dingtalk.com" },
        new SoftwareItem { Id = "Tencent.TencentMeeting", Name = "腾讯会议", Category = "社交通讯", Description = "视频会议", IsOpenSource = false, Homepage = "https://meeting.tencent.com" },
        new SoftwareItem { Id = "Baidu.BaiduNetdisk", Name = "百度网盘", Category = "网盘下载", Description = "云存储", IsOpenSource = false, Homepage = "https://pan.baidu.com" },
        new SoftwareItem { Id = "HeroicGamesLauncher.HeroicGamesLauncher", Name = "Heroic 游戏启动器", Category = "游戏", Description = "开源 Epic / GOG 启动器", IsOpenSource = true, Homepage = "https://heroicgameslauncher.com" },
        new SoftwareItem { Id = "Playnite.Playnite", Name = "Playnite", Category = "游戏", Description = "开源游戏库管理", IsOpenSource = true, Homepage = "https://playnite.link" },
        new SoftwareItem { Id = "MoonlightGameStreamingProject.Moonlight", Name = "Moonlight", Category = "游戏", Description = "开源串流客户端", IsOpenSource = true, Homepage = "https://moonlight-stream.org" },
        new SoftwareItem { Id = "LizardByte.Sunshine", Name = "Sunshine", Category = "游戏", Description = "开源串流主机端", IsOpenSource = true, Homepage = "https://app.lizardbyte.dev" },
        new SoftwareItem { Id = "Valve.Steam", Name = "Steam", Category = "游戏", Description = "游戏平台", IsOpenSource = false, Homepage = "https://store.steampowered.com" },
        new SoftwareItem { Id = "Microsoft.DotNet.DesktopRuntime.8", Name = ".NET 8 桌面运行时", Category = "系统必备", Description = "运行 .NET 桌面程序", IsOpenSource = true, Homepage = "https://dotnet.microsoft.com" },
        new SoftwareItem { Id = "Microsoft.VCRedist.2015+.x64", Name = "VC++ 运行库（x64）", Category = "系统必备", Description = "多数软件和游戏需要", IsOpenSource = false, Homepage = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist" },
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

    /// <summary>
    /// 读取 winget upgrade 的输出，找出目录中有可用更新的软件。返回 ID → 新版本号。
    /// 输出表格的列名会随系统语言变化，所以按「ID 所在位置后面的列」解析：当前版本、可用版本、来源。
    /// </summary>
    public static async Task<Dictionary<string, string>> GetUpgradesAsync()
    {
        var winget = FindWinget() ?? throw new FriendlyException("未找到 winget。");
        var r = await ProcessRunner.RunAsync(winget, "upgrade --source winget --include-unknown --accept-source-agreements --disable-interactivity", 180_000, new System.Text.UTF8Encoding(false));
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // 按显示宽度切列解析（兼容中文软件名）；被截断的 ID（以「…」结尾）按前缀匹配目录中的软件
        foreach (var row in WingetTableParser.Parse(r.StdOut))
        {
            var id = row.Id.EndsWith('…')
                ? Catalog.Select(c => c.Id).Where(c => c.StartsWith(row.Id.TrimEnd('…'), StringComparison.OrdinalIgnoreCase)).SingleOrDefault()
                : Catalog.Select(c => c.Id).FirstOrDefault(c => c.Equals(row.Id, StringComparison.OrdinalIgnoreCase));
            if (id != null) map[id] = row.Available;
        }
        return map;
    }

    /// <summary>更新单个软件（winget upgrade）。</summary>
    public static Task UpgradeAsync(SoftwareItem item, Action<string> progress) =>
        RunAsync(item, $"upgrade --id {item.Id} -e --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", "更新", progress);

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
            var hint = r.ExitCode switch
            {
                unchecked((int)0x8A150014) => "在 winget 源中找不到该软件",
                unchecked((int)0x8A150011) => "安装包哈希校验失败",
                unchecked((int)0x8A150101) => "安装程序正在被其它程序使用",
                unchecked((int)0x8A15010B) => "需要重启电脑才能继续",
                unchecked((int)0x8A150109) => "安装程序要求先关闭正在运行的程序",
                _ => $"退出码 0x{r.ExitCode:X8}",
            };
            throw new FriendlyException($"{verb}「{item.Name}」失败：{hint}");
        }
        Logger.Success($"winget {verb}完成：{item.Name}");
    }

    public static void OpenAppInstallerInStore() => ProcessRunner.ShellOpen("ms-windows-store://pdp/?ProductId=9NBLGGH4NNS1");
}

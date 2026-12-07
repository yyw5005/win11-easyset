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
    /// <summary>未安装时显示的图标：软件官方网站或官方 GitHub 组织头像，运行时在线获取并缓存（不打包任何图标文件）。</summary>
    public string IconUrl { get; init; } = "";

    /// <summary>图标来源：已安装时用本机读取的图标（与卸载信息按名称匹配），否则用 IconUrl。</summary>
    [ObservableProperty] private YiWeiPCToolbox.Core.IconSource? _iconSrc;

    [ObservableProperty] private bool? _installed;
    [ObservableProperty] private string _availableVersion = "";
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _progress = "";
    [ObservableProperty] private bool _isSelected;
    /// <summary>v1.11.0：可用的下载来源与版本（例如「来源：winget · 官网 4.2.1」）。</summary>
    [ObservableProperty] private string _sourcesText = "";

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
        new SoftwareItem { Id = "Mozilla.Firefox", Name = "Firefox 火狐浏览器", Category = "浏览器", Description = "注重隐私的开源浏览器", IsOpenSource = true, Homepage = "https://www.mozilla.org/firefox/", IconUrl = "https://www.firefox.com/media/img/favicons/firefox/browser/apple-touch-icon.79c2abeb4e35.png" },
        new SoftwareItem { Id = "Brave.Brave", Name = "Brave 浏览器", Category = "浏览器", Description = "自带广告拦截的开源浏览器", IsOpenSource = true, Homepage = "https://brave.com", IconUrl = "https://brave.com/static-assets/images/cropped-brave_appicon_release-180x180.png" },
        new SoftwareItem { Id = "Alex313031.Thorium", Name = "Thorium 浏览器", Category = "浏览器", Description = "性能优化的 Chromium 分支", IsOpenSource = true, Homepage = "https://thorium.rocks", IconUrl = "https://thorium.rocks/apple-touch-icon.png" },
        new SoftwareItem { Id = "Hibbiki.Chromium", Name = "Chromium", Category = "浏览器", Description = "谷歌浏览器的开源基础版本", IsOpenSource = true, Homepage = "https://www.chromium.org", IconUrl = "https://www.chromium.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "LibreWolf.LibreWolf", Name = "LibreWolf", Category = "浏览器", Description = "强化隐私的 Firefox 分支", IsOpenSource = true, Homepage = "https://librewolf.net", IconUrl = "https://librewolf.net/favicon.ico" },
        new SoftwareItem { Id = "Google.Chrome", Name = "Google Chrome", Category = "浏览器", Description = "谷歌浏览器", IsOpenSource = false, Homepage = "https://www.google.com/chrome/", IconUrl = "https://www.google.com/chrome/static/images/favicons/apple-icon-180x180.png" },
        new SoftwareItem { Id = "Microsoft.Edge", Name = "Microsoft Edge", Category = "浏览器", Description = "系统自带浏览器（修复 / 重装）", IsOpenSource = false, Homepage = "https://www.microsoft.com/edge", IconUrl = "https://explore.microsoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "Vivaldi.Vivaldi", Name = "Vivaldi 浏览器", Category = "浏览器", Description = "功能丰富、可高度自定义的浏览器（免费，非开源）", IsOpenSource = false, Homepage = "https://vivaldi.com", IconUrl = "https://vivaldi.com/wp-content/uploads/cropped-favicon-180x180.png" },
        new SoftwareItem { Id = "Ablaze.Floorp", Name = "Floorp 浏览器", Category = "浏览器", Description = "支持垂直标签页的 Firefox 分支", IsOpenSource = true, Homepage = "https://floorp.app", IconUrl = "https://floorp.app/favicon.ico" },
        new SoftwareItem { Id = "Zen-Team.Zen-Browser", Name = "Zen 浏览器", Category = "浏览器", Description = "简洁美观的 Firefox 分支", IsOpenSource = true, Homepage = "https://zen-browser.app", IconUrl = "https://zen-browser.app/favicon.ico" },
        new SoftwareItem { Id = "7zip.7zip", Name = "7-Zip", Category = "压缩解压", Description = "高压缩率的开源压缩工具", IsOpenSource = true, Homepage = "https://www.7-zip.org", IconUrl = "https://www.7-zip.org/favicon.ico" },
        new SoftwareItem { Id = "M2Team.NanaZip", Name = "NanaZip", Category = "压缩解压", Description = "适配 Windows 11 右键菜单的 7-Zip 分支", IsOpenSource = true, Homepage = "https://github.com/M2Team/NanaZip", IconUrl = "https://github.com/M2Team.png?size=64" },
        new SoftwareItem { Id = "Giorgiotani.Peazip", Name = "PeaZip", Category = "压缩解压", Description = "支持 200 多种格式的开源压缩工具", IsOpenSource = true, Homepage = "https://peazip.github.io", IconUrl = "https://peazip.github.io/favicon.ico" },
        new SoftwareItem { Id = "Bandisoft.Bandizip", Name = "Bandizip", Category = "压缩解压", Description = "压缩 / 解压（免费版含广告）", IsOpenSource = false, Homepage = "https://www.bandisoft.com/bandizip/", IconUrl = "https://www.bandisoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "TheDocumentFoundation.LibreOffice", Name = "LibreOffice", Category = "办公", Description = "开源办公套件（文档 / 表格 / 演示）", IsOpenSource = true, Homepage = "https://www.libreoffice.org", IconUrl = "https://www.libreoffice.org/favicon.ico" },
        new SoftwareItem { Id = "ONLYOFFICE.DesktopEditors", Name = "ONLYOFFICE 桌面编辑器", Category = "办公", Description = "兼容微软格式的开源办公套件", IsOpenSource = true, Homepage = "https://www.onlyoffice.com", IconUrl = "https://static-site.onlyoffice.com/public/images/favicons/favicon.ico" },
        new SoftwareItem { Id = "Joplin.Joplin", Name = "Joplin", Category = "办公", Description = "开源笔记与待办，支持同步", IsOpenSource = true, Homepage = "https://joplinapp.org", IconUrl = "https://joplinapp.org/favicon.ico" },
        new SoftwareItem { Id = "Logseq.Logseq", Name = "Logseq", Category = "办公", Description = "开源大纲笔记 / 知识库", IsOpenSource = true, Homepage = "https://logseq.com", IconUrl = "https://asset.logseq.com/static/img/logo.png" },
        new SoftwareItem { Id = "Zettlr.Zettlr", Name = "Zettlr", Category = "办公", Description = "开源 Markdown 写作工具", IsOpenSource = true, Homepage = "https://www.zettlr.com", IconUrl = "https://www.zettlr.com/themes/zettlr/assets/img/256x256.png" },
        new SoftwareItem { Id = "SumatraPDF.SumatraPDF", Name = "SumatraPDF", Category = "办公", Description = "轻量开源 PDF / 电子书阅读器", IsOpenSource = true, Homepage = "https://www.sumatrapdfreader.org", IconUrl = "https://www.sumatrapdfreader.org/favicon.ico" },
        new SoftwareItem { Id = "Xournal++.Xournal++", Name = "Xournal++", Category = "办公", Description = "开源手写笔记与 PDF 批注", IsOpenSource = true, Homepage = "https://xournalpp.github.io", IconUrl = "https://xournalpp.github.io/img/favicon.ico" },
        new SoftwareItem { Id = "calibre.calibre", Name = "calibre", Category = "办公", Description = "开源电子书管理与转换", IsOpenSource = true, Homepage = "https://calibre-ebook.com", IconUrl = "https://calibre-ebook.com/favicon.png" },
        new SoftwareItem { Id = "Anki.Anki", Name = "Anki", Category = "办公", Description = "开源记忆卡片", IsOpenSource = true, Homepage = "https://apps.ankiweb.net", IconUrl = "https://github.com/ankitects.png?size=64" },
        new SoftwareItem { Id = "DigitalScholar.Zotero", Name = "Zotero", Category = "办公", Description = "开源文献管理", IsOpenSource = true, Homepage = "https://www.zotero.org", IconUrl = "https://www.zotero.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "Obsidian.Obsidian", Name = "Obsidian", Category = "办公", Description = "本地 Markdown 知识库（免费，非开源）", IsOpenSource = false, Homepage = "https://obsidian.md", IconUrl = "https://obsidian.md/apple-touch-icon.png" },
        // v1.11.0：常用国产软件补充（微信、QQ 等原来就在目录里；官网直链来源见 data/software-sources.json）
        new SoftwareItem { Id = "Tencent.WeType", Name = "微信输入法", Category = "输入法", Description = "腾讯微信输入法官方版", IsOpenSource = false, Homepage = "https://z.weixin.qq.com/", IconUrl = "" },
        new SoftwareItem { Id = "Kingsoft.WPSOffice.CN", Name = "WPS Office", Category = "办公", Description = "金山办公套件", IsOpenSource = false, Homepage = "https://www.wps.cn", IconUrl = "https://www.wps.cn/favicon.ico" },
        new SoftwareItem { Id = "AppFlowy.AppFlowy", Name = "AppFlowy", Category = "办公", Description = "开源笔记 / 看板 / 数据库，Notion 替代", IsOpenSource = true, Homepage = "https://appflowy.io", IconUrl = "https://appflowy.com/_next/static/media/appflowy.929cfa16.ico" },
        new SoftwareItem { Id = "B3log.SiYuan", Name = "思源笔记", Category = "办公", Description = "国产开源、本地优先的块级笔记", IsOpenSource = true, Homepage = "https://b3log.org/siyuan/", IconUrl = "https://b3log.org/images/brand/siyuan-128.png" },
        new SoftwareItem { Id = "MarkText.MarkText", Name = "MarkText", Category = "办公", Description = "开源所见即所得 Markdown 编辑器", IsOpenSource = true, Homepage = "https://github.com/marktext/marktext", IconUrl = "https://github.com/marktext.png?size=64" },
        new SoftwareItem { Id = "KDE.Okular", Name = "Okular", Category = "办公", Description = "KDE 开源文档阅读器（PDF / 电子书）", IsOpenSource = true, Homepage = "https://okular.kde.org", IconUrl = "https://okular.kde.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "PDFgear.PDFgear", Name = "PDFgear", Category = "办公", Description = "PDF 阅读、编辑与转换（免费）", IsOpenSource = false, Homepage = "https://www.pdfgear.com" },
        new SoftwareItem { Id = "Freeplane.Freeplane", Name = "Freeplane", Category = "办公", Description = "开源思维导图", IsOpenSource = true, Homepage = "https://github.com/freeplane/freeplane", IconUrl = "https://github.com/freeplane.png?size=64" },
        new SoftwareItem { Id = "JGraph.Draw", Name = "draw.io", Category = "办公", Description = "开源流程图 / 架构图绘制", IsOpenSource = true, Homepage = "https://www.drawio.com", IconUrl = "https://www.drawio.com/favicon.ico" },
        new SoftwareItem { Id = "JohnMacFarlane.Pandoc", Name = "Pandoc", Category = "办公", Description = "开源文档格式转换（Markdown / Word / PDF）", IsOpenSource = true, Homepage = "https://pandoc.org" },
        new SoftwareItem { Id = "VideoLAN.VLC", Name = "VLC 媒体播放器", Category = "影音", Description = "几乎能播放所有格式的开源播放器", IsOpenSource = true, Homepage = "https://www.videolan.org", IconUrl = "https://images.videolan.org/images/favicon-192.png" },
        new SoftwareItem { Id = "mpv.net", Name = "mpv.net", Category = "影音", Description = "基于 mpv 的开源播放器", IsOpenSource = true, Homepage = "https://github.com/mpvnet-player/mpv.net", IconUrl = "https://github.com/mpvnet-player.png?size=64" },
        new SoftwareItem { Id = "clsid2.mpc-hc", Name = "MPC-HC", Category = "影音", Description = "经典轻量开源播放器", IsOpenSource = true, Homepage = "https://github.com/clsid2/mpc-hc" },
        new SoftwareItem { Id = "OBSProject.OBSStudio", Name = "OBS Studio", Category = "影音", Description = "开源录屏与直播软件", IsOpenSource = true, Homepage = "https://obsproject.com", IconUrl = "https://obsproject.com/favicon-96x96.png" },
        new SoftwareItem { Id = "HandBrake.HandBrake", Name = "HandBrake", Category = "影音", Description = "开源视频转码工具", IsOpenSource = true, Homepage = "https://handbrake.fr", IconUrl = "https://handbrake.fr/apple-touch-icon.png" },
        new SoftwareItem { Id = "Audacity.Audacity", Name = "Audacity", Category = "影音", Description = "开源音频录制与编辑", IsOpenSource = true, Homepage = "https://www.audacityteam.org", IconUrl = "https://www.audacityteam.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "KDE.Kdenlive", Name = "Kdenlive", Category = "影音", Description = "开源视频剪辑", IsOpenSource = true, Homepage = "https://kdenlive.org", IconUrl = "https://kdenlive.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "Meltytech.Shotcut", Name = "Shotcut", Category = "影音", Description = "开源视频剪辑", IsOpenSource = true, Homepage = "https://shotcut.org", IconUrl = "https://shotcut.org/assets/img/favicon.ico" },
        new SoftwareItem { Id = "ShareX.ShareX", Name = "ShareX", Category = "影音", Description = "开源截图 / 录屏 / 上传工具", IsOpenSource = true, Homepage = "https://getsharex.com", IconUrl = "https://getsharex.com/favicon.ico" },
        new SoftwareItem { Id = "NickeManarin.ScreenToGif", Name = "ScreenToGif", Category = "影音", Description = "开源录屏转 GIF", IsOpenSource = true, Homepage = "https://www.screentogif.com", IconUrl = "https://nicke.tech/assets/images/n-tech/icons/apple-touch-icon.png" },
        new SoftwareItem { Id = "MusicBrainz.Picard", Name = "MusicBrainz Picard", Category = "影音", Description = "开源音乐标签整理", IsOpenSource = true, Homepage = "https://picard.musicbrainz.org", IconUrl = "https://picard.musicbrainz.org/static/img/picard-icon.png?v=f3e3ccb0" },
        new SoftwareItem { Id = "BlenderFoundation.Blender", Name = "Blender", Category = "影音", Description = "开源 3D 建模与动画", IsOpenSource = true, Homepage = "https://www.blender.org", IconUrl = "https://github.com/blender.png?size=64" },
        new SoftwareItem { Id = "Gyan.FFmpeg", Name = "FFmpeg", Category = "影音", Description = "开源音视频处理命令行工具", IsOpenSource = true, Homepage = "https://ffmpeg.org", IconUrl = "https://ffmpeg.org/favicon.ico" },
        new SoftwareItem { Id = "Daum.PotPlayer", Name = "PotPlayer", Category = "影音", Description = "全能视频播放器（免费，非开源）", IsOpenSource = false, Homepage = "https://potplayer.daum.net" },
        new SoftwareItem { Id = "NetEase.CloudMusic", Name = "网易云音乐", Category = "影音", Description = "音乐播放器", IsOpenSource = false, Homepage = "https://music.163.com", IconUrl = "https://s1.music.126.net/style/favicon.ico?v20180823" },
        new SoftwareItem { Id = "Tencent.QQMusic", Name = "QQ 音乐", Category = "影音", Description = "音乐播放器", IsOpenSource = false, Homepage = "https://y.qq.com", IconUrl = "https://y.qq.com/favicon.ico?max_age=2592000" },
        new SoftwareItem { Id = "XBMCFoundation.Kodi", Name = "Kodi", Category = "影音", Description = "开源家庭影院 / 媒体中心", IsOpenSource = true, Homepage = "https://kodi.tv", IconUrl = "https://kodi.tv/icons/icon-256x256.png" },
        new SoftwareItem { Id = "PeterPawlowski.foobar2000", Name = "foobar2000", Category = "影音", Description = "经典高音质音乐播放器（免费）", IsOpenSource = false, Homepage = "https://www.foobar2000.org", IconUrl = "https://www.foobar2000.org/favicon.ico" },
        new SoftwareItem { Id = "OpenShot.OpenShot", Name = "OpenShot", Category = "影音", Description = "简单易用的开源视频剪辑", IsOpenSource = true, Homepage = "https://www.openshot.org", IconUrl = "https://cdn.openshot.org/images/favicon.png" },
        new SoftwareItem { Id = "ch.LosslessCut", Name = "LosslessCut", Category = "影音", Description = "开源无损视频剪切", IsOpenSource = true, Homepage = "https://github.com/mifi/lossless-cut", IconUrl = "https://losslesscut.app/apple-touch-icon.png" },
        new SoftwareItem { Id = "yt-dlp.yt-dlp", Name = "yt-dlp", Category = "影音", Description = "开源视频下载命令行工具", IsOpenSource = true, Homepage = "https://github.com/yt-dlp/yt-dlp", IconUrl = "https://github.com/yt-dlp.png?size=64" },
        new SoftwareItem { Id = "Jellyfin.JellyfinMediaPlayer", Name = "Jellyfin 媒体播放器", Category = "影音", Description = "Jellyfin 私人影音库的开源客户端", IsOpenSource = true, Homepage = "https://jellyfin.org", IconUrl = "https://jellyfin.org/images/favicon.ico" },
        new SoftwareItem { Id = "CodecGuide.K-LiteCodecPack.Standard", Name = "K-Lite 解码包", Category = "影音", Description = "常用音视频解码器合集（免费）", IsOpenSource = false, Homepage = "https://codecguide.com", IconUrl = "https://codecguide.com/mpc_logo.png" },
        new SoftwareItem { Id = "MoritzBunkus.MKVToolNix", Name = "MKVToolNix", Category = "影音", Description = "开源 MKV 封装与字幕合并", IsOpenSource = true, Homepage = "https://mkvtoolnix.download", IconUrl = "https://mkvtoolnix.download/images/favicon.png" },
        new SoftwareItem { Id = "shinchiro.mpv", Name = "mpv", Category = "影音", Description = "极简高性能开源播放器", IsOpenSource = true, Homepage = "https://mpv.io", IconUrl = "https://mpv.io/images/favicon-5d3b2a52.png" },
        new SoftwareItem { Id = "Bilibili.Bilibili", Name = "哔哩哔哩", Category = "影音", Description = "B 站官方客户端", IsOpenSource = false, Homepage = "https://www.bilibili.com", IconUrl = "https://www.bilibili.com/favicon.ico" },
        new SoftwareItem { Id = "GIMP.GIMP", Name = "GIMP", Category = "图像", Description = "开源图像编辑（类似 Photoshop）", IsOpenSource = true, Homepage = "https://www.gimp.org", IconUrl = "https://www.gimp.org/images/wilber32.png" },
        new SoftwareItem { Id = "Inkscape.Inkscape", Name = "Inkscape", Category = "图像", Description = "开源矢量绘图", IsOpenSource = true, Homepage = "https://inkscape.org", IconUrl = "https://media.inkscape.org/static/images/inkscape-favicon.png" },
        new SoftwareItem { Id = "KDE.Krita", Name = "Krita", Category = "图像", Description = "开源数字绘画", IsOpenSource = true, Homepage = "https://krita.org", IconUrl = "https://krita.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "DuongDieuPhap.ImageGlass", Name = "ImageGlass", Category = "图像", Description = "轻量开源看图软件", IsOpenSource = true, Homepage = "https://imageglass.org", IconUrl = "https://imageglass.org/favicon.ico?favicon.448-tycfsh_ur.ico" },
        new SoftwareItem { Id = "Greenshot.Greenshot", Name = "Greenshot", Category = "图像", Description = "开源截图与标注", IsOpenSource = true, Homepage = "https://getgreenshot.org", IconUrl = "https://getgreenshot.org/favicon.ico" },
        new SoftwareItem { Id = "darktable.darktable", Name = "darktable", Category = "图像", Description = "开源 RAW 照片处理", IsOpenSource = true, Homepage = "https://www.darktable.org", IconUrl = "https://www.darktable.org/favicon.ico" },
        new SoftwareItem { Id = "Upscayl.Upscayl", Name = "Upscayl", Category = "图像", Description = "开源 AI 图片放大", IsOpenSource = true, Homepage = "https://upscayl.org", IconUrl = "https://upscayl.org/logo/64x64.png" },
        new SoftwareItem { Id = "Flameshot.Flameshot", Name = "Flameshot", Category = "图像", Description = "开源截图工具", IsOpenSource = true, Homepage = "https://flameshot.org", IconUrl = "https://flameshot.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "XnSoft.XnViewMP", Name = "XnView MP", Category = "图像", Description = "看图与批量转换（个人免费）", IsOpenSource = false, Homepage = "https://www.xnview.com", IconUrl = "https://www.xnview.com/ico/apple-touch-icon-144-precomposed.png" },
        new SoftwareItem { Id = "IrfanSkiljan.IrfanView", Name = "IrfanView", Category = "图像", Description = "经典轻量看图工具（个人免费）", IsOpenSource = false, Homepage = "https://www.irfanview.com", IconUrl = "https://www.irfanview.com/images/favicon.png" },
        new SoftwareItem { Id = "dotPDN.PaintDotNet", Name = "Paint.NET", Category = "图像", Description = "简单好用的图片编辑（免费）", IsOpenSource = false, Homepage = "https://www.getpaint.net", IconUrl = "https://paint.net/apple-touch-icon.png" },
        new SoftwareItem { Id = "nomacs.nomacs", Name = "nomacs", Category = "图像", Description = "开源轻量看图", IsOpenSource = true, Homepage = "https://nomacs.org", IconUrl = "https://nomacs.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "PixPin.PixPin", Name = "PixPin", Category = "图像", Description = "国产截图、贴图、长截图与文字识别（免费版）", IsOpenSource = false, Homepage = "https://pixpinapp.com", IconUrl = "https://pixpin.cn/favicon.ico" },
        new SoftwareItem { Id = "PicGo.PicGo", Name = "PicGo", Category = "图像", Description = "开源图床上传工具", IsOpenSource = true, Homepage = "https://github.com/Molunerfinn/PicGo", IconUrl = "https://picgo.app/apple-touch-icon.png" },
        new SoftwareItem { Id = "Microsoft.VisualStudioCode", Name = "VS Code", Category = "开发", Description = "代码编辑器（源码开源，官方安装包为微软许可、含遥测）", IsOpenSource = false, Homepage = "https://code.visualstudio.com", IconUrl = "https://code.visualstudio.com/assets/apple-touch-icon.png" },
        new SoftwareItem { Id = "VSCodium.VSCodium", Name = "VSCodium", Category = "开发", Description = "无遥测的 VS Code 开源构建", IsOpenSource = true, Homepage = "https://vscodium.com", IconUrl = "https://vscodium.com/img/apple-touch-icon.png" },
        new SoftwareItem { Id = "Git.Git", Name = "Git", Category = "开发", Description = "分布式版本控制", IsOpenSource = true, Homepage = "https://git-scm.com", IconUrl = "https://git-scm.com/favicon.ico" },
        new SoftwareItem { Id = "Notepad++.Notepad++", Name = "Notepad++", Category = "开发", Description = "开源文本 / 代码编辑器", IsOpenSource = true, Homepage = "https://notepad-plus-plus.org", IconUrl = "https://notepad-plus-plus.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "Python.Python.3.13", Name = "Python 3.13", Category = "开发", Description = "Python 运行环境", IsOpenSource = true, Homepage = "https://www.python.org", IconUrl = "https://www.python.org/static/apple-touch-icon-144x144-precomposed.png" },
        new SoftwareItem { Id = "OpenJS.NodeJS.LTS", Name = "Node.js 长期支持版", Category = "开发", Description = "JavaScript 运行环境", IsOpenSource = true, Homepage = "https://nodejs.org", IconUrl = "https://nodejs.org/static/images/favicons/favicon.png" },
        new SoftwareItem { Id = "Microsoft.PowerToys", Name = "PowerToys", Category = "开发", Description = "微软开源效率工具集", IsOpenSource = true, Homepage = "https://github.com/microsoft/PowerToys", IconUrl = "" },
        new SoftwareItem { Id = "Microsoft.WindowsTerminal", Name = "Windows 终端", Category = "开发", Description = "微软开源现代命令行终端", IsOpenSource = true, Homepage = "https://github.com/microsoft/terminal", IconUrl = "" },
        new SoftwareItem { Id = "Microsoft.PowerShell", Name = "PowerShell 7", Category = "开发", Description = "跨平台开源命令行", IsOpenSource = true, Homepage = "https://github.com/PowerShell/PowerShell", IconUrl = "https://github.com/PowerShell.png?size=64" },
        new SoftwareItem { Id = "WinMerge.WinMerge", Name = "WinMerge", Category = "开发", Description = "开源文件 / 文件夹对比", IsOpenSource = true, Homepage = "https://winmerge.org", IconUrl = "https://winmerge.org/apple-touch-icon-precomposed.png" },
        new SoftwareItem { Id = "HeidiSQL.HeidiSQL", Name = "HeidiSQL", Category = "开发", Description = "开源数据库管理（MySQL / SQL Server 等）", IsOpenSource = true, Homepage = "https://www.heidisql.com", IconUrl = "https://www.heidisql.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "DBeaver.DBeaver.Community", Name = "DBeaver 社区版", Category = "开发", Description = "开源通用数据库工具", IsOpenSource = true, Homepage = "https://dbeaver.io", IconUrl = "https://dbeaver.io/wp-content/uploads/2016/07/beaver_icon_32x32.png" },
        new SoftwareItem { Id = "GitHub.GitHubDesktop", Name = "GitHub Desktop", Category = "开发", Description = "GitHub 官方开源图形化 Git", IsOpenSource = true, Homepage = "https://desktop.github.com", IconUrl = "https://github.githubassets.com/favicons/favicon.png" },
        new SoftwareItem { Id = "Neovim.Neovim", Name = "Neovim", Category = "开发", Description = "开源 Vim 增强版编辑器", IsOpenSource = true, Homepage = "https://neovim.io", IconUrl = "https://neovim.io/favicon.ico" },
        new SoftwareItem { Id = "vim.vim", Name = "Vim", Category = "开发", Description = "经典开源文本编辑器", IsOpenSource = true, Homepage = "https://www.vim.org", IconUrl = "https://www.vim.org/images/vim_shortcut.ico" },
        new SoftwareItem { Id = "WinSCP.WinSCP", Name = "WinSCP", Category = "开发", Description = "开源 SFTP / FTP 客户端", IsOpenSource = true, Homepage = "https://winscp.net", IconUrl = "https://winscp.net/favicon.ico" },
        new SoftwareItem { Id = "PuTTY.PuTTY", Name = "PuTTY", Category = "开发", Description = "开源 SSH 客户端", IsOpenSource = true, Homepage = "https://www.chiark.greenend.org.uk/~sgtatham/putty/", IconUrl = "https://www.chiark.greenend.org.uk/~sgtatham/putty/putty.ico" },
        new SoftwareItem { Id = "TortoiseGit.TortoiseGit", Name = "TortoiseGit", Category = "开发", Description = "开源资源管理器集成 Git 客户端", IsOpenSource = true, Homepage = "https://tortoisegit.org", IconUrl = "https://tortoisegit.org/favicon.ico" },
        new SoftwareItem { Id = "WiresharkFoundation.Wireshark", Name = "Wireshark", Category = "开发", Description = "开源网络抓包分析", IsOpenSource = true, Homepage = "https://www.wireshark.org", IconUrl = "https://www.wireshark.org/favicon.ico" },
        new SoftwareItem { Id = "Bruno.Bruno", Name = "Bruno", Category = "开发", Description = "开源接口调试工具", IsOpenSource = true, Homepage = "https://www.usebruno.com", IconUrl = "https://www.usebruno.com/favicon-48x48.png" },
        new SoftwareItem { Id = "Microsoft.DotNet.SDK.8", Name = ".NET 8 SDK", Category = "开发", Description = "微软开源 .NET 开发包", IsOpenSource = true, Homepage = "https://dotnet.microsoft.com", IconUrl = "https://dotnet.microsoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "EclipseAdoptium.Temurin.21.JDK", Name = "Java 21（Temurin）", Category = "开发", Description = "开源 OpenJDK 发行版", IsOpenSource = true, Homepage = "https://adoptium.net", IconUrl = "https://adoptium.net/images/adoptium-icon.png" },
        new SoftwareItem { Id = "Docker.DockerDesktop", Name = "Docker Desktop", Category = "开发", Description = "容器开发环境（个人免费，非开源）", IsOpenSource = false, Homepage = "https://www.docker.com", IconUrl = "https://www.docker.com/favicon.ico" },
        new SoftwareItem { Id = "Postman.Postman", Name = "Postman", Category = "开发", Description = "接口调试工具（非开源）", IsOpenSource = false, Homepage = "https://www.postman.com", IconUrl = "https://www.postman.com/_mk-www-next/icons/android-chrome-256x256.png" },
        new SoftwareItem { Id = "JetBrains.Toolbox", Name = "JetBrains Toolbox", Category = "开发", Description = "JetBrains IDE 管理器（非开源）", IsOpenSource = false, Homepage = "https://www.jetbrains.com/toolbox-app/", IconUrl = "https://www.jetbrains.com/apple-touch-icon.png?r=1234" },
        new SoftwareItem { Id = "Microsoft.VisualStudio.2022.Community", Name = "Visual Studio 2022 社区版", Category = "开发", Description = "微软官方 IDE（个人与开源项目免费）", IsOpenSource = false, Homepage = "https://visualstudio.microsoft.com", IconUrl = "https://visualstudio.microsoft.com/wp-content/themes/Avada-Child-Theme/assets/img/favicon/apple-touch-icon-180.png?ver=1789066767" },
        new SoftwareItem { Id = "GoLang.Go", Name = "Go", Category = "开发", Description = "Go 语言开发环境", IsOpenSource = true, Homepage = "https://go.dev", IconUrl = "https://go.dev/images/favicon-gopher-plain.png" },
        new SoftwareItem { Id = "Rustlang.Rustup", Name = "Rustup（Rust）", Category = "开发", Description = "Rust 语言工具链安装器", IsOpenSource = true, Homepage = "https://rustup.rs", IconUrl = "https://rust-lang.org/static/images/favicon-32x32.png" },
        new SoftwareItem { Id = "Kitware.CMake", Name = "CMake", Category = "开发", Description = "开源跨平台构建工具", IsOpenSource = true, Homepage = "https://cmake.org", IconUrl = "https://cmake.org/favicon.ico" },
        new SoftwareItem { Id = "Oracle.VirtualBox", Name = "VirtualBox", Category = "开发", Description = "开源虚拟机", IsOpenSource = true, Homepage = "https://www.virtualbox.org", IconUrl = "https://www.virtualbox.org/favicon.ico" },
        new SoftwareItem { Id = "ZedIndustries.Zed", Name = "Zed", Category = "开发", Description = "开源高性能代码编辑器", IsOpenSource = true, Homepage = "https://zed.dev", IconUrl = "" },
        new SoftwareItem { Id = "GitHub.cli", Name = "GitHub CLI", Category = "开发", Description = "GitHub 官方命令行工具", IsOpenSource = true, Homepage = "https://cli.github.com", IconUrl = "https://github.githubassets.com/favicon.ico" },
        new SoftwareItem { Id = "Mobatek.MobaXterm", Name = "MobaXterm", Category = "开发", Description = "SSH / 远程终端工具箱（家庭版免费）", IsOpenSource = false, Homepage = "https://mobaxterm.mobatek.net", IconUrl = "https://mobaxterm.mobatek.net/favicon.ico" },
        new SoftwareItem { Id = "Eugeny.Tabby", Name = "Tabby", Category = "开发", Description = "开源现代终端与 SSH 客户端", IsOpenSource = true, Homepage = "https://tabby.sh", IconUrl = "https://tabby.sh/41c0b2191a91f83bee77.png" },
        new SoftwareItem { Id = "GodotEngine.GodotEngine", Name = "Godot 引擎", Category = "开发", Description = "开源游戏引擎", IsOpenSource = true, Homepage = "https://godotengine.org", IconUrl = "https://godotengine.org/assets/favicon.png" },
        new SoftwareItem { Id = "WerWolv.ImHex", Name = "ImHex", Category = "开发", Description = "开源十六进制编辑器", IsOpenSource = true, Homepage = "https://github.com/WerWolv/ImHex" },
        new SoftwareItem { Id = "icsharpcode.ILSpy", Name = "ILSpy", Category = "开发", Description = "开源 .NET 反编译器", IsOpenSource = true, Homepage = "https://github.com/icsharpcode/ILSpy", IconUrl = "https://github.com/icsharpcode.png?size=64" },
        new SoftwareItem { Id = "qishibo.AnotherRedisDesktopManager", Name = "Another Redis Desktop Manager", Category = "开发", Description = "开源 Redis 图形客户端", IsOpenSource = true, Homepage = "https://github.com/qishibo/AnotherRedisDesktopManager" },
        new SoftwareItem { Id = "astral-sh.uv", Name = "uv", Category = "开发", Description = "极快的 Python 包与环境管理器", IsOpenSource = true, Homepage = "https://github.com/astral-sh/uv", IconUrl = "https://github.com/astral-sh.png?size=64" },
        new SoftwareItem { Id = "DenoLand.Deno", Name = "Deno", Category = "开发", Description = "开源 JavaScript / TypeScript 运行时", IsOpenSource = true, Homepage = "https://deno.com", IconUrl = "https://deno.com/favicon.ico?__frsh_c=2c7be834343e725c25fa21f2d98d4350fa3b3f96" },
        new SoftwareItem { Id = "BleachBit.BleachBit", Name = "BleachBit", Category = "系统工具", Description = "开源磁盘清理与隐私清除", IsOpenSource = true, Homepage = "https://www.bleachbit.org", IconUrl = "https://www.bleachbit.org/images/apple-touch-icon.png" },
        new SoftwareItem { Id = "CrystalDewWorld.CrystalDiskInfo", Name = "CrystalDiskInfo", Category = "系统工具", Description = "开源硬盘健康检测", IsOpenSource = true, Homepage = "https://crystalmark.info", IconUrl = "https://crystalmark.info/favicon.ico" },
        new SoftwareItem { Id = "CrystalDewWorld.CrystalDiskMark", Name = "CrystalDiskMark", Category = "系统工具", Description = "开源硬盘测速", IsOpenSource = true, Homepage = "https://crystalmark.info", IconUrl = "https://crystalmark.info/favicon.ico" },
        new SoftwareItem { Id = "Rufus.Rufus", Name = "Rufus", Category = "系统工具", Description = "开源 U 盘启动盘制作", IsOpenSource = true, Homepage = "https://rufus.ie", IconUrl = "https://rufus.ie/apple-touch-icon.png" },
        new SoftwareItem { Id = "Ventoy.Ventoy", Name = "Ventoy", Category = "系统工具", Description = "开源多系统启动 U 盘", IsOpenSource = true, Homepage = "https://www.ventoy.net", IconUrl = "https://www.ventoy.net/favicon.ico" },
        new SoftwareItem { Id = "LocalSend.LocalSend", Name = "LocalSend", Category = "系统工具", Description = "开源局域网文件互传", IsOpenSource = true, Homepage = "https://localsend.org", IconUrl = "https://localsend.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "Flow-Launcher.Flow-Launcher", Name = "Flow Launcher", Category = "系统工具", Description = "开源快速启动器", IsOpenSource = true, Homepage = "https://www.flowlauncher.com", IconUrl = "https://www.flowlauncher.com/favicon.ico" },
        new SoftwareItem { Id = "CharlesMilette.TranslucentTB", Name = "TranslucentTB", Category = "系统工具", Description = "开源任务栏透明工具", IsOpenSource = true, Homepage = "https://github.com/TranslucentTB/TranslucentTB", IconUrl = "https://github.com/TranslucentTB.png?size=64" },
        new SoftwareItem { Id = "xanderfrangos.twinkletray", Name = "Twinkle Tray", Category = "系统工具", Description = "开源多显示器亮度调节", IsOpenSource = true, Homepage = "https://twinkletray.com", IconUrl = "https://twinkletray.com/assets/img/logo.ico" },
        new SoftwareItem { Id = "File-New-Project.EarTrumpet", Name = "EarTrumpet", Category = "系统工具", Description = "开源按应用调节音量", IsOpenSource = true, Homepage = "https://eartrumpet.app" },
        new SoftwareItem { Id = "FilesCommunity.Files", Name = "Files 文件管理器", Category = "系统工具", Description = "开源现代文件管理器", IsOpenSource = true, Homepage = "https://files.community", IconUrl = "https://github.com/files-community.png?size=64" },
        new SoftwareItem { Id = "QL-Win.QuickLook", Name = "QuickLook", Category = "系统工具", Description = "开源空格键快速预览", IsOpenSource = true, Homepage = "https://github.com/QL-Win/QuickLook", IconUrl = "https://github.com/QL-Win.png?size=64" },
        new SoftwareItem { Id = "AutoHotkey.AutoHotkey", Name = "AutoHotkey", Category = "系统工具", Description = "开源键盘鼠标自动化脚本", IsOpenSource = true, Homepage = "https://www.autohotkey.com", IconUrl = "https://www.autohotkey.com/static/ahk76.png" },
        new SoftwareItem { Id = "KeePassXCTeam.KeePassXC", Name = "KeePassXC", Category = "系统工具", Description = "开源本地密码管理器", IsOpenSource = true, Homepage = "https://keepassxc.org", IconUrl = "https://keepassxc.org/assets/img/apple-touch-icon-precomposed.png" },
        new SoftwareItem { Id = "Bitwarden.Bitwarden", Name = "Bitwarden", Category = "系统工具", Description = "开源云端密码管理器", IsOpenSource = true, Homepage = "https://bitwarden.com", IconUrl = "https://bitwarden.com/icons/icon-256x256.png" },
        new SoftwareItem { Id = "qBittorrent.qBittorrent", Name = "qBittorrent", Category = "系统工具", Description = "开源 BT 下载", IsOpenSource = true, Homepage = "https://www.qbittorrent.org", IconUrl = "https://www.qbittorrent.org/favicon.ico" },
        new SoftwareItem { Id = "agalwood.Motrix", Name = "Motrix", Category = "系统工具", Description = "开源全能下载器", IsOpenSource = true, Homepage = "https://motrix.app", IconUrl = "https://motrix.app/apple-touch-icon.png" },
        new SoftwareItem { Id = "Syncthing.Syncthing", Name = "Syncthing", Category = "系统工具", Description = "开源多设备文件同步", IsOpenSource = true, Homepage = "https://syncthing.net", IconUrl = "https://github.com/syncthing.png?size=64" },
        new SoftwareItem { Id = "WireGuard.WireGuard", Name = "WireGuard", Category = "系统工具", Description = "开源 VPN 客户端", IsOpenSource = true, Homepage = "https://www.wireguard.com", IconUrl = "https://www.wireguard.com/img/icons/apple-touch-icon-180.png" },
        new SoftwareItem { Id = "Rclone.Rclone", Name = "Rclone", Category = "系统工具", Description = "开源网盘挂载与同步命令行", IsOpenSource = true, Homepage = "https://rclone.org", IconUrl = "https://rclone.org/img/rclone-32x32.png" },
        new SoftwareItem { Id = "WinDirStat.WinDirStat", Name = "WinDirStat", Category = "系统工具", Description = "开源磁盘占用可视化", IsOpenSource = true, Homepage = "https://windirstat.net", IconUrl = "https://windirstat.net/favicon.ico" },
        new SoftwareItem { Id = "Klocman.BulkCrapUninstaller", Name = "BCUninstaller", Category = "系统工具", Description = "开源批量卸载工具", IsOpenSource = true, Homepage = "https://www.bcuninstaller.com", IconUrl = "https://www.bcuninstaller.com/assets/favicon-96x96.png" },
        new SoftwareItem { Id = "namazso.OpenHashTab", Name = "OpenHashTab", Category = "系统工具", Description = "开源文件哈希校验（右键属性页）", IsOpenSource = true, Homepage = "https://github.com/namazso/OpenHashTab" },
        new SoftwareItem { Id = "LibreHardwareMonitor.LibreHardwareMonitor", Name = "Libre Hardware Monitor", Category = "系统工具", Description = "开源硬件温度监控", IsOpenSource = true, Homepage = "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor", IconUrl = "https://github.com/LibreHardwareMonitor.png?size=64" },
        new SoftwareItem { Id = "Stellarium.Stellarium", Name = "Stellarium", Category = "系统工具", Description = "开源天文馆软件", IsOpenSource = true, Homepage = "https://stellarium.org", IconUrl = "https://stellarium.org/img/favicon/128x128/stellarium.png" },
        new SoftwareItem { Id = "Ditto.Ditto", Name = "Ditto", Category = "系统工具", Description = "开源剪贴板历史", IsOpenSource = true, Homepage = "https://ditto-cp.sourceforge.io" },
        new SoftwareItem { Id = "Kopia.KopiaUI", Name = "Kopia", Category = "系统工具", Description = "开源加密备份工具", IsOpenSource = true, Homepage = "https://kopia.io", IconUrl = "https://kopia.io/favicons/apple-touch-icon.png" },
        new SoftwareItem { Id = "IDRIX.VeraCrypt", Name = "VeraCrypt", Category = "系统工具", Description = "开源磁盘加密", IsOpenSource = true, Homepage = "https://www.veracrypt.fr", IconUrl = "https://veracrypt.io/favicon.ico" },
        new SoftwareItem { Id = "LGUG2Z.komorebi", Name = "komorebi", Category = "系统工具", Description = "开源平铺窗口管理器", IsOpenSource = true, Homepage = "https://github.com/LGUG2Z/komorebi", IconUrl = "https://lgug2z.github.io/komorebi/assets/images/favicon.png" },
        new SoftwareItem { Id = "Nilesoft.Shell", Name = "Nilesoft Shell", Category = "系统工具", Description = "开源右键菜单美化", IsOpenSource = true, Homepage = "https://nilesoft.org", IconUrl = "https://nilesoft.org/images/favicon.png" },
        new SoftwareItem { Id = "voidtools.Everything", Name = "Everything", Category = "系统工具", Description = "秒搜本地文件（免费，非开源）", IsOpenSource = false, Homepage = "https://www.voidtools.com", IconUrl = "https://www.voidtools.com/favicon.ico" },
        new SoftwareItem { Id = "AntibodySoftware.WizTree", Name = "WizTree", Category = "系统工具", Description = "极速磁盘空间分析（免费，非开源）", IsOpenSource = false, Homepage = "https://diskanalyzer.com", IconUrl = "https://diskanalyzer.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "liule.Snipaste", Name = "Snipaste", Category = "系统工具", Description = "截图与贴图（免费，非开源）", IsOpenSource = false, Homepage = "https://www.snipaste.com", IconUrl = "https://www.snipaste.com/favicon.ico" },
        new SoftwareItem { Id = "Microsoft.Sysinternals.ProcessExplorer", Name = "Process Explorer", Category = "系统工具", Description = "微软增强版任务管理器（免费，非开源）", IsOpenSource = false, Homepage = "https://learn.microsoft.com/sysinternals/", IconUrl = "https://learn.microsoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "Microsoft.Sysinternals.Autoruns", Name = "Autoruns", Category = "系统工具", Description = "微软官方启动项深度查看工具（免费）", IsOpenSource = false, Homepage = "https://learn.microsoft.com/sysinternals/downloads/autoruns", IconUrl = "https://learn.microsoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "REALiX.HWiNFO", Name = "HWiNFO", Category = "系统工具", Description = "专业硬件信息与传感器监控（免费）", IsOpenSource = false, Homepage = "https://www.hwinfo.com", IconUrl = "https://www.hwinfo.com/images/hwi_logo_flat_square_192.png" },
        new SoftwareItem { Id = "CPUID.CPU-Z", Name = "CPU-Z", Category = "系统工具", Description = "处理器 / 内存 / 主板信息（免费）", IsOpenSource = false, Homepage = "https://www.cpuid.com", IconUrl = "https://www.cpuid.com/medias/images/apple-touch-icon-precomposed.png" },
        new SoftwareItem { Id = "TechPowerUp.GPU-Z", Name = "GPU-Z", Category = "系统工具", Description = "显卡信息（免费）", IsOpenSource = false, Homepage = "https://www.techpowerup.com/gpuz/" },
        new SoftwareItem { Id = "WinsiderSS.SystemInformer", Name = "System Informer", Category = "系统工具", Description = "开源进程与系统监视器", IsOpenSource = true, Homepage = "https://github.com/winsiderss/systeminformer", IconUrl = "" },
        new SoftwareItem { Id = "RevoUninstaller.RevoUninstaller", Name = "Revo Uninstaller", Category = "系统工具", Description = "卸载与残留清理（免费版）", IsOpenSource = false, Homepage = "https://www.revouninstaller.com", IconUrl = "https://www.revouninstaller.com/favicon.ico" },
        new SoftwareItem { Id = "Devolutions.UniGetUI", Name = "UniGetUI", Category = "系统工具", Description = "开源的 winget / Scoop 图形界面", IsOpenSource = true, Homepage = "https://github.com/marticliment/UniGetUI" },
        new SoftwareItem { Id = "Guru3D.Afterburner", Name = "MSI Afterburner", Category = "系统工具", Description = "显卡超频与帧数监控（免费）", IsOpenSource = false, Homepage = "https://www.msi.com/Landing/afterburner/graphics-cards", IconUrl = "https://www.msi.com/favicon.ico" },
        new SoftwareItem { Id = "Rem0o.FanControl", Name = "Fan Control", Category = "系统工具", Description = "开源风扇转速控制", IsOpenSource = true, Homepage = "https://github.com/Rem0o/FanControl.Releases" },
        new SoftwareItem { Id = "Wagnardsoft.DisplayDriverUninstaller", Name = "DDU 显卡驱动卸载", Category = "系统工具", Description = "彻底卸载显卡驱动（免费）", IsOpenSource = false, Homepage = "https://www.wagnardsoft.com", IconUrl = "https://www.wagnardsoft.com/sites/default/files/untitled.ico" },
        new SoftwareItem { Id = "AnyDesk.AnyDesk", Name = "AnyDesk", Category = "系统工具", Description = "远程桌面（个人免费）", IsOpenSource = false, Homepage = "https://anydesk.com" },
        new SoftwareItem { Id = "Youqu.ToDesk", Name = "ToDesk", Category = "系统工具", Description = "国产远程控制（个人免费）", IsOpenSource = false, Homepage = "https://www.todesk.com", IconUrl = "https://www.todesk.com/favicon.ico" },
        new SoftwareItem { Id = "valinet.ExplorerPatcher", Name = "ExplorerPatcher", Category = "系统工具", Description = "开源，恢复 Win10 风格任务栏与开始菜单", IsOpenSource = true, Homepage = "https://github.com/valinet/ExplorerPatcher" },
        new SoftwareItem { Id = "RamenSoftware.Windhawk", Name = "Windhawk", Category = "系统工具", Description = "开源 Windows 界面定制模组平台", IsOpenSource = true, Homepage = "https://windhawk.net", IconUrl = "https://windhawk.net/favicon.ico" },
        new SoftwareItem { Id = "Open-Shell.Open-Shell-Menu", Name = "Open-Shell", Category = "系统工具", Description = "开源经典开始菜单", IsOpenSource = true, Homepage = "https://github.com/Open-Shell/Open-Shell-Menu", IconUrl = "https://github.com/Open-Shell.png?size=64" },
        new SoftwareItem { Id = "Rainmeter.Rainmeter", Name = "Rainmeter", Category = "系统工具", Description = "开源桌面美化挂件", IsOpenSource = true, Homepage = "https://www.rainmeter.net", IconUrl = "https://www.rainmeter.net/favicon.ico?v=2" },
        new SoftwareItem { Id = "rocksdanister.LivelyWallpaper", Name = "Lively Wallpaper", Category = "系统工具", Description = "开源动态壁纸", IsOpenSource = true, Homepage = "https://github.com/rocksdanister/lively" },
        new SoftwareItem { Id = "Bopsoft.Listary", Name = "Listary", Category = "系统工具", Description = "文件搜索与快速启动（免费版）", IsOpenSource = false, Homepage = "https://www.listary.com", IconUrl = "https://www.listary.com/images/webclip.jpg" },
        new SoftwareItem { Id = "JAMSoftware.TreeSize.Free", Name = "TreeSize Free", Category = "系统工具", Description = "磁盘空间占用分析（免费）", IsOpenSource = false, Homepage = "https://www.jam-software.com/treesize_free", IconUrl = "https://www.jam-software.com/themes/custom/jam_theme/favicon.ico" },
        new SoftwareItem { Id = "qarmin.czkawka.gui", Name = "Czkawka", Category = "系统工具", Description = "开源重复文件 / 相似图片查找", IsOpenSource = true, Homepage = "https://github.com/qarmin/czkawka" },
        new SoftwareItem { Id = "CGSecurity.TestDisk", Name = "TestDisk & PhotoRec", Category = "系统工具", Description = "开源分区修复与文件恢复", IsOpenSource = true, Homepage = "https://www.cgsecurity.org", IconUrl = "https://www.cgsecurity.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "Balena.Etcher", Name = "balenaEtcher", Category = "系统工具", Description = "开源镜像烧录（U 盘 / SD 卡）", IsOpenSource = true, Homepage = "https://etcher.balena.io", IconUrl = "https://etcher.balena.io/images/webclip.png" },
        new SoftwareItem { Id = "Henry++.MemReduct", Name = "Mem Reduct", Category = "系统工具", Description = "开源内存清理与监控", IsOpenSource = true, Homepage = "https://github.com/henrypp/memreduct" },
        new SoftwareItem { Id = "zhongyang219.TrafficMonitor.Full", Name = "TrafficMonitor", Category = "系统工具", Description = "开源网速 / CPU / 内存悬浮窗，可显示在任务栏", IsOpenSource = true, Homepage = "https://github.com/zhongyang219/TrafficMonitor" },
        new SoftwareItem { Id = "ChuyuTeam.DISM++", Name = "Dism++", Category = "系统工具", Description = "国产系统清理与维护工具（免费）", IsOpenSource = false, Homepage = "https://github.com/Chuyu-Team/Dism-Multi-language", IconUrl = "https://github.com/Chuyu-Team.png?size=64" },
        new SoftwareItem { Id = "GeekUninstaller.GeekUninstaller", Name = "Geek Uninstaller", Category = "系统工具", Description = "轻量卸载工具（免费版）", IsOpenSource = false, Homepage = "https://geekuninstaller.com", IconUrl = "https://geekuninstaller.com/favicon.ico" },
        new SoftwareItem { Id = "LiErHeXun.Quicker", Name = "Quicker", Category = "系统工具", Description = "国产效率工具：动作面板与鼠标手势（免费版）", IsOpenSource = false, Homepage = "https://getquicker.net", IconUrl = "https://getquicker.net/quicker_square.png" },
        new SoftwareItem { Id = "Yuanli.uTools", Name = "uTools", Category = "系统工具", Description = "国产效率工具：插件化快速启动（免费版）", IsOpenSource = false, Homepage = "https://www.u.tools", IconUrl = "https://www.u-tools.cn/assets/favicon.png" },
        new SoftwareItem { Id = "Telegram.TelegramDesktop", Name = "Telegram", Category = "社交通讯", Description = "开源客户端的即时通讯", IsOpenSource = true, Homepage = "https://desktop.telegram.org", IconUrl = "https://desktop.telegram.org/img/apple-touch-icon.png" },
        new SoftwareItem { Id = "OpenWhisperSystems.Signal", Name = "Signal", Category = "社交通讯", Description = "开源端到端加密通讯", IsOpenSource = true, Homepage = "https://signal.org", IconUrl = "" },
        new SoftwareItem { Id = "Element.Element", Name = "Element", Category = "社交通讯", Description = "开源 Matrix 协议通讯", IsOpenSource = true, Homepage = "https://element.io", IconUrl = "https://element.io/assets-32bb636196f91ed59d7a49190e26b42c/5ef25c0d30ee3108da4c25e9/5f0e1775cd41ebe29c04cac1_webclip.png" },
        new SoftwareItem { Id = "Mozilla.Thunderbird", Name = "Thunderbird", Category = "社交通讯", Description = "开源邮件客户端", IsOpenSource = true, Homepage = "https://www.thunderbird.net", IconUrl = "https://www.thunderbird.net/media/img/thunderbird/ios-icon-180.png" },
        new SoftwareItem { Id = "Tencent.WeChat", Name = "微信", Category = "社交通讯", Description = "腾讯即时通讯", IsOpenSource = false, Homepage = "https://weixin.qq.com", IconUrl = "https://res.wx.qq.com/a/wx_fed/assets/res/NTI4MWU5.ico" },
        new SoftwareItem { Id = "Tencent.QQ.NT", Name = "QQ", Category = "社交通讯", Description = "QQ NT 新版", IsOpenSource = false, Homepage = "https://im.qq.com", IconUrl = "https://im.qq.com/favicon.ico" },
        new SoftwareItem { Id = "Alibaba.DingTalk.Mainland", Name = "钉钉", Category = "社交通讯", Description = "办公协同", IsOpenSource = false, Homepage = "https://www.dingtalk.com", IconUrl = "https://gw.alicdn.com/imgextra/i3/O1CN014ZbI6ZTEhdC0ttN2_!!6000000003783-2-tps-444-444.png" },
        new SoftwareItem { Id = "Tencent.TencentMeeting", Name = "腾讯会议", Category = "社交通讯", Description = "视频会议", IsOpenSource = false, Homepage = "https://meeting.tencent.com", IconUrl = "https://cdn.meeting.tencent.com/assets/next-website/logo128.png" },
        new SoftwareItem { Id = "Discord.Discord", Name = "Discord", Category = "社交通讯", Description = "语音与文字社区", IsOpenSource = false, Homepage = "https://discord.com", IconUrl = "https://cdn.prod.website-files.com/6257adef93867e50d84d30e2/6266bc493fb42d4e27bb8393_847541504914fd33810e70a0ea73177e.ico" },
        new SoftwareItem { Id = "Zoom.Zoom", Name = "Zoom", Category = "社交通讯", Description = "视频会议", IsOpenSource = false, Homepage = "https://zoom.us", IconUrl = "https://st1.zoom.us/homepage/20261124-1405/primary/favicon.ico" },
        new SoftwareItem { Id = "ByteDance.Feishu", Name = "飞书", Category = "社交通讯", Description = "办公协作与会议", IsOpenSource = false, Homepage = "https://www.feishu.cn", IconUrl = "https://p16-hera-overseas.larksuitecdn.com/tos-mya-i-lojyj5t9n9/c801a0760aef41dc9835bb36a61400eb.png~tplv-lojyj5t9n9-origin.image" },
        new SoftwareItem { Id = "Tencent.WeCom", Name = "企业微信", Category = "社交通讯", Description = "企业沟通与办公", IsOpenSource = false, Homepage = "https://work.weixin.qq.com", IconUrl = "https://wwcdn.weixin.qq.com/node/wwnl/wwnl/style/images/independent/favicon/favicon_48h$c976bd14.png" },
        new SoftwareItem { Id = "Ferdium.Ferdium", Name = "Ferdium", Category = "社交通讯", Description = "开源多账号聊天聚合", IsOpenSource = true, Homepage = "https://ferdium.org", IconUrl = "https://ferdium.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "Baidu.BaiduNetdisk", Name = "百度网盘", Category = "网盘下载", Description = "云存储", IsOpenSource = false, Homepage = "https://pan.baidu.com" },
        new SoftwareItem { Id = "SoftDeluxe.FreeDownloadManager", Name = "Free Download Manager", Category = "网盘下载", Description = "免费多线程下载器", IsOpenSource = false, Homepage = "https://www.freedownloadmanager.org", IconUrl = "https://www.freedownloadmanager.org/favicon.ico" },
        new SoftwareItem { Id = "monkeyWie.Gopeed", Name = "Gopeed", Category = "网盘下载", Description = "开源高速下载器（HTTP / BT / 磁力）", IsOpenSource = true, Homepage = "https://github.com/GopeedLab/gopeed", IconUrl = "https://github.com/GopeedLab.png?size=64" },
        new SoftwareItem { Id = "amir1376.ABDownloadManager", Name = "AB Download Manager", Category = "网盘下载", Description = "开源多线程下载器", IsOpenSource = true, Homepage = "https://github.com/amir1376/ab-download-manager" },
        new SoftwareItem { Id = "Transmission.Transmission", Name = "Transmission", Category = "网盘下载", Description = "开源轻量 BT 客户端", IsOpenSource = true, Homepage = "https://transmissionbt.com", IconUrl = "https://transmissionbt.com/assets/images/icons/1024.png" },
        new SoftwareItem { Id = "Alibaba.aDrive", Name = "阿里云盘", Category = "网盘下载", Description = "阿里云盘客户端", IsOpenSource = false, Homepage = "https://www.alipan.com", IconUrl = "https://img.alicdn.com/imgextra/i2/O1CN01DOYcs71v3B6bOemVM_!!6000000006116-2-tps-512-512.png" },
        new SoftwareItem { Id = "Nutstore.Nutstore", Name = "坚果云", Category = "网盘下载", Description = "文件同步与备份", IsOpenSource = false, Homepage = "https://www.jianguoyun.com", IconUrl = "https://www.jianguoyun.com/favicon.ico" },
        new SoftwareItem { Id = "Nextcloud.NextcloudDesktop", Name = "Nextcloud 客户端", Category = "网盘下载", Description = "开源私有云同步客户端", IsOpenSource = true, Homepage = "https://nextcloud.com", IconUrl = "https://github.com/nextcloud.png?size=64" },
        new SoftwareItem { Id = "HeroicGamesLauncher.HeroicGamesLauncher", Name = "Heroic 游戏启动器", Category = "游戏", Description = "开源 Epic / GOG 启动器", IsOpenSource = true, Homepage = "https://heroicgameslauncher.com", IconUrl = "https://heroicgameslauncher.com/favicon.ico" },
        new SoftwareItem { Id = "Playnite.Playnite", Name = "Playnite", Category = "游戏", Description = "开源游戏库管理", IsOpenSource = true, Homepage = "https://playnite.link", IconUrl = "https://playnite.link/favicon.ico" },
        new SoftwareItem { Id = "MoonlightGameStreamingProject.Moonlight", Name = "Moonlight", Category = "游戏", Description = "开源串流客户端", IsOpenSource = true, Homepage = "https://moonlight-stream.org", IconUrl = "https://moonlight-stream.org/images/touch/icons-180.png" },
        new SoftwareItem { Id = "LizardByte.Sunshine", Name = "Sunshine", Category = "游戏", Description = "开源串流主机端", IsOpenSource = true, Homepage = "https://app.lizardbyte.dev", IconUrl = "https://app.lizardbyte.dev/favicon.ico" },
        new SoftwareItem { Id = "Valve.Steam", Name = "Steam", Category = "游戏", Description = "游戏平台", IsOpenSource = false, Homepage = "https://store.steampowered.com", IconUrl = "https://store.steampowered.com/favicon.ico" },
        new SoftwareItem { Id = "EpicGames.EpicGamesLauncher", Name = "Epic 游戏平台", Category = "游戏", Description = "Epic 游戏商店启动器", IsOpenSource = false, Homepage = "https://store.epicgames.com", IconUrl = "https://github.com/EpicGames.png?size=64" },
        new SoftwareItem { Id = "Libretro.RetroArch", Name = "RetroArch", Category = "游戏", Description = "开源全能模拟器前端", IsOpenSource = true, Homepage = "https://www.retroarch.com", IconUrl = "https://github.com/libretro.png?size=64" },
        new SoftwareItem { Id = "PPSSPPTeam.PPSSPP", Name = "PPSSPP", Category = "游戏", Description = "开源 PSP 模拟器", IsOpenSource = true, Homepage = "https://www.ppsspp.org", IconUrl = "https://www.ppsspp.org/apple-touch-icon.png" },
        new SoftwareItem { Id = "DolphinEmulator.Dolphin", Name = "Dolphin", Category = "游戏", Description = "开源 GameCube / Wii 模拟器", IsOpenSource = true, Homepage = "https://dolphin-emu.org", IconUrl = "https://github.com/dolphin-emu.png?size=64" },
        new SoftwareItem { Id = "PrismLauncher.PrismLauncher", Name = "Prism Launcher", Category = "游戏", Description = "开源 Minecraft 多实例启动器", IsOpenSource = true, Homepage = "https://prismlauncher.org", IconUrl = "https://prismlauncher.org/img/favicon.png" },
        new SoftwareItem { Id = "Microsoft.DotNet.DesktopRuntime.8", Name = ".NET 8 桌面运行时", Category = "系统必备", Description = "运行 .NET 桌面程序", IsOpenSource = true, Homepage = "https://dotnet.microsoft.com", IconUrl = "https://dotnet.microsoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "Microsoft.VCRedist.2015+.x64", Name = "VC++ 运行库（x64）", Category = "系统必备", Description = "多数软件和游戏需要", IsOpenSource = false, Homepage = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist", IconUrl = "https://learn.microsoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "Microsoft.VCRedist.2015+.x86", Name = "VC++ 运行库（x86）", Category = "系统必备", Description = "32 位程序和老游戏需要", IsOpenSource = false, Homepage = "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist", IconUrl = "https://learn.microsoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "Microsoft.DotNet.DesktopRuntime.9", Name = ".NET 9 桌面运行时", Category = "系统必备", Description = "部分新软件需要", IsOpenSource = true, Homepage = "https://dotnet.microsoft.com", IconUrl = "https://dotnet.microsoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "Microsoft.DirectX", Name = "DirectX 最终用户运行时", Category = "系统必备", Description = "老游戏需要的 DirectX 9 组件（d3dx9 等）", IsOpenSource = false, Homepage = "https://www.microsoft.com/download/details.aspx?id=35", IconUrl = "https://www.microsoft.com/favicon.ico?v2" },
        new SoftwareItem { Id = "Microsoft.EdgeWebView2Runtime", Name = "WebView2 运行时", Category = "系统必备", Description = "很多新软件的界面依赖它", IsOpenSource = false, Homepage = "https://developer.microsoft.com/microsoft-edge/webview2/", IconUrl = "https://developer.microsoft.com/apple-touch-icon.png" },
        new SoftwareItem { Id = "Rime.Weasel", Name = "小狼毫输入法（Rime）", Category = "输入法", Description = "开源中州韵输入法引擎", IsOpenSource = true, Homepage = "https://rime.im", IconUrl = "https://rime.im/favicon.png" },
        new SoftwareItem { Id = "Sogou.SogouInput", Name = "搜狗输入法", Category = "输入法", Description = "拼音输入法", IsOpenSource = false, Homepage = "https://pinyin.sogou.com", IconUrl = "https://ife.gtimg.com/build/client/fromcc/official-website/assets/favicon_8dbb2ea.ico" },
        new SoftwareItem { Id = "Sandboxie.Plus", Name = "Sandboxie Plus", Category = "安全隐私", Description = "开源沙盘，隔离运行可疑程序", IsOpenSource = true, Homepage = "https://github.com/sandboxie-plus/Sandboxie", IconUrl = "https://github.com/sandboxie-plus.png?size=64" },
        new SoftwareItem { Id = "Henry++.simplewall", Name = "simplewall", Category = "安全隐私", Description = "开源防火墙规则管理", IsOpenSource = true, Homepage = "https://github.com/henrypp/simplewall" },
        new SoftwareItem { Id = "Cryptomator.Cryptomator", Name = "Cryptomator", Category = "安全隐私", Description = "开源云盘文件加密", IsOpenSource = true, Homepage = "https://cryptomator.org", IconUrl = "https://cryptomator.org/favicon.ico" },
        new SoftwareItem { Id = "DominikReichl.KeePass", Name = "KeePass", Category = "安全隐私", Description = "经典开源密码管理器", IsOpenSource = true, Homepage = "https://keepass.info", IconUrl = "https://keepass.info/favicon.ico" },
        new SoftwareItem { Id = "GnuPG.Gpg4win", Name = "Gpg4win", Category = "安全隐私", Description = "开源文件与邮件加密、签名", IsOpenSource = true, Homepage = "https://www.gpg4win.org", IconUrl = "https://www.gpg4win.org/favicon.png" },
        new SoftwareItem { Id = "Malwarebytes.Malwarebytes", Name = "Malwarebytes", Category = "安全隐私", Description = "恶意软件扫描（免费版）", IsOpenSource = false, Homepage = "https://www.malwarebytes.com", IconUrl = "https://www.malwarebytes.com/wp-content/uploads/sites/2/2026/10/app.png?w=180" },
    };

    private static string? _wingetPath;

    /// <summary>清除缓存的 winget 路径（安装 / 移除 winget 后重新查找）。</summary>
    public static void ResetCache() => _wingetPath = null;

    /// <summary>winget 安装或移除后触发（在界面线程），装机必备与软件更新页据此重新检测。</summary>
    public static event Action? AvailabilityChanged;

    public static void RaiseAvailabilityChanged() => YiWeiPCToolbox.Shell.RunOnUi(() => AvailabilityChanged?.Invoke());

    /// <summary>
    /// v1.11.0：优先用 <see cref="WingetLocator"/> 的检测结果（实测「winget --version」能跑通的路径）；
    /// 还没检测完时按旧办法快速看一下文件是否存在，并在后台开始检测。检测结论是「不可用」时返回 null。
    /// </summary>
    public static string? FindWinget()
    {
        var st = WingetLocator.Current;
        if (st.State != WingetState.Unknown) return st.Ready ? st.Path : null;
        _ = WingetLocator.DetectAsync();
        if (_wingetPath != null) return _wingetPath;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var c in WingetLocator.QuickCandidates(Environment.GetEnvironmentVariable("PATH"), local, null))
        {
            try { if (File.Exists(c)) return _wingetPath = c; } catch { }
        }
        return null;
    }

    public static bool IsAvailable => FindWinget() != null;

    /// <summary>
    /// 找不到 winget 时给用户的提示。v1.7.1 起：系统版本 ≥ 1809 时可以用本程序「安装官方 winget」
    /// （从微软官方 GitHub 下载并校验）；低于 1809 如实说明不支持。
    /// </summary>
    public static string MissingHint => !WingetInstaller.IsSupported
        ? WingetInstaller.UnsupportedText
        : WingetLocator.Current.State is WingetState.NotRegistered or WingetState.Broken
            ? WingetLocator.Current.Detail
        : SystemActions.IsLtsc
            ? "当前是 LTSC 版系统，没有 Microsoft Store，所以默认没有 winget。可以点「安装官方 winget」，从微软官方 GitHub（microsoft/winget-cli）下载最新正式版并校验后安装（约 300 MB，需要能访问 GitHub）。"
            : "可以点「安装官方 winget」从微软官方 GitHub 下载安装，或在 Microsoft Store 安装 / 更新「应用安装程序（App Installer）」，装好后点「重新检测」。";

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

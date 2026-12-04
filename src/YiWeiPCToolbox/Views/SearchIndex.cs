using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Tweaks;
using YiWeiPCToolbox.Views.Pages;

namespace YiWeiPCToolbox.Views;

public sealed class SearchItem
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public string Glyph { get; init; } = Glyphs.Search;
    public string Extra { get; init; } = "";
    public required Action Execute { get; init; }

    private string? _initials;
    public string Initials => _initials ??= Pinyin.Initials(Title);

    public override string ToString() => Title;
}

/// <summary>全局搜索索引：设置项、页面、工具、服务、软件……支持中文、英文与拼音首字母。</summary>
public static class SearchIndex
{
    private static List<SearchItem>? _items;

    public static IReadOnlyList<SearchItem> Items => _items ??= Build();

    private static List<SearchItem> Build()
    {
        var list = new List<SearchItem>();
        var pageOf = new Dictionary<TweakCategory, Type>
        {
            [TweakCategory.Explorer] = typeof(ExplorerPage),
            [TweakCategory.Taskbar] = typeof(TaskbarPage),
            [TweakCategory.Appearance] = typeof(AppearancePage),
            [TweakCategory.Privacy] = typeof(PrivacyPage),
            [TweakCategory.System] = typeof(SystemPage),
            [TweakCategory.Update] = typeof(UpdatePage),
            [TweakCategory.Performance] = typeof(PerformancePage),
            [TweakCategory.Defender] = typeof(DefenderPage),
        };

        foreach (var t in TweakCatalog.All)
        {
            var page = pageOf[t.Category];
            list.Add(new SearchItem
            {
                Title = t.Title, Subtitle = $"{t.CategoryInfo.Title} · {t.Description}", Glyph = t.Glyph,
                Extra = string.Join(" ", t.Keywords) + " " + t.Id,
                Execute = () => Shell.Navigate(page, t.Id),
            });
        }

        (string Title, string Glyph, Type Page, string Extra)[] pages =
        {
            ("首页", Glyphs.Home, typeof(DashboardPage), "系统概览 仪表盘 cpu 内存 显卡 激活"),
            ("功能大全", Glyphs.AllApps, typeof(AllToolsPage), "全部功能 所有工具 功能列表"),
            ("工具中心", Glyphs.Repair, typeof(ToolCenterPage), "快速修复 一键修复 网络修复 打印机 热点 定时关机 运行库 蓝屏分析 主机信息 序列号"),
            ("图标修复", Glyphs.Personalize, typeof(IconRepairPage), "白图标 图标缓存 快捷方式 小箭头 桌面图标 此电脑 回收站 图标间距 iconcache"),
            ("一键体检", Glyphs.Health, typeof(HealthCheckPage), "体检 评分 一键修复 健康 安全检查"),
            ("公文字体", Glyphs.Edit, typeof(GovFontsPage), "公文 字体 方正小标宋 仿宋_GB2312 楷体_GB2312 黑体 宋体 党政 红头文件 安装字体"),
            ("应用兼容性与显卡", Glyphs.Display, typeof(AppCompatPage), "DPI 模糊 高分屏 缩放 兼容模式 以管理员运行 全屏优化 独显 集显 显卡 GPU"),
            ("顽固杀软卸载", Glyphs.Shield, typeof(AvRemovalPage), "杀毒软件 卸载 McAfee 迈克菲 诺顿 Norton 卡巴斯基 Avast ESET MCPR 卸不掉"),
            ("U 盘启动盘", Glyphs.Download, typeof(BootUsbPage), "U盘 启动盘 Ventoy 装系统 重装系统 ISO 镜像 PE"),
            ("磁盘分区一览", Glyphs.HardDrive, typeof(DiskPartitionsPage), "分区 GPT MBR 4K对齐 对齐 文件系统 磁盘管理 DiskGenius"),
            ("软件更新", Glyphs.Sync, typeof(SoftwareUpdatePage), "软件 升级 新版本 winget upgrade 更新检测 版本"),
            ("驱动检测与更新", Glyphs.Devices, typeof(DriverPage), "驱动 驱动更新 设备管理器 问题设备 黄色感叹号 显卡驱动 网卡驱动 声卡"),
            ("壁纸", Glyphs.Personalize, typeof(WallpaperPage), "壁纸 桌面背景 锁屏 4k 必应 每日一图 mac 苹果 风景 星空"),
            ("任务栏透明", Glyphs.Color, typeof(TaskbarEffectPage), "透明 亚克力 毛玻璃 translucenttb taskbar"),
            ("软件卸载", Glyphs.Delete, typeof(UninstallPage), "卸载 残留 强制删除 uninstall 程序和功能"),
            ("系统维护", Glyphs.Repair, typeof(MaintenancePage), "dism sfc winsxs 组件存储 驱动 备份 更新 休眠 虚拟内存 页面文件"),
            ("弹窗与广告", Glyphs.Megaphone, typeof(AdBlockPage), "广告 弹窗 推荐 通知 默认浏览器 拦截"),
            ("硬盘健康", Glyphs.HardDrive, typeof(DisksPage), "硬盘 smart 健康 温度 分区 通电时间 磁盘与分区 坏道"),
            ("空间分析", Glyphs.Sort, typeof(SpaceAnalyzerPage), "大文件 文件夹大小 占用 c盘满了"),
            ("重复文件", Glyphs.Copy, typeof(DuplicatesPage), "重复 相同文件 查重"),
            ("文件粉碎", Glyphs.Delete, typeof(ShredderPage), "粉碎 彻底删除 shred"),
            ("连接监控", Glyphs.Link, typeof(NetMonitorPage), "网络连接 端口 netstat 流量 进程联网"),
            ("测速与 IP 检测", Glyphs.Speed, typeof(NetTestPage), "测速 网速 ping 延迟 ip 纯净度 代理 chatgpt 连通性"),
            ("硬件信息", Glyphs.Cpu, typeof(HardwarePage), "cpu 显卡 内存条 主板 温度 电池 bios"),
            ("电池健康", Glyphs.Battery, typeof(BatteryPage), "电池 损耗 健康度 循环次数 容量 batteryreport powercfg 笔记本"),
            ("蓝屏与异常关机", Glyphs.Warning, typeof(CrashLogPage), "蓝屏 bsod 死机 重启 意外关机 事件 41 minidump 转储 停止代码"),
            ("空文件夹清理", Glyphs.Folder, typeof(EmptyFoldersPage), "空文件夹 空目录 清理 empty folder"),
            ("睡眠与唤醒", Glyphs.Clock, typeof(SleepDiagPage), "睡眠 休眠 唤醒 不能睡眠 自动开机 powercfg requests lastwake"),
            ("屏幕与键盘检测", Glyphs.Display, typeof(DeviceTestPage), "坏点 亮点 漏光 屏幕检测 键盘检测 按键 测试"),
            ("病毒查杀", Glyphs.Shield, typeof(VirusScanPage), "杀毒 病毒 木马 扫描 查杀 defender 全盘扫描 快速扫描 病毒库 威胁"),
            ("系统劫持检测", Glyphs.Shield, typeof(HijackCheckPage), "劫持 主页被改 快捷方式 网址 ifeo 映像劫持 winlogon 代理 hosts 篡改"),
            ("隐私使用记录", Glyphs.Lock, typeof(PrivacyUsagePage), "摄像头 麦克风 位置 偷拍 录音 权限 使用记录"),
            ("激活助手", Glyphs.Permissions, typeof(ActivationPage), "激活 windows 激活 产品密钥 序列号 数字许可证 slmgr 正版"),
            ("C 盘瘦身", Glyphs.HardDrive, typeof(SlimPage), "c盘 瘦身 windows.old 休眠文件 hiberfil 保留存储 compactos 系统压缩 着色器缓存 c盘满了"),
            ("隐私痕迹清理", Glyphs.Lock, typeof(PrivacyCleanPage), "痕迹 最近打开 运行记录 搜索记录 剪贴板 历史 隐私清理"),
            ("用户文件夹迁移", Glyphs.Folder, typeof(FolderMovePage), "桌面 文档 下载 图片 迁移 搬家 移到d盘 改位置"),
            ("开机时间分析", Glyphs.Clock, typeof(BootTimePage), "开机 开机慢 开机时间 启动时间 开机速度 拖慢"),
            ("断网诊断", Glyphs.Network, typeof(NetDiagPage), "断网 上不了网 网络诊断 无法上网 dns 网关 断网急救"),
            ("文件解锁", Glyphs.Lock, typeof(FileUnlockPage), "解锁 文件被占用 删不掉 无法删除 正在使用 占用 locksmith"),
            ("Wi-Fi 密码与信号", Glyphs.Wifi, typeof(WifiPage), "wifi 密码 无线 信号 查看wifi密码 附近网络"),
            ("磁盘测速", Glyphs.SpeedHigh, typeof(DiskBenchPage), "测速 硬盘速度 ssd u盘 读写速度 跑分 4k"),
            ("资源管理器", Glyphs.Folder, typeof(ExplorerPage), "explorer"),
            ("任务栏与开始", Glyphs.TaskView, typeof(TaskbarPage), "taskbar start"),
            ("外观", Glyphs.Personalize, typeof(AppearancePage), "主题 深色"),
            ("右键菜单管理", Glyphs.BulletedList, typeof(ContextMenuPage), "context menu shellex"),
            ("隐私与通知", Glyphs.Lock, typeof(PrivacyPage), "privacy"),
            ("Microsoft Defender", Glyphs.Shield, typeof(DefenderPage), "杀毒 安全中心"),
            ("系统与电源", Glyphs.Settings, typeof(SystemPage), "power"),
            ("Windows 更新", Glyphs.Sync, typeof(UpdatePage), "update"),
            ("游戏与性能", Glyphs.Game, typeof(PerformancePage), "game performance"),
            ("启动项管理", Glyphs.PowerButton, typeof(StartupPage), "开机启动 自启动 startup run 延迟启动 数字签名 第三方服务 开机计划任务"),
            ("服务优化", Glyphs.Manage, typeof(ServicesPage), "services"),
            ("系统管理器", Glyphs.Manage, typeof(SystemManagerPage), "进程 结束进程 任务管理器 服务 services.msc 计划任务 taskschd 环境变量 path java_home 数字签名"),
            ("预装应用卸载", Glyphs.Package, typeof(AppsPage), "appx uwp 卸载 自带应用"),
            ("装机必备", Glyphs.Shop, typeof(SoftwarePage), "常用软件 winget 安装软件 开源软件 更新软件"),
            ("磁盘清理", Glyphs.Broom, typeof(CleanupPage), "垃圾 清理 c盘 空间 着色器缓存 日志 cbs 内核报告 livekernelreports 远程桌面缓存 dism++"),
            ("网络设置", Glyphs.Network, typeof(NetworkPage), "dns hosts winsock"),
            ("常用工具", Glyphs.Repair, typeof(ToolboxPage), "工具箱 tools"),
            ("操作历史", Glyphs.History, typeof(HistoryPage), "撤销 回滚 日志 log"),
            ("设置与关于", Glyphs.Settings, typeof(SettingsPage), "主题 更新 导出 导入 配置 许可"),
        };
        foreach (var p in pages)
            list.Add(new SearchItem { Title = p.Title, Subtitle = "页面", Glyph = p.Glyph, Extra = p.Extra, Execute = () => Shell.Navigate(p.Page) });

        foreach (var t in QuickToolCatalog.All)
            list.Add(new SearchItem { Title = t.Title, Subtitle = $"工具中心 · {t.Desc}", Glyph = Glyphs.Repair, Extra = t.Category + " " + t.Id, Execute = () => Shell.Navigate(typeof(ToolCenterPage), t.Id) });

        foreach (var tool in ToolboxService.SystemTools.Concat(ToolboxService.SpecialFolders))
            list.Add(new SearchItem { Title = tool.Title, Subtitle = $"{tool.Group} · {tool.Description}", Glyph = tool.Glyph, Extra = tool.Description, Execute = tool.Open });

        foreach (var s in ServiceOptimizer.Catalog)
            list.Add(new SearchItem { Title = s.Title, Subtitle = "服务优化 · " + s.Name, Glyph = Glyphs.Manage, Extra = s.Name, Execute = () => Shell.Navigate(typeof(ServicesPage), s.Name) });

        foreach (var sw in WingetService.Catalog)
            list.Add(new SearchItem { Title = sw.Name, Subtitle = "装机必备 · " + sw.Description, Glyph = Glyphs.Download, Extra = sw.Id, Execute = () => Shell.Navigate(typeof(SoftwarePage), sw.Id) });

        list.Add(new SearchItem { Title = "推荐方案（一键优化）", Subtitle = "只包含安全项，先显示对比清单", Glyph = Glyphs.Lightbulb, Extra = "优化 推荐", Execute = () => _ = Shell.ApplyRecommendedAsync() });
        list.Add(new SearchItem { Title = "创建系统还原点", Subtitle = "修改前的完整系统备份", Glyph = Glyphs.UpdateRestore, Extra = "备份 还原", Execute = () => _ = Shell.CreateRestorePointAsync() });
        list.Add(new SearchItem { Title = "刷新 DNS 缓存", Subtitle = "网络工具 · 清除 DNS（域名解析）缓存", Glyph = Glyphs.Network, Extra = "flushdns", Execute = () => Shell.Navigate(typeof(NetworkPage)) });
        list.Add(new SearchItem { Title = "编辑 hosts 文件", Subtitle = "网络工具 · 以管理员身份用记事本打开", Glyph = Glyphs.Edit, Extra = "hosts", Execute = () => Shell.Navigate(typeof(NetworkPage), "hosts") });
        list.Add(new SearchItem { Title = "浏览器强制深色网页", Subtitle = "工具箱 · Edge / Chrome flags 指引", Glyph = Glyphs.Brightness, Extra = "dark mode flags 夜间", Execute = () => Shell.Navigate(typeof(ToolboxPage), "darkweb") });
        return list;
    }

    public static IEnumerable<SearchItem> Query(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Enumerable.Empty<SearchItem>();
        var q = text.Trim();
        var ql = q.ToLowerInvariant().Replace(" ", "");
        var ascii = ql.All(c => c < 0x80);
        return Items
            .Select(i =>
            {
                double score = 0;
                if (i.Title.Contains(q, StringComparison.OrdinalIgnoreCase)) score = i.Title.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 10 : 8;
                else if (ascii && i.Initials.StartsWith(ql, StringComparison.Ordinal)) score = 7;
                else if (ascii && i.Initials.Contains(ql, StringComparison.Ordinal)) score = 5;
                else if (i.Extra.Contains(q, StringComparison.OrdinalIgnoreCase)) score = 4;
                else if (i.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase)) score = 2;
                return (i, score);
            })
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .ThenBy(x => x.i.Title.Length)
            .Select(x => x.i);
    }
}

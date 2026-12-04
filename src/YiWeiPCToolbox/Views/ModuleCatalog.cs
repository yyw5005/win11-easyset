using Wpf.Ui.Controls;
using YiWeiPCToolbox.Views.Pages;

namespace YiWeiPCToolbox.Views;

/// <summary>模块里的一个页面。</summary>
public sealed record ModulePage(string Title, SymbolRegular Icon, Type Page, string Desc = "");

/// <summary>
/// 顶部大模块。布局参考常见电脑管家类软件的信息结构（顶部横排几个大模块、选中高亮），
/// 名称、图标、配色、文案均为本程序原创。
/// SubNav = true：模块内左侧显示二级导航；false：没有二级导航，非首页的页面显示「返回」条。
/// </summary>
public sealed record AppModule(string Key, string Title, SymbolRegular Icon, bool SubNav, ModulePage[] Pages);

public static class ModuleCatalog
{
    public static readonly AppModule[] Modules =
    {
        new("home", "首页", SymbolRegular.Home24, false, new ModulePage[]
        {
            new("首页", SymbolRegular.Home24, typeof(DashboardPage), "体检得分、实时状态与快捷入口"),
            new("一键体检", SymbolRegular.HeartPulse24, typeof(HealthCheckPage), "按公开规则打分并一键修复"),
        }),
        new("security", "安全防护", SymbolRegular.ShieldCheckmark24, true, new ModulePage[]
        {
            new("病毒查杀", SymbolRegular.ShieldTask24, typeof(VirusScanPage), "调用 Microsoft Defender 快速 / 全盘扫描"),
            new("劫持检测", SymbolRegular.ShieldError24, typeof(HijackCheckPage), "快捷方式网址、映像劫持、代理、hosts"),
            new("安全中心", SymbolRegular.ShieldCheckmark24, typeof(DefenderPage), "Microsoft Defender 状态与设置"),
            new("隐私与通知", SymbolRegular.LockClosed24, typeof(PrivacyPage), "关闭广告 ID、遥测与推荐"),
            new("隐私使用记录", SymbolRegular.Camera24, typeof(PrivacyUsagePage), "谁用过摄像头、麦克风和位置"),
            new("弹窗与广告", SymbolRegular.Megaphone24, typeof(AdBlockPage), "拦截系统推荐、弹窗与通知广告"),
            new("连接监控", SymbolRegular.PlugConnected24, typeof(NetMonitorPage), "哪些程序正在联网"),
            new("Windows 更新", SymbolRegular.ArrowSync24, typeof(UpdatePage), "更新策略、暂停与重启设置"),
            new("顽固杀软卸载", SymbolRegular.ShieldDismiss24, typeof(AvRemovalPage), "卸不干净的杀毒软件用官方工具清除"),
        }),
        new("clean", "电脑清理", SymbolRegular.Broom24, true, new ModulePage[]
        {
            new("垃圾清理", SymbolRegular.Broom24, typeof(CleanupPage), "临时文件、更新缓存、回收站"),
            new("C 盘瘦身", SymbolRegular.HardDrive20, typeof(SlimPage), "旧系统、休眠文件、保留存储、系统压缩"),
            new("隐私痕迹", SymbolRegular.EyeOff24, typeof(PrivacyCleanPage), "最近文件、运行与搜索记录"),
            new("用户文件夹迁移", SymbolRegular.FolderArrowRight24, typeof(FolderMovePage), "桌面、文档、下载搬到其他盘"),
            new("空间分析", SymbolRegular.DataPie24, typeof(SpaceAnalyzerPage), "找出占空间的大文件夹"),
            new("重复文件", SymbolRegular.DocumentCopy24, typeof(DuplicatesPage), "按内容查找重复文件"),
            new("空文件夹", SymbolRegular.FolderProhibited24, typeof(EmptyFoldersPage), "清理没有内容的文件夹"),
            new("文件粉碎", SymbolRegular.DeleteDismiss24, typeof(ShredderPage), "彻底删除，无法恢复"),
        }),
        new("repair", "系统修复", SymbolRegular.Wrench24, true, new ModulePage[]
        {
            new("系统维护", SymbolRegular.Wrench24, typeof(MaintenancePage), "DISM / SFC、组件清理、补丁与虚拟内存"),
            new("工具中心", SymbolRegular.Toolbox24, typeof(ToolCenterPage), "网络、打印机、运行库等常见问题一键修复"),
            new("图标修复", SymbolRegular.Image24, typeof(IconRepairPage), "图标缓存、白图标、快捷方式与桌面图标"),
            new("应用兼容性与显卡", SymbolRegular.WindowWrench24, typeof(AppCompatPage), "界面模糊、老程序打不开、游戏用独显"),
            new("驱动检测与更新", SymbolRegular.DeveloperBoard24, typeof(DriverPage), "问题设备与 Windows 更新驱动"),
            new("蓝屏与异常关机", SymbolRegular.ErrorCircle24, typeof(CrashLogPage), "蓝屏记录与转储文件分析"),
            new("网络修复与设置", SymbolRegular.Globe24, typeof(NetworkPage), "DNS、网络重置、hosts"),
            new("断网诊断", SymbolRegular.PlugDisconnected24, typeof(NetDiagPage), "一步步找出断网原因并修复"),
            new("睡眠与唤醒", SymbolRegular.WeatherMoon24, typeof(SleepDiagPage), "不能睡眠、自动唤醒排查"),
            new("激活助手", SymbolRegular.Key24, typeof(ActivationPage), "激活状态、正版密钥、数字许可证"),
            new("操作历史", SymbolRegular.History24, typeof(HistoryPage), "查看并撤销本程序做过的修改"),
        }),
        new("speed", "优化加速", SymbolRegular.Rocket24, true, new ModulePage[]
        {
            new("游戏与性能", SymbolRegular.Games24, typeof(PerformancePage), "游戏模式、GPU 计划、视觉效果"),
            new("启动项", SymbolRegular.Rocket24, typeof(StartupPage), "加快开机速度"),
            new("开机时间分析", SymbolRegular.Timer24, typeof(BootTimePage), "每次开机用时与拖慢开机的项目"),
            new("服务优化", SymbolRegular.WrenchSettings24, typeof(ServicesPage), "按需关闭不常用的服务"),
            new("系统管理器", SymbolRegular.TaskListSquareLtr24, typeof(SystemManagerPage), "进程、全部服务、计划任务、环境变量"),
            new("系统与电源", SymbolRegular.Power24, typeof(SystemPage), "电源计划、快速启动、休眠"),
            new("资源管理器", SymbolRegular.FolderOpen24, typeof(ExplorerPage), "扩展名、隐藏文件、经典右键"),
            new("右键菜单", SymbolRegular.TextBulletListSquare24, typeof(ContextMenuPage), "管理右键菜单项"),
            new("测速与 IP 检测", SymbolRegular.Gauge24, typeof(NetTestPage), "网速、延迟、IP 纯净度"),
        }),
        new("personal", "个性设置", SymbolRegular.PaintBrush24, true, new ModulePage[]
        {
            new("壁纸", SymbolRegular.ImageMultiple24, typeof(WallpaperPage), "4K 壁纸与每日自动更换"),
            new("外观", SymbolRegular.PaintBrush24, typeof(AppearancePage), "深色模式、透明效果、护眼色"),
            new("任务栏与开始", SymbolRegular.PanelBottom20, typeof(TaskbarPage), "对齐方式、按钮、开始菜单"),
            new("任务栏透明", SymbolRegular.ColorBackground24, typeof(TaskbarEffectPage), "透明 / 毛玻璃任务栏"),
        }),
        new("software", "软件管家", SymbolRegular.AppsAddIn24, true, new ModulePage[]
        {
            new("软件更新", SymbolRegular.ArrowCircleUp24, typeof(SoftwareUpdatePage), "检查已安装软件的新版本"),
            new("软件卸载", SymbolRegular.Delete24, typeof(UninstallPage), "卸载并清理残留"),
            new("装机必备", SymbolRegular.AppsAddIn24, typeof(SoftwarePage), "一键安装常用开源软件"),
            new("预装应用", SymbolRegular.Apps24, typeof(AppsPage), "卸载系统自带的推广应用"),
        }),
        new("all", "功能大全", SymbolRegular.GridDots24, false, new ModulePage[]
        {
            new("功能大全", SymbolRegular.GridDots24, typeof(AllToolsPage), "全部功能一览"),
            new("硬件信息", SymbolRegular.DesktopPulse24, typeof(HardwarePage), "处理器、显卡、内存、主板"),
            new("电池健康", SymbolRegular.Battery524, typeof(BatteryPage), "电池损耗与循环次数"),
            new("屏幕与键盘检测", SymbolRegular.Keyboard24, typeof(DeviceTestPage), "坏点、漏光、按键检测"),
            new("硬盘健康", SymbolRegular.HardDrive24, typeof(DisksPage), "SMART 健康、温度、通电时间、读写错误（只读）"),
            new("磁盘测速", SymbolRegular.TopSpeed24, typeof(DiskBenchPage), "硬盘、U 盘真实读写速度"),
            new("磁盘分区一览", SymbolRegular.Storage24, typeof(DiskPartitionsPage), "分区表、文件系统、4K 对齐（只读）"),
            new("U 盘启动盘", SymbolRegular.UsbStick24, typeof(BootUsbPage), "用 Ventoy 制作装系统 U 盘"),
            new("公文字体", SymbolRegular.TextFont24, typeof(GovFontsPage), "方正小标宋、仿宋_GB2312 等检测与安装"),
            new("文件解锁", SymbolRegular.LockOpen24, typeof(FileUnlockPage), "找出占用文件的程序"),
            new("Wi-Fi 密码与信号", SymbolRegular.Wifi124, typeof(WifiPage), "已保存密码、附近网络信号"),
            new("常用工具", SymbolRegular.Toolbox24, typeof(ToolboxPage), "系统自带工具与特殊文件夹入口"),
            new("设置", SymbolRegular.Settings24, typeof(SettingsPage), "主题、更新、托盘、配置导入导出"),
        }),
    };

    public static (AppModule Module, ModulePage Page)? Find(Type pageType)
    {
        foreach (var m in Modules)
            foreach (var p in m.Pages)
                if (p.Page == pageType) return (m, p);
        return null;
    }
}

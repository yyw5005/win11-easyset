using YiWeiPCToolbox.Core;

namespace YiWeiPCToolbox.Services;

public sealed record ToolEntry(string Title, string Description, string Glyph, string Target, string? Args = null, string Group = "系统工具")
{
    public string SearchInitials { get; } = Pinyin.Initials(Title);
    public void Open() => ProcessRunner.ShellOpen(Target, Args);
}

/// <summary>工具箱数据：系统管理工具、特殊文件夹。</summary>
public static class ToolboxService
{
    public static readonly IReadOnlyList<ToolEntry> SystemTools = new[]
    {
        new ToolEntry("注册表编辑器", "regedit", Glyphs.Code, "regedit.exe"),
        new ToolEntry("本地组策略", "gpedit.msc（家庭版没有）", Glyphs.Permissions, "gpedit.msc"),
        new ToolEntry("服务", "services.msc", Glyphs.Manage, "services.msc"),
        new ToolEntry("设备管理器", "devmgmt.msc", Glyphs.Devices, "devmgmt.msc"),
        new ToolEntry("磁盘管理", "diskmgmt.msc", Glyphs.HardDrive, "diskmgmt.msc"),
        new ToolEntry("计算机管理", "compmgmt.msc", Glyphs.Settings, "compmgmt.msc"),
        new ToolEntry("系统配置", "msconfig", Glyphs.Settings, "msconfig.exe"),
        new ToolEntry("任务计划程序", "taskschd.msc", Glyphs.Clock, "taskschd.msc"),
        new ToolEntry("事件查看器", "eventvwr.msc", Glyphs.Warning, "eventvwr.msc"),
        new ToolEntry("环境变量", "编辑系统环境变量", Glyphs.Code, "rundll32.exe", "sysdm.cpl,EditEnvironmentVariables"),
        new ToolEntry("系统属性（高级）", "性能、虚拟内存、启动与故障恢复", Glyphs.Info, "SystemPropertiesAdvanced.exe"),
        new ToolEntry("系统保护 / 还原", "创建或使用系统还原点", Glyphs.UpdateRestore, "SystemPropertiesProtection.exe"),
        new ToolEntry("证书管理", "certmgr.msc", Glyphs.Fingerprint, "certmgr.msc"),
        new ToolEntry("任务管理器", "taskmgr", Glyphs.Diagnostic, "taskmgr.exe"),
        new ToolEntry("资源监视器", "resmon", Glyphs.Diagnostic, "resmon.exe"),
        new ToolEntry("性能监视器", "perfmon", Glyphs.SpeedHigh, "perfmon.exe"),
        new ToolEntry("系统信息", "msinfo32", Glyphs.Info, "msinfo32.exe"),
        new ToolEntry("DirectX 诊断", "dxdiag", Glyphs.Display, "dxdiag.exe"),
        new ToolEntry("控制面板", "control", Glyphs.Settings, "control.exe"),
        new ToolEntry("程序和功能", "appwiz.cpl", Glyphs.AllApps, "appwiz.cpl"),
        new ToolEntry("网络连接", "ncpa.cpl", Glyphs.Network, "ncpa.cpl"),
        new ToolEntry("电源选项", "powercfg.cpl", Glyphs.LightningBolt, "powercfg.cpl"),
        new ToolEntry("磁盘清理（系统）", "cleanmgr", Glyphs.Broom, "cleanmgr.exe"),
        new ToolEntry("本地用户和组", "lusrmgr.msc（家庭版没有）", Glyphs.People, "lusrmgr.msc"),
        new ToolEntry("屏幕键盘", "osk", Glyphs.Emoji, "osk.exe"),
        new ToolEntry("上帝模式", "所有控制面板设置一览", Glyphs.Tiles, "explorer.exe", "shell:::{ED7BA470-8E54-465E-825C-99712043E01C}"),
        new ToolEntry("命令提示符（管理员）", "cmd", Glyphs.CommandPrompt, "cmd.exe"),
        new ToolEntry("PowerShell（管理员）", "powershell", Glyphs.CommandPrompt, "powershell.exe"),
        new ToolEntry("Windows 版本", "winver", Glyphs.Info, "winver.exe"),
    };

    public static readonly IReadOnlyList<ToolEntry> SpecialFolders = new[]
    {
        new ToolEntry("启动文件夹", "shell:startup（当前用户开机启动）", Glyphs.StartPoint, "explorer.exe", "shell:startup", "特殊文件夹"),
        new ToolEntry("所有用户启动", "shell:common startup", Glyphs.StartPoint, "explorer.exe", "\"shell:common startup\"", "特殊文件夹"),
        new ToolEntry("发送到", "shell:sendto（管理右键「发送到」）", Glyphs.Go, "explorer.exe", "shell:sendto", "特殊文件夹"),
        new ToolEntry("字体", "shell:fonts", Glyphs.Edit, "explorer.exe", "shell:fonts", "特殊文件夹"),
        new ToolEntry("开始菜单程序", "shell:programs", Glyphs.AllApps, "explorer.exe", "shell:programs", "特殊文件夹"),
        new ToolEntry("所有用户开始菜单", "shell:common programs", Glyphs.AllApps, "explorer.exe", "\"shell:common programs\"", "特殊文件夹"),
        new ToolEntry("已安装的应用", "shell:appsfolder", Glyphs.Package, "explorer.exe", "shell:appsfolder", "特殊文件夹"),
        new ToolEntry("最近使用的文件", "shell:recent", Glyphs.Clock, "explorer.exe", "shell:recent", "特殊文件夹"),
        new ToolEntry("收藏夹", "shell:favorites", Glyphs.Pin, "explorer.exe", "shell:favorites", "特殊文件夹"),
        new ToolEntry("新建模板", "shell:templates", Glyphs.Library, "explorer.exe", "shell:templates", "特殊文件夹"),
        new ToolEntry("任务栏固定项", "shell:Quick Launch\\User Pinned\\TaskBar", Glyphs.Pin, "explorer.exe", "\"shell:Quick Launch\\User Pinned\\TaskBar\"", "特殊文件夹"),
        new ToolEntry("AppData\\Roaming", "%AppData%", Glyphs.Folder, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), null, "特殊文件夹"),
        new ToolEntry("AppData\\Local", "%LocalAppData%", Glyphs.Folder, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), null, "特殊文件夹"),
        new ToolEntry("临时文件夹", "%Temp%", Glyphs.Folder, Path.GetTempPath(), null, "特殊文件夹"),
        new ToolEntry("ProgramData", "%ProgramData%", Glyphs.Folder, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), null, "特殊文件夹"),
        new ToolEntry("hosts 所在目录", @"System32\drivers\etc", Glyphs.Folder, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc"), null, "特殊文件夹"),
        new ToolEntry("本程序备份目录", @"%LocalAppData%\YiWeiPCToolbox", Glyphs.Save, AppInfo.DataDir, null, "特殊文件夹"),
    };
}

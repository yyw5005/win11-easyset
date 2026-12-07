using System.Text;
using System.Windows;
using System.Windows.Threading;
using YiWeiPCToolbox.Controls.Glass;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Tweaks;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace YiWeiPCToolbox;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Smoke.Init(e.Args);
        AppInfo.ApplyAppUserModelId();

        // 全局异常兜底：任何未处理异常都只提示，不让程序崩溃
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Logger.Error("后台任务异常：" + args.Exception.GetBaseException());
            Smoke.Exception("后台任务", args.Exception.GetBaseException());
            args.SetObserved();
        };
        // v1.8.0：后台线程的未处理异常会直接结束进程，这里先把完整异常写进崩溃记录，并把任务栏交回系统，下次启动时提示导出问题报告
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Logger.Error("未处理异常：" + (args.ExceptionObject as Exception)?.ToString());
            if (args.ExceptionObject is Exception ux) Smoke.Exception("后台线程", ux);
            ProblemReport.WriteCrash(args.ExceptionObject as Exception, args.IsTerminating ? "后台线程（程序已退出）" : "后台线程");
            if (args.IsTerminating)
            {
                try { TaskbarEngine.Stop(); } catch { }
                try { HistoryService.Flush(); AppSettings.Flush(); } catch { }
            }
        };

        base.OnStartup(e);
        AppFonts.Apply(this);
        // v1.9.0 液态玻璃：监听系统动画 / 高对比度 / 窗口材质变化；玻璃资源在 ApplyTheme 里写入
        GlassFx.Initialize();
        Views.InteractionKit.Install();

        Logger.LoadToday();
        // v1.3：从旧名称 Win11EasySet 迁移注册表键（暂存的已禁用启动项）
        LegacyMigration.MigrateRegistry();
        HistoryService.Load();
        // 注册各模块的撤销处理器
        StartupService.EnsureRegistered();
        ServiceOptimizer.EnsureRegistered();
        NetworkService.EnsureRegistered();
        HistoryService.RegisterUndo("oneway", _ => throw new FriendlyException("该操作不可自动撤销（如卸载软件、删除文件），此记录仅供查看。移入回收站的文件可在回收站中还原。"));

        ApplyTheme(AppSettings.Current.Theme);
        // 系统深浅色切换后重新套用品牌蓝（WPF-UI 会按新主题生成强调色变体）
        ApplicationThemeManager.Changed += (_, _) =>
        {
            ApplyBrandAccent();
            // WPF-UI 换主题时会重设窗口背景：之后再按当前深浅色重新应用玻璃资源与窗口材质
            if (_glassQueued) return;
            _glassQueued = true;
            Current?.Dispatcher.BeginInvoke(() => { _glassQueued = false; GlassBackdrop.Apply(); GlassFx.Apply(); }, DispatcherPriority.Background);
        };

        if (!SystemActions.IsAdmin())
            Logger.Warn("当前未以管理员身份运行，修改系统级设置会失败。");

        Logger.Info($"{AppInfo.AppName} {AppInfo.VersionText} 启动，系统内部版本 {SystemActions.OsBuild}");
        MaintenanceService.EnsureRegistered();
        DeviceRepairService.EnsureRegistered();
        TaskbarCompat.EnsureRegistered();
        QuickToolsService.EnsureRegistered();
        IconRepairService.EnsureRegistered();
        SecurityExtras.EnsureRegistered();
        SystemExtras.EnsureRegistered();
        SystemExtras.EnsureRegisteredV16();
        V16Services.EnsureRegistered();
        WingetInstaller.EnsureRegistered();
        TranslucentTbService.EnsureRegistered();
        var window = new MainWindow();
        MainWindow = window;
        StartInTray = e.Args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
        _ = WingetLocator.DetectAsync();
        if (!Smoke.Enabled) _ = Services.Sources.SourceManifest.RefreshRemoteAsync();
        if (!Smoke.Enabled && AppSettings.Current.TaskbarMode != nameof(TaskbarMode.Default))
        {
            try { TaskbarService.Start(); if (TaskbarService.IsRunning) TrayIcon.Show(); }
            catch (Exception ex) { Logger.Warn("启动任务栏效果失败：" + ex.Message); }
        }
        if (StartInTray) TrayIcon.Show();
        else window.Show();
        if (Smoke.Enabled) return; // 冒烟测试：不做任何会改动系统或弹窗的启动任务
        _ = LegacyMigration.MigrateAutoStartAsync().ContinueWith(_ => TaskbarService.RepairAutoStartPathAsync(), TaskScheduler.FromCurrentSynchronizationContext());
        if (!StartInTray) _ = LegacyMigration.OfferExeRenameAsync();
        if (AppInfo.MigratedFromLegacy) Logger.Info($"已从旧数据目录 {AppInfo.LegacyDataDir} 复制备份、历史与设置到 {AppInfo.DataDir}");
        if (AppSettings.Current.AutoCheckUpdate) _ = UpdateService.BackgroundCheckAsync();
        if (AppSettings.Current.CheckSoftwareUpdatesOnStartup) _ = SoftwareUpdateService.BackgroundCheckAsync();
        if (AppSettings.Current.WallpaperDailyBing) WallpaperService.StartDailyTimer();
        Views.FloatingMonitor.RestoreIfEnabled();
        if (!StartInTray) NotifyPreviousCrash();
    }

    /// <summary>上次运行崩溃过：提示一次，可直接导出问题报告。</summary>
    private static void NotifyPreviousCrash()
    {
        try
        {
            var s = AppSettings.Current;
            var crashes = ProblemReport.CrashesSince(s.LastCrashNotified);
            s.LastCrashNotified = DateTime.Now;
            s.Save();
            if (crashes.Count == 0) return;
            Current.Dispatcher.BeginInvoke(() => Shell.Toast.Warning("上次程序意外退出",
                $"已记录错误信息（{crashes[0].LastWriteTime:MM-dd HH:mm}）。反馈问题时可以附上问题报告，方便定位。",
                "导出问题报告", Shell.ExportProblemReportAsync), DispatcherPriority.ApplicationIdle);
        }
        catch { }
    }

    private static bool _glassQueued;

    /// <summary>以 --tray 参数启动（开机自启）：只显示托盘图标，不打开主窗口。</summary>
    public static bool StartInTray { get; private set; }

    /// <summary>用户真正要退出（而不是关闭到托盘）。</summary>
    public static bool Exiting { get; private set; }

    public static void ExitApp()
    {
        Exiting = true;
        try { if (TaskbarService.IsRunning) TaskbarService.Stop(); } catch { }
        TrayIcon.Hide();
        Current.Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 退出时：任务栏交回系统默认外观；把节流中的设置与操作历史立即写盘
        try { TaskbarEngine.Stop(); } catch { }
        TrayIcon.Hide();
        try { HistoryService.Flush(); } catch { }
        try { AppSettings.Flush(); } catch { }
        base.OnExit(e);
    }

    /// <summary>交给 WPF-UI 的窗口背景材质（v1.9.0：由 GlassBackdrop 决定——Win10、透明效果关闭、节能、远程桌面等情况下为 None）。</summary>
    public static WindowBackdropType Backdrop => GlassBackdrop.WpfUiBackdrop;

    public static void ApplyTheme(string theme)
    {
        switch (theme)
        {
            case "light":
                ApplicationThemeManager.Apply(ApplicationTheme.Light, Backdrop, true);
                break;
            case "dark":
                ApplicationThemeManager.Apply(ApplicationTheme.Dark, Backdrop, true);
                break;
            default:
                ApplicationThemeManager.ApplySystemTheme(true);
                break;
        }
        ApplyBrandAccent();
        GlassFx.Apply();
        GlassBackdrop.Apply();
    }

    /// <summary>品牌蓝：#2563EB。深色模式下 WPF-UI 会自动生成更亮的强调色变体，保证对比度。</summary>
    public static readonly System.Windows.Media.Color BrandColor = System.Windows.Media.Color.FromRgb(0x25, 0x63, 0xEB);

    private static bool _applyingAccent;

    private static void ApplyBrandAccent()
    {
        if (!AppSettings.Current.UseBrandAccent || _applyingAccent) return;
        _applyingAccent = true;
        try { ApplicationAccentColorManager.Apply(BrandColor, ApplicationThemeManager.GetAppTheme()); }
        catch (Exception e) { Logger.Warn("应用品牌强调色失败：" + e.Message); }
        finally { _applyingAccent = false; }
    }

    private static readonly Queue<DateTime> RecentErrors = new();

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        // v1.11.0：模板被替换（深浅色 / 界面效果切换后回到缓存页面）时，WPF 用空基准值计算模板元素上残留的动画，
        // 抛 ArgumentNullException(defaultDestinationValue)。只影响即将丢弃的旧模板，界面下一次布局即恢复；
        // 本程序自己的动画已改为结束不保留（Motion.FadeTo），这里兜底只写日志、不弹「意外错误」（冒烟测试单独列出，不判失败）。
        if (e.Exception is ArgumentNullException { ParamName: "defaultDestinationValue" or "defaultOriginValue" } &&
            e.Exception.StackTrace?.Contains("System.Windows.Media.Animation") == true)
        {
            Logger.Warn("模板替换时的动画残留（已忽略）：" + e.Exception.Message);
            Smoke.Write("WPFANIM", e.Exception.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("YiWeiPCToolbox")) ?? "（无本程序栈帧）");
            return;
        }
        // 同一个错误在布局 / 定时器里反复出现时，10 秒内最多提示 3 次，其余只写日志，避免满屏提示
        var now = DateTime.Now;
        while (RecentErrors.Count > 0 && now - RecentErrors.Peek() > TimeSpan.FromSeconds(10)) RecentErrors.Dequeue();
        RecentErrors.Enqueue(now);
        if (RecentErrors.Count == 1) ProblemReport.WriteCrash(e.Exception, "界面线程（已拦截，程序继续运行）");
        Smoke.Exception("界面线程", e.Exception);
        if (RecentErrors.Count > 3)
        {
            Logger.Error(e.Exception.ToString());
            return;
        }
        try
        {
            Shell.ShowError("出现意外错误", e.Exception);
        }
        catch
        {
            Logger.Error(e.Exception.ToString());
        }
    }
}

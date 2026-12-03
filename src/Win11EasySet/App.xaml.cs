using System.Text;
using System.Windows;
using System.Windows.Threading;
using Win11EasySet.Core;
using Win11EasySet.Services;
using Win11EasySet.Tweaks;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Win11EasySet;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        // 全局异常兜底：任何未处理异常都只提示，不让程序崩溃
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Logger.Error("后台任务异常：" + args.Exception.GetBaseException().Message);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Logger.Error("未处理异常：" + (args.ExceptionObject as Exception)?.ToString());

        base.OnStartup(e);

        Logger.LoadToday();
        HistoryService.Load();
        // 注册各模块的撤销处理器
        StartupService.EnsureRegistered();
        ServiceOptimizer.EnsureRegistered();
        NetworkService.EnsureRegistered();

        ApplyTheme(AppSettings.Current.Theme);

        if (!SystemActions.IsAdmin())
            Logger.Warn("当前未以管理员身份运行，修改系统级设置会失败。");

        Logger.Info($"{AppInfo.AppName} {AppInfo.VersionText} 启动，系统内部版本 {SystemActions.OsBuild}");
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    public static WindowBackdropType Backdrop => AppSettings.Current.Backdrop switch
    {
        "acrylic" => WindowBackdropType.Acrylic,
        "tabbed" => WindowBackdropType.Tabbed,
        "none" => WindowBackdropType.None,
        _ => WindowBackdropType.Mica,
    };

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
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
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

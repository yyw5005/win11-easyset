using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using YiWeiPCToolbox.Controls.Glass;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Views.Pages;

public sealed record LicenseInfo(string Name, string License, string Note);

public partial class SettingsPage : Page
{
    private bool _init = true;

    public SettingsPage()
    {
        InitializeComponent();
        LoadUpdateOptions();
        var s = AppSettings.Current;
        Select(ThemeBox, s.Theme);
        Select(BackdropBox, s.Backdrop);
        ConfirmToggle.IsChecked = s.ConfirmEveryChange;
        BrandAccentToggle.IsChecked = s.UseBrandAccent;
        RestorePointToggle.IsChecked = s.RestorePointBeforeBatch;
        var effects = new GlassSegmented(new[] { "液态玻璃", "简洁" }) { SelectedIndex = s.UiEffects == "simple" ? 1 : 0 };
        System.Windows.Automation.AutomationProperties.SetName(effects, "界面效果");
        effects.SelectionChanged += OnEffectsChanged;
        EffectsHost.Content = effects;
        UpdateEffectsStatus();
        GlassFx.Changed += UpdateEffectsStatus;
        Unloaded += (_, _) => GlassFx.Changed -= UpdateEffectsStatus;
        Loaded += (_, _) => { GlassFx.Changed -= UpdateEffectsStatus; GlassFx.Changed += UpdateEffectsStatus; UpdateEffectsStatus(); };
        VersionText.Text = $"当前版本 {AppInfo.VersionText}";
        AboutVersion.Text = $"版本 {AppInfo.VersionText} · MIT 许可 · © 2026 {AppInfo.RepoOwner}";
        RepoLink.NavigateUri = AppInfo.RepoUrl;
        IssueLink.NavigateUri = AppInfo.IssuesUrl;
        LicenseList.ItemsSource = new[]
        {
            new LicenseInfo("WPF-UI (lepoco/wpfui)", "MIT", "Fluent 风格控件库，© Leszek Pomianowski and WPF UI Contributors"),
            new LicenseInfo("CommunityToolkit.Mvvm", "MIT", "MVVM 工具包，© .NET Foundation and Contributors"),
            new LicenseInfo("System.Management", "MIT", "WMI 查询，© .NET Foundation"),
            new LicenseInfo("System.ServiceProcess.ServiceController", "MIT", "服务管理，© .NET Foundation"),
            new LicenseInfo("System.Diagnostics.PerformanceCounter", "MIT", "性能计数器（GPU 占用），© .NET Foundation"),
            new LicenseInfo(".NET 8 运行时 / WPF", "MIT", "© .NET Foundation and Contributors"),
            new LicenseInfo("HarmonyOS Sans SC（鸿蒙黑体）", "HarmonyOS Sans Fonts License", "界面正文字体，© 2021 华为终端有限公司。本程序使用了 HarmonyOS Sans 字体，随程序分发未修改的 Regular / Medium 两个字重，许可协议全文随程序附带"),
            new LicenseInfo("得意黑 Smiley Sans", "SIL OFL 1.1", "标题字体，© atelierAnchor。本机装有钉钉进步体时标题优先使用本机字体（程序不附带钉钉进步体）"),
            new LicenseInfo("Fluent UI System Icons", "MIT", "功能图标，© Microsoft Corporation（经 WPF-UI 提供）"),
            new LicenseInfo("Segoe Fluent Icons", "系统字体", "Windows 11 自带图标字体，本程序仅引用，不分发"),
        };
        _init = false;
    }

    private static void Select(ComboBox box, string tag)
    {
        foreach (ComboBoxItem item in box.Items)
            if ((string)item.Tag == tag) { box.SelectedItem = item; return; }
        box.SelectedIndex = 0;
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_init || ThemeBox.SelectedItem is not ComboBoxItem item) return;
        AppSettings.Current.Theme = (string)item.Tag;
        AppSettings.Current.Save();
        App.ApplyTheme(AppSettings.Current.Theme);
        Shell.Window?.ApplyBackdrop();
    }

    /// <summary>v1.9.0：切换「液态玻璃 / 简洁」，立即生效（窗口材质、玻璃资源、开关 / 复选框 / 滑块样式、透镜）。</summary>
    private void OnEffectsChanged(int index)
    {
        AppSettings.Current.UiEffects = index == 1 ? "simple" : "glass";
        AppSettings.Current.Save();
        Shell.Window?.ApplyBackdrop();
        GlassFx.Apply();
        UpdateEffectsStatus();
    }

    /// <summary>如实显示当前用的是哪种窗口材质、折射是着色器还是 XAML 模拟（便于在真机上确认）。</summary>
    private void UpdateEffectsStatus()
    {
        if (AppSettings.Current.UiEffects == "simple")
        {
            EffectsStatus.Text = "当前：简洁";
            return;
        }
        var parts = new List<string> { "窗口背景：" + GlassBackdrop.StatusText };
        parts.Add(GlassFx.ShaderOn ? "折射：着色器（GPU）" : "折射：XAML 多层渐变模拟（" + GlassRefractionEffect.Status + "）");
        if (!YiWeiPCToolbox.Controls.Motion.Enabled) parts.Add("系统已关闭动画效果，玻璃为静态");
        EffectsStatus.Text = "当前：" + string.Join("；", parts);
    }

    private void OnBrandAccentToggle(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.UseBrandAccent = BrandAccentToggle.IsChecked == true;
        AppSettings.Current.Save();
        App.ApplyTheme(AppSettings.Current.Theme);
        Shell.Window?.ApplyBackdrop();
    }

    private void OnBackdropChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_init || BackdropBox.SelectedItem is not ComboBoxItem item) return;
        AppSettings.Current.Backdrop = (string)item.Tag;
        AppSettings.Current.Save();
        Shell.Window?.ApplyBackdrop();
        App.ApplyTheme(AppSettings.Current.Theme);
    }

    private void OnConfirmToggle(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.ConfirmEveryChange = ConfirmToggle.IsChecked == true;
        AppSettings.Current.Save();
    }

    private void OnRestorePointToggle(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.RestorePointBeforeBatch = RestorePointToggle.IsChecked == true;
        AppSettings.Current.Save();
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "导出我的配置",
            Filter = "一维PC工具箱 配置 (*.json)|*.json",
            FileName = $"yiwei-pc-toolbox-{Environment.MachineName}-{DateTime.Now:yyyyMMdd}.json",
            InitialDirectory = AppInfo.ProfilesDir,
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var p = await ProfileService.CaptureCurrentAsync($"{Environment.MachineName} 的配置");
            ProfileService.Save(p, dlg.FileName);
            Shell.Toast.Success("导出配置", $"已导出 {p.Settings.Count} 项设置。");
        }
        catch (Exception ex) { Shell.ShowError("导出配置", ex); }
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "导入配置",
            Filter = "一维PC工具箱 配置 (*.json)|*.json|所有文件 (*.*)|*.*",
            InitialDirectory = AppInfo.ProfilesDir,
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var p = ProfileService.Load(dlg.FileName);
            await Shell.ApplyBatchAsync($"导入配置「{p.Name}」",
                $"配置创建于 {p.Created:yyyy-MM-dd HH:mm}（{p.Machine}），共 {p.Settings.Count} 项。以下是与当前系统不同、将要修改的项目：",
                ProfileService.ToWanted(p));
        }
        catch (Exception ex) { Shell.ShowError("导入配置", ex); }
    }

    private async void OnRecommended(object sender, RoutedEventArgs e) => await Shell.ApplyRecommendedAsync();

    private ReleaseInfo? _release;

    private void LoadUpdateOptions()
    {
        AutoCheckBox.IsChecked = AppSettings.Current.AutoCheckUpdate;
        AutoDownloadBox.IsChecked = AppSettings.Current.AutoDownloadUpdate;
        TrayBox.IsChecked = AppSettings.Current.KeepInTray;
        SkippedText.Text = string.IsNullOrEmpty(AppSettings.Current.SkippedVersion) ? "" : $"已跳过的版本：{AppSettings.Current.SkippedVersion}（手动检查时仍会显示）";
    }

    private void OnUpdateOptions(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.AutoCheckUpdate = AutoCheckBox.IsChecked == true;
        AppSettings.Current.AutoDownloadUpdate = AutoDownloadBox.IsChecked == true;
        AppSettings.Current.Save();
    }

    private void OnTrayOption(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.KeepInTray = TrayBox.IsChecked == true;
        AppSettings.Current.Save();
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        UpdateRing.Visibility = Visibility.Visible;
        DownloadButton.Visibility = Visibility.Collapsed;
        try
        {
            var r = await UpdateService.CheckAsync();
            _release = r;
            if (r.IsNewer)
            {
                UpdateText.Text = $"发现新版本 {r.Tag}";
                DownloadButton.Visibility = Visibility.Visible;
                await UpdateService.PromptAsync(r);
            }
            else
            {
                UpdateText.Text = $"已是最新版本（最新发布：{r.Tag}）";
            }
        }
        catch (Exception ex)
        {
            UpdateText.Text = ex.Message;
        }
        finally
        {
            UpdateRing.Visibility = Visibility.Collapsed;
            LoadUpdateOptions();
        }
    }

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        if (_release != null) await UpdateService.PromptAsync(_release);
        else ProcessRunner.ShellOpen(AppInfo.ReleasesUrl);
    }

    private void OnOpenDataDir(object sender, RoutedEventArgs e) => ProcessRunner.ShellOpen(AppInfo.DataDir);

    private async void OnExportReport(object sender, RoutedEventArgs e) => await Shell.ExportProblemReportAsync();
}

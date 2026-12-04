using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views.Pages;

public partial class NetworkPage : Page, IHighlightable
{
    public NetworkPage()
    {
        InitializeComponent();
        PresetList.ItemsSource = NetworkService.Presets;
        Loaded += (_, _) =>
        {
            LoadAdapters();
            UpdateHostsInfo();
        };
    }

    private void LoadAdapters()
    {
        var sel = (AdapterBox.SelectedItem as AdapterInfo)?.Id;
        var adapters = NetworkService.GetAdapters();
        AdapterBox.ItemsSource = adapters;
        AdapterBox.SelectedItem = adapters.FirstOrDefault(a => a.Id == sel) ?? adapters.FirstOrDefault();
        if (adapters.Count == 0) CurrentDnsText.Text = "没有检测到已连接的网络适配器。";
    }

    private void OnAdapterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AdapterBox.SelectedItem is AdapterInfo a)
            CurrentDnsText.Text = $"{a.Description} · IP {a.Ipv4} · 当前 DNS：{a.DnsText}{(a.IsDhcpDns ? "（自动获取）" : "（手动指定）")}";
    }

    private void UpdateHostsInfo()
    {
        var n = NetworkService.CountHostsEntries();
        HostsInfo.Text = n < 0 ? $"无法读取 {NetworkService.HostsPath}" : $"{NetworkService.HostsPath} · 生效条目 {n} 条";
    }

    public void Highlight(string id)
    {
        if (id != "hosts") return;
        HostsCard.BringIntoView();
        HostsCard.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
        HostsCard.BorderThickness = new Thickness(2);
        _ = Task.Delay(2400).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            HostsCard.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
            HostsCard.BorderThickness = new Thickness(1);
        }));
    }

    private static async Task Run(string title, Func<Task<string>> action)
    {
        try { Shell.Toast.Success(title, await action()); }
        catch (Exception e) { Shell.ShowError(title, e); }
    }

    private async void OnFlushDns(object sender, RoutedEventArgs e) => await Run("刷新 DNS", NetworkService.FlushDnsAsync);
    private async void OnRenewIp(object sender, RoutedEventArgs e) => await Run("重新获取 IP", NetworkService.RenewIpAsync);

    private async void OnResetWinsock(object sender, RoutedEventArgs e)
    {
        if (await Shell.Dialogs.ConfirmAsync("重置 Winsock", "会清除第三方网络组件（LSP）注册，某些加速器 / VPN 需要重新安装。重启电脑后生效。继续吗？", "重置"))
            await Run("重置 Winsock", NetworkService.ResetWinsockAsync);
    }

    private async void OnResetTcp(object sender, RoutedEventArgs e)
    {
        if (await Shell.Dialogs.ConfirmAsync("重置 TCP/IP", "会把 TCP/IP 协议栈恢复为初始状态，手动设置的 IP 地址需要重新填写。重启电脑后生效。继续吗？", "重置"))
            await Run("重置 TCP/IP", NetworkService.ResetTcpIpAsync);
    }

    private async void OnMeasure(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DnsPreset p) await NetworkService.MeasureAsync(p);
    }

    private async void OnMeasureAll(object sender, RoutedEventArgs e) =>
        await Task.WhenAll(NetworkService.Presets.Select(NetworkService.MeasureAsync));

    private async void OnUseDns(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DnsPreset p) return;
        if (AdapterBox.SelectedItem is not AdapterInfo a)
        {
            Shell.Toast.Warning("切换 DNS", "请先选择网络适配器。");
            return;
        }
        try
        {
            await NetworkService.SetDnsAsync(a, p);
            Shell.Toast.Success("切换 DNS", $"「{a.Name}」已使用 {p.Name}，可在「操作历史」中撤销。");
            LoadAdapters();
        }
        catch (Exception ex)
        {
            Shell.ShowError("切换 DNS", ex);
        }
    }

    private void OnEditHosts(object sender, RoutedEventArgs e)
    {
        try
        {
            NetworkService.OpenHostsInNotepad();
            Shell.Toast.Info("hosts", "已备份并用记事本打开，保存后记得刷新 DNS 缓存。", "刷新 DNS", async () => { await NetworkService.FlushDnsAsync(); UpdateHostsInfo(); });
        }
        catch (Exception ex) { Shell.ShowError("hosts", ex); }
    }

    private void OnBackupHosts(object sender, RoutedEventArgs e)
    {
        try { Shell.Toast.Success("hosts", "已备份到 " + NetworkService.BackupHosts()); }
        catch (Exception ex) { Shell.ShowError("hosts", ex); }
    }

    private async void OnRestoreHosts(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择 hosts 备份",
            InitialDirectory = AppInfo.HostsBackupDir,
            Filter = "hosts 备份 (*.bak)|*.bak|所有文件 (*.*)|*.*",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            await NetworkService.RestoreHostsAsync(dlg.FileName);
            Shell.Toast.Success("hosts", "已还原（当前文件已先备份）。");
            UpdateHostsInfo();
        }
        catch (Exception ex) { Shell.ShowError("hosts", ex); }
    }

    private async void OnResetHosts(object sender, RoutedEventArgs e)
    {
        if (!await Shell.Dialogs.ConfirmAsync("重置 hosts", "将把 hosts 恢复为 Windows 默认内容（当前文件会先备份）。继续吗？", "重置")) return;
        try
        {
            await NetworkService.ResetHostsAsync();
            Shell.Toast.Success("hosts", "已重置为默认内容。");
            UpdateHostsInfo();
        }
        catch (Exception ex) { Shell.ShowError("hosts", ex); }
    }

    private void OnOpenHostsDir(object sender, RoutedEventArgs e) =>
        Process.Start("explorer.exe", $"/select,\"{NetworkService.HostsPath}\"");
}

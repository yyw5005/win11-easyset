using YiWeiPCToolbox.Controls;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;

namespace YiWeiPCToolbox.Views;

/// <summary>v1.7.1「安装官方 winget」的界面流程：二次确认 → 在页面的操作台里显示分步进度 → 成功 / 失败提示。装机必备、软件更新、工具中心共用。</summary>
public static class WingetInstallUi
{
    private static bool _running;

    public static async Task<string?> RunAsync(OperationConsole? console)
    {
        if (!WingetInstaller.IsSupported)
        {
            await Shell.Dialogs.AlertAsync("安装官方 winget", WingetInstaller.UnsupportedText);
            return null;
        }
        if (WingetService.IsAvailable)
        {
            var v = await WingetInstaller.GetVersionAsync();
            Shell.Toast.Info("安装官方 winget", v != null ? $"本机已经有 winget，版本 {v}，不需要安装。" : "本机已经能找到 winget，不需要安装。");
            return null;
        }
        if (_running) { Shell.Toast.Info("安装官方 winget", "正在安装中，请稍候…"); return null; }

        var msg =
            "将从微软官方 GitHub 仓库 microsoft/winget-cli 的最新正式版（不含预发布）下载：\n" +
            "  · 应用安装程序安装包（.msixbundle，约 200 MB）\n" +
            "  · 许可文件（License1.xml）\n" +
            $"  · 依赖包（DesktopAppInstaller_Dependencies.zip，约 100 MB，只安装其中 {WingetInstaller.ArchName} 架构）\n\n" +
            "每个文件都用 GitHub 提供的 SHA-256 校验，不一致立即中止。然后按微软文档用 Add-AppxPackage 安装依赖和 winget，" +
            "再用 Add-AppxProvisionedPackage 配置许可。需要能访问 github.com。\n\n" +
            "安装会记入操作历史，可以撤销（移除应用安装程序）。继续吗？";
        if (!await Shell.Dialogs.ConfirmAsync("安装官方 winget", msg, "开始安装")) return null;

        _running = true;
        var ct = console?.Begin("安装官方 winget") ?? CancellationToken.None;
        void Log(string l) { console?.Append(l); if (!l.StartsWith("[")) Logger.Info("[winget 安装] " + l.Trim()); }
        try
        {
            var result = await Task.Run(() => WingetInstaller.InstallAsync(Log, ct), ct);
            console?.End(true, result);
            Shell.Toast.Success("安装官方 winget", result);
            return result;
        }
        catch (OperationCanceledException)
        {
            console?.End(false, "已取消。已下载并校验通过的文件会保留，下次不用重下。");
            return null;
        }
        catch (Exception e)
        {
            Logger.Error("安装官方 winget 失败：" + e.Message);
            console?.End(false, e.Message);
            if (console == null) Shell.ShowError("安装官方 winget", e);
            else Shell.Toast.Error("安装官方 winget 失败", e.Message);
            return null;
        }
        finally
        {
            _running = false;
        }
    }
}

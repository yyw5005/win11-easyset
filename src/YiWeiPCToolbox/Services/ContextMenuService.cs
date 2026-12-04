using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

public enum MenuEntryKind { Verb, Handler }

public sealed partial class ContextMenuEntry : ObservableObject
{
    public required string Name { get; init; }
    public required string Location { get; init; }
    public required MenuEntryKind Kind { get; init; }
    public required string KeyPath { get; init; }
    public string Detail { get; init; } = "";
    public string? Clsid { get; init; }
    public bool IsProtected { get; init; }

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private bool _isBusy;

    public string KindText => Kind == MenuEntryKind.Verb ? "菜单命令" : "外壳扩展";
    public bool CanToggle => !IsProtected;
}

/// <summary>
/// 右键菜单管理：
/// • 菜单命令（shell\xxx）：添加 / 删除 LegacyDisable 值来隐藏 / 显示；
/// • 外壳扩展（shellex\ContextMenuHandlers）：把 CLSID 加入官方的「Shell Extensions\Blocked」列表来禁用。
/// 两种方式都不删除原有注册信息，随时可恢复。在 Win11 新菜单中，部分项目只在「显示更多选项」里出现。
/// </summary>
public static class ContextMenuService
{
    private const string Blocked = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";

    private static readonly (string Sub, string Label)[] Locations =
    {
        ("*", "所有文件"),
        ("AllFilesystemObjects", "文件和文件夹"),
        ("Directory", "文件夹"),
        ("Folder", "文件夹（含虚拟文件夹）"),
        ("Directory\\Background", "文件夹空白处 / 桌面"),
        ("Drive", "磁盘驱动器"),
    };

    /// <summary>屏蔽后会破坏基础功能的系统扩展：新建、发送到、打开方式、共享、库、复制路径等。</summary>
    private static readonly HashSet<string> ProtectedClsids = new(StringComparer.OrdinalIgnoreCase)
    {
        "{D969A300-E7FF-11d0-A93B-00A0C90F2719}", // 新建
        "{7BA4C740-9E81-11CF-99D3-00AA004AE837}", // 发送到
        "{09799AFB-AD67-11d1-ABCD-00C04FC30936}", // 打开方式
        "{f81e9010-6ea4-11ce-a7ff-00aa003ca9f6}", // 共享
        "{3dad6c5d-2167-4cae-9914-f99e41c12cfa}", // 库
        "{596AB062-B4D2-4215-9F74-E9109B0A8153}", // 以前的版本
        "{f3d06e7c-1e45-4a26-847e-f9fcdee59be0}", // 复制为路径
        "{474C98EE-CF3D-41f5-80E3-4AAB0AB04301}", // 固定到快速访问
    };

    private static readonly HashSet<string> ProtectedVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "open", "opennewwindow", "explore", "find", "runas", "cmd", "Powershell", "properties", "pintohome", "opennewprocess", "opennewtab",
    };

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

    private static string Resolve(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        if (!s.StartsWith('@')) return s.Replace("&", "");
        var sb = new StringBuilder(512);
        try
        {
            return SHLoadIndirectString(s, sb, sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString().Replace("&", "") : s;
        }
        catch
        {
            return s;
        }
    }

    public static Task<List<ContextMenuEntry>> LoadAsync() => Task.Run(() =>
    {
        var list = new List<ContextMenuEntry>();
        var blocked = new HashSet<string>(RegistryHelper.ValueNames(Blocked), StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { @"HKLM\SOFTWARE\Classes", @"HKCU\Software\Classes" })
        {
            var scope = root.StartsWith("HKLM") ? "所有用户" : "当前用户";
            foreach (var (sub, label) in Locations)
            {
                var shell = $@"{root}\{sub}\shell";
                foreach (var verb in RegistryHelper.SubKeyNames(shell))
                {
                    var key = $@"{shell}\{verb}";
                    var muiverb = RegistryHelper.GetString(key, "MUIVerb");
                    var def = RegistryHelper.GetString(key, null);
                    var name = Resolve(!string.IsNullOrWhiteSpace(muiverb) ? muiverb : !string.IsNullOrWhiteSpace(def) ? def : verb);
                    var cmd = RegistryHelper.GetString(key + @"\command", null) ?? "";
                    list.Add(new ContextMenuEntry
                    {
                        Name = string.IsNullOrWhiteSpace(name) ? verb : name,
                        Location = $"{label} · {scope}",
                        Kind = MenuEntryKind.Verb,
                        KeyPath = key,
                        Detail = string.IsNullOrEmpty(cmd) ? verb : cmd,
                        IsProtected = ProtectedVerbs.Contains(verb),
                        Enabled = RegistryHelper.GetValue(key, "LegacyDisable") == null,
                    });
                }

                var handlers = $@"{root}\{sub}\shellex\ContextMenuHandlers";
                foreach (var h in RegistryHelper.SubKeyNames(handlers))
                {
                    if (h.StartsWith('-')) continue; // 已被其它工具以改名方式禁用
                    var key = $@"{handlers}\{h}";
                    var def = RegistryHelper.GetString(key, null);
                    var clsid = IsGuid(def) ? def! : IsGuid(h) ? h : null;
                    if (clsid == null) continue;
                    var clsName = RegistryHelper.GetString($@"HKCR\CLSID\{clsid}", null);
                    var display = !IsGuid(h) ? h : !string.IsNullOrWhiteSpace(clsName) ? clsName! : clsid;
                    list.Add(new ContextMenuEntry
                    {
                        Name = display,
                        Location = $"{label} · {scope}",
                        Kind = MenuEntryKind.Handler,
                        KeyPath = key,
                        Clsid = clsid,
                        Detail = $"{clsid}{(string.IsNullOrWhiteSpace(clsName) ? "" : "  " + clsName)}",
                        IsProtected = ProtectedClsids.Contains(clsid),
                        Enabled = !blocked.Contains(clsid),
                    });
                }
            }
        }
        return list.OrderBy(e => e.Kind).ThenBy(e => e.Name, StringComparer.CurrentCulture).ToList();
    });

    private static bool IsGuid(string? s) => s != null && Regex.IsMatch(s.Trim(), @"^\{[0-9a-fA-F\-]{36}\}$");

    public static async Task SetEnabledAsync(ContextMenuEntry e, bool enable)
    {
        if (e.IsProtected) throw new FriendlyException("该项属于系统基础功能，已被保护。");
        var title = $"右键菜单「{e.Name}」";
        var (from, to) = (e.Enabled ? "显示" : "隐藏", enable ? "显示" : "隐藏");
        if (e.Kind == MenuEntryKind.Verb)
        {
            await TweakEngine.RecordRegistryChangeAsync(title, from, to, new[] { RegTarget.Values(e.KeyPath, "LegacyDisable") },
                () => Task.Run(() =>
                {
                    if (enable) RegistryHelper.DeleteValue(e.KeyPath, "LegacyDisable");
                    else RegistryHelper.SetValue(e.KeyPath, "LegacyDisable", "", RegKind.String);
                }));
        }
        else
        {
            await TweakEngine.RecordRegistryChangeAsync(title, from, to, new[] { RegTarget.Values(Blocked, e.Clsid!) },
                () => Task.Run(() =>
                {
                    if (enable) RegistryHelper.DeleteValue(Blocked, e.Clsid!);
                    else RegistryHelper.SetValue(Blocked, e.Clsid!, e.Name, RegKind.String);
                }));
        }
        e.Enabled = enable;
    }
}

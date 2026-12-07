using System.Runtime.InteropServices;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>一次修复操作的结果（给「一键修复全部」逐项显示）。</summary>
public sealed record DeviceFixResult(bool Ok, bool RebootRequired, string Message, int? CodeAfter = null);

/// <summary>驱动库（DriverStore）里的一个第三方驱动包（pnputil /enum-drivers）。</summary>
public sealed record StorePackage(string PublishedName, string OriginalName, string Provider, string ClassGuid, DateTime? Date, Version? Version)
{
    public string VersionText => $"{(Date.HasValue ? Date.Value.ToString("yyyy-MM-dd") + " " : "")}{Version}";
}

/// <summary>
/// v1.9.1 问题设备修复（只用 Windows 自带的 pnputil.exe / PnpDevice 模块 / cfgmgr32 / Windows 更新代理，不使用第三方驱动库）：
/// • 启用被禁用的设备（代码 22）—— 撤销 = 重新禁用；
/// • 自动修复驱动问题（代码 28/1/10/18/31/39/43 等）：① 在 Windows 更新驱动通道里按硬件 ID 找这台设备的驱动并安装（可撤销）；
///   ② 找不到就「重新安装驱动」：移除设备后重新扫描硬件，让 Windows 从本机驱动库重新匹配；③ 仍不行给出硬件 ID 与官方查找途径；
/// • 清理残留设备（代码 45，设备当前未连接）：移除设备记录（二次确认；重新插上设备会自动恢复）；
/// • 回滚驱动：驱动库里有同一驱动的旧版本时，先导出备份当前驱动包，再删除它让设备改用旧版本 —— 撤销 = 把备份装回去。
/// pnputil 的 /enable-device、/remove-device、/scan-devices 是 Windows 10 2004（19041）新增的；更早的版本（如 LTSC 2019）
/// 启用设备改用 PnpDevice 模块、扫描硬件改用 cfgmgr32，移除设备如实提示到设备管理器操作。
/// </summary>
public static class DeviceRepairService
{
    public const string KindEnable = "device_enable";
    public const string KindDriverInstall = "driver_install";
    public const string KindRollback = "driver_rollback";

    private static string Pnputil => Path.Combine(ProcessRunner.System32, "pnputil.exe");
    /// <summary>pnputil 是否支持 /enable-device /remove-device /scan-devices（Windows 10 2004 起）。</summary>
    public static bool ModernPnputil => SystemActions.OsBuild >= 19041;

    static DeviceRepairService()
    {
        HistoryService.RegisterUndo(KindEnable, async e =>
        {
            if (!e.Data.TryGetValue("id", out var id)) throw new FriendlyException("记录缺少设备 ID，无法撤销。");
            var r = await DisableCoreAsync(id);
            if (!r.Ok) throw new FriendlyException("重新禁用设备失败：" + r.Message);
        });
        HistoryService.RegisterUndoWarning(KindEnable, _ => "会重新禁用这个设备。");
        HistoryService.RegisterUndo(KindDriverInstall, async e =>
        {
            if (!e.Data.TryGetValue("infs", out var infs) || string.IsNullOrWhiteSpace(infs)) throw new FriendlyException("这次安装没有新增驱动包，无法自动撤销。");
            var errors = new List<string>();
            foreach (var inf in infs.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                // v1.11.0 检查：历史记录文件里的驱动包名只接受 oemNN.inf（第三方驱动包的系统命名），防止记录被改后删到别的包
                if (!IsOemInf(inf)) { errors.Add($"{inf}：不是第三方驱动包名，已跳过"); continue; }
                var r = await RunPnputilAsync($"/delete-driver {inf} /uninstall /force");
                if (!r.Ok) errors.Add($"{inf}：{r.Message}");
            }
            await ScanCoreAsync();
            if (errors.Count > 0) throw new FriendlyException("部分驱动包删除失败：" + string.Join("；", errors));
        });
        HistoryService.RegisterUndoWarning(KindDriverInstall, e =>
            $"会删除这次安装的驱动包（{(e.Data.TryGetValue("infs", out var v) ? v : "")}），设备改用驱动库里的其他版本；没有其他版本时可能暂时变成通用驱动，建议之后重启电脑。");
        HistoryService.RegisterUndo(KindRollback, async e =>
        {
            if (!e.Data.TryGetValue("backup", out var dir) || !Directory.Exists(dir)) throw new FriendlyException("找不到回滚前导出的驱动备份，无法撤销。");
            var r = await RunPnputilAsync($"/add-driver \"{Path.Combine(dir, "*.inf")}\" /subdirs /install");
            if (!r.Ok) throw new FriendlyException("重新安装备份的驱动失败：" + r.Message);
        });
        HistoryService.RegisterUndoWarning(KindRollback, _ => "会把回滚前备份的较新驱动重新安装回去。");
    }

    public static void EnsureRegistered() { }

    // ───────────────────────── 单项操作 ─────────────────────────

    /// <summary>启用被禁用的设备（代码 22）。</summary>
    public static async Task<DeviceFixResult> EnableAsync(ProblemDevice d)
    {
        DeviceFixResult r;
        if (ModernPnputil) r = await RunPnputilAsync($"/enable-device \"{d.DeviceId}\"");
        else r = await PnpCmdletAsync("Enable-PnpDevice", d.DeviceId);
        if (!r.Ok) return r;
        var after = await QueryCodeAsync(d.DeviceId);
        Shell.RunOnUi(() => HistoryService.Add(new HistoryEntry
        {
            Kind = KindEnable, Title = $"启用设备「{d.Name}」", FromLabel = "已禁用", ToLabel = "已启用",
            Data = new() { ["id"] = d.DeviceId, ["name"] = d.Name },
        }));
        return Finish(r, after, "设备已启用");
    }

    /// <summary>移除设备记录（残留 / 幽灵设备；或重新安装驱动的第一步）。</summary>
    public static async Task<DeviceFixResult> RemoveAsync(ProblemDevice d, bool record = true)
    {
        if (!ModernPnputil)
            return new(false, false, $"当前系统（内部版本 {SystemActions.OsBuild}）的 pnputil 不支持移除设备（需要 Windows 10 2004 及以上）。请打开设备管理器 → 「查看」→「显示隐藏的设备」，右键该设备选择「卸载设备」。");
        var r = await RunPnputilAsync($"/remove-device \"{d.DeviceId}\"");
        if (r.Ok && record)
            Shell.RunOnUi(() => HistoryService.Add(new HistoryEntry
            {
                Kind = "oneway", Title = $"清理残留设备「{d.Name}」", FromLabel = d.CodeText, ToLabel = "已移除设备记录（重新连接设备会自动恢复）",
                Data = new() { ["id"] = d.DeviceId },
            }));
        return r.Ok ? r with { Message = "已移除设备记录" } : r;
    }

    /// <summary>重新扫描硬件改动（让 Windows 重新识别设备并匹配驱动）。</summary>
    public static Task<DeviceFixResult> ScanAsync() => ScanCoreAsync();

    /// <summary>重新安装驱动：移除设备 → 重新扫描硬件，让 Windows 从本机驱动库重新匹配驱动。</summary>
    public static async Task<DeviceFixResult> ReinstallAsync(ProblemDevice d, Action<string>? output = null)
    {
        if (!ModernPnputil)
        {
            // 老系统：只能重新扫描（对「需要重新枚举」的问题有效）
            output?.Invoke("当前系统不支持命令行移除设备，改为重新扫描硬件…");
            var s = await ScanCoreAsync();
            var c = await QueryCodeAsync(d.DeviceId);
            return Finish(s, c, "已重新扫描硬件");
        }
        output?.Invoke($"正在移除设备「{d.Name}」…");
        var rm = await RemoveAsync(d, record: false);
        if (!rm.Ok) return rm;
        output?.Invoke("正在重新扫描硬件并匹配驱动…");
        var scan = await ScanCoreAsync();
        await Task.Delay(2500); // 设备重新枚举、驱动安装需要一点时间
        var code = await QueryCodeAsync(d.DeviceId);
        Shell.RunOnUi(() => HistoryService.Add(new HistoryEntry
        {
            Kind = "oneway", Title = $"重新安装设备驱动「{d.Name}」", FromLabel = d.CodeText,
            ToLabel = code == 0 ? "工作正常" : code == null ? "设备未重新出现（可能需要重启或重新插拔）" : DriverUpdateService.ErrorText(code.Value),
            Data = new() { ["id"] = d.DeviceId },
        }));
        return Finish(rm.RebootRequired || scan.RebootRequired ? rm with { RebootRequired = true } : rm, code, "已重新安装驱动");
    }

    /// <summary>驱动库里同一驱动（同一原始 INF、同一设备类）比当前版本旧的包；没有则返回 null。</summary>
    public static StorePackage? FindRollbackCandidate(string currentInf, IReadOnlyList<StorePackage> store)
    {
        if (string.IsNullOrEmpty(currentInf) || !currentInf.StartsWith("oem", StringComparison.OrdinalIgnoreCase)) return null;
        var cur = store.FirstOrDefault(p => p.PublishedName.Equals(currentInf, StringComparison.OrdinalIgnoreCase));
        if (cur == null) return null;
        return store.Where(p => !ReferenceEquals(p, cur) &&
                                p.OriginalName.Equals(cur.OriginalName, StringComparison.OrdinalIgnoreCase) &&
                                p.ClassGuid.Equals(cur.ClassGuid, StringComparison.OrdinalIgnoreCase) &&
                                IsOlder(p, cur))
                    .OrderByDescending(p => p.Date).ThenByDescending(p => p.Version).FirstOrDefault();
    }

    private static bool IsOlder(StorePackage a, StorePackage b)
    {
        if (a.Version != null && b.Version != null && a.Version != b.Version) return a.Version < b.Version;
        if (a.Date.HasValue && b.Date.HasValue) return a.Date < b.Date;
        return false;
    }

    /// <summary>回滚驱动：导出当前驱动包备份 → 删除当前包（设备改用驱动库里的旧版本）→ 重新扫描。</summary>
    public static bool IsOemInf(string? inf) => inf != null && System.Text.RegularExpressions.Regex.IsMatch(inf.Trim(), @"^oem\d{1,5}\.inf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static async Task<DeviceFixResult> RollbackAsync(string deviceName, string deviceId, string currentInf, StorePackage older)
    {
        if (!IsOemInf(currentInf)) return new(false, false, $"当前驱动 {currentInf} 是 Windows 自带的驱动包，不能回滚删除。");
        var dir = Path.Combine(AppInfo.BackupDir, "driver-rollback", $"{DateTime.Now:yyyyMMdd-HHmmss}-{currentInf}");
        Directory.CreateDirectory(dir);
        var ex = await RunPnputilAsync($"/export-driver {currentInf} \"{dir}\"");
        if (!ex.Ok) return ex with { Message = "导出当前驱动备份失败，已停止回滚（没有做任何修改）：" + ex.Message };
        var del = await RunPnputilAsync($"/delete-driver {currentInf} /uninstall /force");
        if (!del.Ok) return del with { Message = "删除当前驱动包失败：" + del.Message };
        await ScanCoreAsync();
        await Task.Delay(1500);
        var code = await QueryCodeAsync(deviceId);
        Shell.RunOnUi(() => HistoryService.Add(new HistoryEntry
        {
            Kind = KindRollback, Title = $"回滚驱动「{deviceName}」", FromLabel = currentInf, ToLabel = $"{older.PublishedName}（{older.VersionText}）",
            Data = new() { ["backup"] = dir, ["inf"] = currentInf, ["id"] = deviceId },
        }));
        return Finish(del, code, $"已回滚到 {older.VersionText}");
    }

    // ───────────────────────── 驱动库 ─────────────────────────

    /// <summary>
    /// 读取驱动库里的第三方驱动包（Get-WindowsDriver -Online，输出不随系统语言变化）：发布名、原始 INF、提供商、类 GUID、日期、版本。
    /// </summary>
    public static async Task<List<StorePackage>> EnumDriverStoreAsync()
    {
        const string script = """
            try {
              $d = @(Get-WindowsDriver -Online -ErrorAction Stop | ForEach-Object {
                [pscustomobject]@{ P=[string]$_.Driver; O=[string]([IO.Path]::GetFileName($_.OriginalFileName)); V=[string]$_.ProviderName; G=[string]$_.ClassGuid;
                  D=$(if ($_.Date) { ([datetime]$_.Date).ToString('yyyy-MM-dd') } else { '' }); Ver=[string]$_.Version } })
              'JSON:' + (ConvertTo-Json -InputObject $d -Depth 2 -Compress)
            } catch { 'ERR:' + $_.Exception.Message }
            """;
        var list = new List<StorePackage>();
        try
        {
            var r = await ProcessRunner.PowerShellAsync(script, 180_000);
            var line = r.StdOut.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("JSON:"));
            if (line == null) return list;
            using var doc = System.Text.Json.JsonDocument.Parse(line[5..]);
            var root = doc.RootElement;
            var items = root.ValueKind == System.Text.Json.JsonValueKind.Array ? root.EnumerateArray().ToList() : new List<System.Text.Json.JsonElement> { root };
            foreach (var e in items)
            {
                if (e.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                var date = DateTime.TryParse(DriverUpdateService.Str(e, "D"), out var dt) ? dt : (DateTime?)null;
                var ver = System.Version.TryParse(DriverUpdateService.Str(e, "Ver"), out var v) ? v : null;
                list.Add(new StorePackage(DriverUpdateService.Str(e, "P"), DriverUpdateService.Str(e, "O"), DriverUpdateService.Str(e, "V"), DriverUpdateService.Str(e, "G"), date, ver));
            }
        }
        catch (Exception e) { Logger.Warn("读取驱动库失败：" + e.Message); }
        return list;
    }

    // ───────────────────────── 底层 ─────────────────────────

    internal static async Task<DeviceFixResult> RunPnputilAsync(string args)
    {
        var r = await ProcessRunner.RunAsync(Pnputil, args, 180_000);
        return r.ExitCode switch
        {
            0 => new(true, false, "完成"),
            3010 => new(true, true, "完成（需要重启电脑才能生效）"),
            _ => new(false, false, ExplainPnputil(r.ExitCode, r.Combined)),
        };
    }

    private static async Task<DeviceFixResult> DisableCoreAsync(string id) =>
        ModernPnputil ? await RunPnputilAsync($"/disable-device \"{id}\"") : await PnpCmdletAsync("Disable-PnpDevice", id);

    private static async Task<DeviceFixResult> PnpCmdletAsync(string cmdlet, string id)
    {
        var script = $$"""
            try { {{cmdlet}} -InstanceId '{{id.Replace("'", "''")}}' -Confirm:$false -ErrorAction Stop; 'OK' }
            catch { 'ERR:' + ('0x{0:X8} ' -f $_.Exception.HResult) + $_.Exception.Message }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 60_000);
        var o = r.StdOut.Trim();
        if (o.Contains("OK")) return new(true, false, "完成");
        var err = o.Split('\n').FirstOrDefault(l => l.StartsWith("ERR:"))?[4..] ?? ProcessRunner.Shorten(r.Combined);
        return new(false, false, ExplainHresult(err));
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out uint devInst, string? id, uint flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Reenumerate_DevNode(uint devInst, uint flags);

    private static async Task<DeviceFixResult> ScanCoreAsync()
    {
        if (ModernPnputil) return await RunPnputilAsync("/scan-devices");
        return await Task.Run(() =>
        {
            try
            {
                var cr = CM_Locate_DevNodeW(out var root, null, 0);
                if (cr != 0) return new DeviceFixResult(false, false, $"找不到设备树根节点（CONFIGRET {cr}）");
                cr = CM_Reenumerate_DevNode(root, 0x4 /* CM_REENUMERATE_RETRY_INSTALLATION */);
                return cr == 0 ? new DeviceFixResult(true, false, "已重新扫描硬件") : new DeviceFixResult(false, false, $"重新扫描硬件失败（CONFIGRET {cr}）");
            }
            catch (Exception e) { return new DeviceFixResult(false, false, e.Message); }
        });
    }

    /// <summary>设备当前的问题代码：0 正常，null 设备不存在 / 读不到。</summary>
    public static async Task<int?> QueryCodeAsync(string id)
    {
        var script = $$"""
            try { $d = Get-PnpDevice -InstanceId '{{id.Replace("'", "''")}}' -ErrorAction Stop; 'CODE:' + [int]$d.ConfigManagerErrorCode } catch { 'NONE' }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 60_000);
        var line = r.StdOut.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("CODE:"));
        return line != null && int.TryParse(line[5..], out var c) ? c : null;
    }

    private static DeviceFixResult Finish(DeviceFixResult op, int? codeAfter, string okText)
    {
        if (codeAfter == 0) return new(true, op.RebootRequired, okText + "，设备工作正常" + (op.RebootRequired ? "（需重启生效）" : ""), 0);
        if (codeAfter == 14 || op.RebootRequired) return new(true, true, okText + "，需重启电脑生效", codeAfter);
        if (codeAfter == null) return new(true, op.RebootRequired, okText + "（设备暂未重新出现，可能需要重新插拔或重启）", null);
        return new(false, op.RebootRequired, $"{okText}，但设备仍有问题：{DriverUpdateService.ErrorText(codeAfter.Value)}", codeAfter);
    }

    /// <summary>pnputil 退出码 → 中文原因。</summary>
    public static string ExplainPnputil(int code, string output)
    {
        var reason = code switch
        {
            5 => "拒绝访问，请以管理员身份运行本程序",
            2 or 3 => "找不到指定的文件或驱动包",
            87 => "参数无效（当前系统的 pnputil 可能不支持这个操作）",
            259 => "没有找到适合这个设备的驱动（驱动库里没有匹配项）",
            1168 => "找不到这个设备或驱动包（可能已被移除）",
            1223 => "操作被取消",
            1641 or 3010 => "需要重启电脑",
            unchecked((int)0xE0000203) => "设备不存在（可能已拔出）",
            unchecked((int)0xE000022F) => "驱动包没有有效的数字签名，系统拒绝安装",
            unchecked((int)0xE0000247) => "驱动程序被阻止（与系统存在已知兼容性问题）",
            unchecked((int)0x800F0247) or unchecked((int)0x800F024B) => "驱动包与本机硬件或系统版本不兼容",
            _ => "",
        };
        var detail = ProcessRunner.Shorten(output.Trim(), 160);
        return reason.Length > 0 ? $"{reason}（代码 {code}）" : $"pnputil 返回代码 {code}：{detail}";
    }

    private static string ExplainHresult(string raw)
    {
        if (raw.Contains("0x80070005")) return "拒绝访问，请以管理员身份运行本程序。（" + raw.Trim() + "）";
        if (raw.Contains("0x80041010") || raw.Contains("not recognized") || raw.Contains("无法将")) return "当前系统缺少 PnpDevice 模块。（" + raw.Trim() + "）";
        return raw.Trim();
    }
}

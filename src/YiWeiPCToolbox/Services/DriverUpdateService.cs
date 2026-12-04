using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Tweaks;

namespace YiWeiPCToolbox.Services;

/// <summary>已安装的设备驱动（来自 Win32_PnPSignedDriver）。</summary>
public sealed class InstalledDriver
{
    public string Device { get; init; } = "";
    public string DeviceClass { get; init; } = "";
    public string Vendor { get; init; } = "";
    public string Version { get; init; } = "";
    public string Date { get; init; } = "";
    public string Signer { get; init; } = "";
    public string Inf { get; init; } = "";
    public string DeviceId { get; init; } = "";
    public bool? IsSigned { get; init; }
    public bool HasProblem { get; set; }
    public string ProblemText { get; set; } = "";

    public string ClassText => DriverUpdateService.ClassName(DeviceClass);
    public string SubText => string.Join(" · ", new[]
    {
        Vendor, Version.Length > 0 ? "版本 " + Version : "", Date.Length > 0 ? "日期 " + Date : "",
    }.Where(s => s.Length > 0));
    public string SignerText => Signer.Length > 0 ? "签名：" + Signer : IsSigned == false ? "未签名" : "签名：无法读取";
}

/// <summary>有问题的设备（Win32_PnPEntity.ConfigManagerErrorCode ≠ 0）。</summary>
public sealed class ProblemDevice
{
    public string Name { get; init; } = "";
    public string DeviceId { get; init; } = "";
    public int Code { get; init; }
    public string ClassName { get; init; } = "";
    public string CodeText => DriverUpdateService.ErrorText(Code);
}

/// <summary>Windows 更新提供的可用驱动。</summary>
public sealed partial class DriverUpdate : ObservableObject
{
    public string UpdateId { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string DriverClass { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string Model { get; init; } = "";
    public string Provider { get; init; } = "";
    public string VerDate { get; init; } = "";
    public long Size { get; init; }
    public bool RebootRequired { get; init; }

    [ObservableProperty] private bool _isChecked = true;
    [ObservableProperty] private string _status = "";

    public string SizeText => Size > 0 ? SystemInfoService.FormatBytes(Size) : "大小未知";
    public string SubText => string.Join(" · ", new[]
    {
        Provider.Length > 0 ? Provider : Manufacturer, DriverClass.Length > 0 ? DriverUpdateService.ClassName(DriverClass) : "",
        VerDate.Length > 0 ? "驱动日期 " + VerDate : "", SizeText,
    }.Where(s => s.Length > 0));
}

public sealed record DriverInstallResult(int Ok, int Failed, bool RebootRequired, IReadOnlyList<string> Messages);

/// <summary>
/// 驱动监测与更新：
/// • 已安装驱动：WMI Win32_PnPSignedDriver；问题设备：Win32_PnPEntity.ConfigManagerErrorCode。
/// • 可用更新：只使用 Windows 自带的 Windows 更新代理（Microsoft.Update.Session COM 接口），
///   搜索条件 IsInstalled=0 and Type='Driver'，下载与安装都由 Windows 更新完成，不使用任何第三方驱动库。
/// 全部通过 Windows PowerShell 调用，输出 JSON 后解析。
/// </summary>
public static class DriverUpdateService
{
    public static async Task<(List<InstalledDriver> Drivers, List<ProblemDevice> Problems)> LoadAsync()
    {
        const string script = """
            $ErrorActionPreference = 'Stop'
            $drv = @(Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceName } | ForEach-Object {
              $d = ''
              if ($_.DriverDate) { try { $d = ([datetime]$_.DriverDate).ToString('yyyy-MM-dd') } catch {} }
              [pscustomobject]@{ Device=[string]$_.DeviceName; Class=[string]$_.DeviceClass; Vendor=[string]$_.Manufacturer; Provider=[string]$_.DriverProviderName;
                Version=[string]$_.DriverVersion; Date=$d; Signer=[string]$_.Signer; Inf=[string]$_.InfName; Id=[string]$_.DeviceID; Signed=$_.IsSigned }
            })
            $bad = @(Get-CimInstance Win32_PnPEntity | Where-Object { $_.ConfigManagerErrorCode -ne 0 -and $_.ConfigManagerErrorCode -ne $null } | ForEach-Object {
              [pscustomobject]@{ Name=[string]$(if ($_.Name) { $_.Name } else { $_.DeviceID }); Id=[string]$_.DeviceID; Code=[int]$_.ConfigManagerErrorCode; Class=[string]$_.PNPClass }
            })
            [pscustomobject]@{ Drivers=$drv; Problems=$bad } | ConvertTo-Json -Depth 4 -Compress
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 180_000);
        var json = ExtractJson(r.StdOut);
        if (json == null) throw new FriendlyException("读取驱动列表失败：" + ProcessRunner.Shorten(r.Combined));
        using var doc = JsonDocument.Parse(json);
        var drivers = new List<InstalledDriver>();
        foreach (var e in Arr(doc.RootElement, "Drivers"))
        {
            var provider = Str(e, "Provider");
            drivers.Add(new InstalledDriver
            {
                Device = Str(e, "Device"), DeviceClass = Str(e, "Class"),
                Vendor = provider.Length > 0 ? provider : Str(e, "Vendor"),
                Version = Str(e, "Version"), Date = Str(e, "Date"), Signer = Str(e, "Signer"),
                Inf = Str(e, "Inf"), DeviceId = Str(e, "Id"),
                IsSigned = e.TryGetProperty("Signed", out var s) && s.ValueKind is JsonValueKind.True or JsonValueKind.False ? s.GetBoolean() : null,
            });
        }
        var problems = new List<ProblemDevice>();
        foreach (var e in Arr(doc.RootElement, "Problems"))
        {
            problems.Add(new ProblemDevice
            {
                Name = Str(e, "Name"), DeviceId = Str(e, "Id"), ClassName = Str(e, "Class"),
                Code = e.TryGetProperty("Code", out var c) && c.TryGetInt32(out var ci) ? ci : 0,
            });
        }
        var byId = problems.Where(p => p.DeviceId.Length > 0).GroupBy(p => p.DeviceId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var d in drivers)
        {
            if (d.DeviceId.Length > 0 && byId.TryGetValue(d.DeviceId, out var p))
            {
                d.HasProblem = true;
                d.ProblemText = p.CodeText;
            }
        }
        var ordered = drivers.OrderByDescending(d => d.HasProblem).ThenBy(d => d.ClassText).ThenBy(d => d.Device).ToList();
        AppSettings.Current.DriverProblemCount = problems.Count(p => p.Code != 22 && p.Code != 45);
        AppSettings.Current.Save();
        return (ordered, problems);
    }

    /// <summary>通过 Windows 更新搜索可用的驱动更新（可能需要 1~5 分钟）。</summary>
    public static async Task<List<DriverUpdate>> SearchAsync(Action<string>? output, CancellationToken ct)
    {
        const string script = """
            $ErrorActionPreference = 'Stop'
            try {
              $session = New-Object -ComObject Microsoft.Update.Session
              $session.ClientApplicationID = 'YiWeiPCToolbox'
              $searcher = $session.CreateUpdateSearcher()
              Write-Output 'STAGE:正在连接 Windows 更新并搜索驱动，可能需要几分钟…'
              $res = $searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0")
              $list = @()
              foreach ($u in $res.Updates) {
                $vd = ''
                try { if ($u.DriverVerDate) { $vd = ([datetime]$u.DriverVerDate).ToString('yyyy-MM-dd') } } catch {}
                $list += [pscustomobject]@{ Id=[string]$u.Identity.UpdateID; Title=[string]$u.Title; Desc=[string]$u.Description; Class=[string]$u.DriverClass;
                  Mfr=[string]$u.DriverManufacturer; Model=[string]$u.DriverModel; Provider=[string]$u.DriverProvider; Date=$vd;
                  Size=[int64]$u.MaxDownloadSize; Reboot=[bool]$u.RebootRequired }
              }
              Write-Output ('JSON:' + (ConvertTo-Json -InputObject @($list) -Depth 3 -Compress))
            } catch {
              Write-Output ('ERR:' + ('0x{0:X8} ' -f $_.Exception.HResult) + $_.Exception.Message)
            }
            """;
        var r = await ProcessRunner.PowerShellAsync(script, 900_000, line =>
        {
            if (line.StartsWith("STAGE:")) output?.Invoke(line[6..]);
        }, ct);
        var lines = r.StdOut.Split('\n').Select(l => l.Trim()).ToList();
        var err = lines.FirstOrDefault(l => l.StartsWith("ERR:"));
        if (err != null) throw new FriendlyException("搜索驱动更新失败：" + ExplainWuError(err[4..]));
        var jl = lines.FirstOrDefault(l => l.StartsWith("JSON:"));
        if (jl == null) throw new FriendlyException("搜索驱动更新失败：" + ProcessRunner.Shorten(r.Combined));
        using var doc = JsonDocument.Parse(jl[5..]);
        var list = new List<DriverUpdate>();
        var root = doc.RootElement;
        IEnumerable<JsonElement> items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : root.ValueKind == JsonValueKind.Object ? new[] { root } : Array.Empty<JsonElement>();
        foreach (var e in items)
        {
            list.Add(new DriverUpdate
            {
                UpdateId = Str(e, "Id"), Title = Str(e, "Title"), Description = Str(e, "Desc"), DriverClass = Str(e, "Class"),
                Manufacturer = Str(e, "Mfr"), Model = Str(e, "Model"), Provider = Str(e, "Provider"), VerDate = Str(e, "Date"),
                Size = e.TryGetProperty("Size", out var s) && s.TryGetInt64(out var sv) ? sv : 0,
                RebootRequired = e.TryGetProperty("Reboot", out var rb) && rb.ValueKind == JsonValueKind.True,
            });
        }
        AppSettings.Current.DriverLastChecked = DateTime.Now;
        AppSettings.Current.DriverUpdateCount = list.Count;
        AppSettings.Current.Save();
        Logger.Info($"Windows 更新提供 {list.Count} 个驱动更新");
        return list;
    }

    /// <summary>逐个下载并安装选中的驱动更新，进度通过 output 实时输出（第 i/n 个、下载 / 安装阶段）。</summary>
    public static async Task<DriverInstallResult> InstallAsync(IReadOnlyList<DriverUpdate> items, Action<string> output, Action<DriverUpdate, string>? status, CancellationToken ct)
    {
        if (items.Count == 0) return new DriverInstallResult(0, 0, false, Array.Empty<string>());
        var ids = string.Join(",", items.Select(i => "'" + i.UpdateId.Replace("'", "") + "'"));
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $want = @({{ids}})
            try {
              $session = New-Object -ComObject Microsoft.Update.Session
              $session.ClientApplicationID = 'YiWeiPCToolbox'
              Write-Output 'STAGE:正在重新获取更新信息…'
              $res = $session.CreateUpdateSearcher().Search("IsInstalled=0 and Type='Driver' and IsHidden=0")
              $sel = @($res.Updates | Where-Object { $want -contains $_.Identity.UpdateID })
              $n = $sel.Count; $i = 0
              if ($n -eq 0) { Write-Output 'ERR:选中的更新已不在可用列表中（可能已被安装或撤回）'; return }
              foreach ($u in $sel) {
                $i++
                $id = $u.Identity.UpdateID
                try {
                  if (-not $u.EulaAccepted) { $u.AcceptEula() }
                  $coll = New-Object -ComObject Microsoft.Update.UpdateColl
                  [void]$coll.Add($u)
                  if (-not $u.IsDownloaded) {
                    Write-Output ("PROG:$id|下载中|第 $i/$n 个：正在下载 " + $u.Title)
                    $dl = $session.CreateUpdateDownloader(); $dl.Updates = $coll
                    $dr = $dl.Download()
                    if ($dr.ResultCode -ne 2 -and $dr.ResultCode -ne 3) { Write-Output ("DONE:$id|0|0|下载失败，结果码 " + $dr.ResultCode); continue }
                  }
                  Write-Output ("PROG:$id|安装中|第 $i/$n 个：正在安装 " + $u.Title)
                  $ins = $session.CreateUpdateInstaller(); $ins.Updates = $coll
                  $ir = $ins.Install()
                  $ok = if ($ir.ResultCode -eq 2 -or $ir.ResultCode -eq 3) { 1 } else { 0 }
                  $rb = if ($ir.RebootRequired) { 1 } else { 0 }
                  Write-Output ("DONE:$id|$ok|$rb|结果码 " + $ir.ResultCode + ('，HRESULT 0x{0:X8}' -f $ir.HResult))
                } catch {
                  Write-Output ("DONE:$id|0|0|" + ('0x{0:X8} ' -f $_.Exception.HResult) + $_.Exception.Message)
                }
              }
            } catch {
              Write-Output ('ERR:' + ('0x{0:X8} ' -f $_.Exception.HResult) + $_.Exception.Message)
            }
            """;
        var map = items.ToDictionary(i => i.UpdateId, StringComparer.OrdinalIgnoreCase);
        int ok = 0, fail = 0;
        var reboot = false;
        var msgs = new List<string>();
        string? fatal = null;
        await ProcessRunner.PowerShellAsync(script, 7_200_000, line =>
        {
            line = line.Trim();
            if (line.StartsWith("STAGE:")) output(line[6..]);
            else if (line.StartsWith("PROG:"))
            {
                var p = line[5..].Split('|', 3);
                if (p.Length == 3)
                {
                    output(p[2]);
                    if (map.TryGetValue(p[0], out var u)) Shell.RunOnUi(() => { u.Status = p[1]; status?.Invoke(u, p[1]); });
                }
            }
            else if (line.StartsWith("DONE:"))
            {
                var p = line[5..].Split('|', 4);
                if (p.Length < 4) return;
                var success = p[1] == "1";
                if (success) ok++; else fail++;
                if (p[2] == "1") reboot = true;
                map.TryGetValue(p[0], out var u);
                var title = u?.Title ?? p[0];
                var text = success ? "安装成功" : "失败：" + ExplainWuError(p[3]);
                output($"{title}：{text}");
                msgs.Add($"{title}：{text}");
                if (u != null) Shell.RunOnUi(() => u.Status = success ? "已安装" : "失败");
            }
            else if (line.StartsWith("ERR:")) fatal = ExplainWuError(line[4..]);
        }, ct);
        if (fatal != null && ok == 0 && fail == 0) throw new FriendlyException("安装驱动更新失败：" + fatal);
        Logger.Info($"驱动更新安装完成：成功 {ok}，失败 {fail}{(reboot ? "，需要重启" : "")}");
        Shell.RunOnUi(() => HistoryService.Add(new HistoryEntry { Kind = "oneway", Title = "安装驱动更新（Windows 更新）", FromLabel = "—", ToLabel = $"成功 {ok} 个，失败 {fail} 个" }));
        return new DriverInstallResult(ok, fail, reboot, msgs);
    }

    private static string ExplainWuError(string raw)
    {
        raw = raw.Trim();
        if (raw.Contains("0x8024402C") || raw.Contains("0x80072EE7") || raw.Contains("0x80072EFD")) return "无法连接 Windows 更新服务器，请检查网络。（" + raw + "）";
        if (raw.Contains("0x80240438") || raw.Contains("0x8024401C")) return "连接 Windows 更新超时或被代理拦截。（" + raw + "）";
        if (raw.Contains("0x8024002E")) return "Windows 更新服务被组策略禁用。（" + raw + "）";
        if (raw.Contains("0x80070422")) return "Windows 更新服务（wuauserv）已被禁用，请先在「服务优化」中启用。（" + raw + "）";
        if (raw.Contains("0x80240024")) return "没有可用的更新。";
        if (raw.Contains("0x80070005")) return "拒绝访问，请以管理员身份运行本程序。（" + raw + "）";
        if (raw.Contains("0x8024001E")) return "操作被取消或服务正在关闭。（" + raw + "）";
        return raw;
    }

    public static string ErrorText(int code) => code switch
    {
        1 => "设备配置不正确（代码 1）",
        3 => "驱动程序可能已损坏，或系统内存不足（代码 3）",
        10 => "设备无法启动（代码 10）",
        12 => "找不到足够的可用资源（代码 12）",
        14 => "需要重启电脑后才能正常工作（代码 14）",
        18 => "需要重新安装驱动程序（代码 18）",
        19 => "注册表中的配置信息损坏（代码 19）",
        21 => "系统正在删除此设备（代码 21）",
        22 => "设备已被禁用（代码 22）",
        24 => "设备不存在、工作不正常或未安装全部驱动（代码 24）",
        28 => "未安装驱动程序（代码 28）",
        29 => "设备固件未提供所需资源，已被禁用（代码 29）",
        31 => "设备工作不正常，无法加载所需驱动（代码 31）",
        32 => "驱动服务被禁用（代码 32）",
        33 => "无法确定设备所需的资源（代码 33）",
        34 => "需要手动配置设备（代码 34）",
        35 => "主板固件缺少该设备的信息（代码 35）",
        37 => "驱动程序初始化失败（代码 37）",
        38 => "驱动的旧实例仍在内存中，无法加载（代码 38）",
        39 => "驱动程序可能已损坏或缺失（代码 39）",
        40 => "注册表中的服务信息缺失或错误（代码 40）",
        41 => "驱动已加载但找不到硬件设备（代码 41）",
        42 => "系统中已存在重复的设备（代码 42）",
        43 => "设备报告了问题，已被停止（代码 43）",
        44 => "应用程序或服务关闭了此设备（代码 44）",
        45 => "设备当前未连接（代码 45）",
        46 => "系统正在关机，无法访问设备（代码 46）",
        47 => "设备已准备安全移除（代码 47）",
        48 => "驱动程序已被阻止（存在已知兼容性问题）（代码 48）",
        49 => "系统注册表过大，无法启动新设备（代码 49）",
        52 => "驱动程序的数字签名无法验证（代码 52）",
        _ => $"设备存在问题（代码 {code}）",
    };

    public static string ClassName(string cls) => cls.Trim().ToUpperInvariant() switch
    {
        "DISPLAY" => "显卡",
        "NET" => "网卡",
        "MEDIA" => "声音、视频和游戏控制器",
        "AUDIOENDPOINT" => "音频输入和输出",
        "USB" => "USB 控制器",
        "USBDEVICE" => "USB 设备",
        "HDC" => "存储控制器（IDE/SATA）",
        "SCSIADAPTER" => "存储控制器",
        "DISKDRIVE" => "磁盘驱动器",
        "SYSTEM" => "系统设备",
        "PROCESSOR" => "处理器",
        "MONITOR" => "监视器",
        "KEYBOARD" => "键盘",
        "MOUSE" => "鼠标和其他指针设备",
        "HIDCLASS" => "人体学输入设备",
        "BLUETOOTH" => "蓝牙",
        "CAMERA" or "IMAGE" => "摄像头 / 图像设备",
        "PRINTER" or "PRINTQUEUE" => "打印机",
        "BATTERY" => "电池",
        "BIOMETRIC" => "生物识别设备",
        "SOFTWARECOMPONENT" => "软件组件",
        "SOFTWAREDEVICE" => "软件设备",
        "FIRMWARE" => "固件",
        "SECURITYDEVICES" => "安全设备（TPM）",
        "VOLUME" => "存储卷",
        "VOLUMESNAPSHOT" => "存储卷影副本",
        "COMPUTER" => "计算机",
        "PORTS" => "端口（COM 和 LPT）",
        "SENSOR" => "传感器",
        "EXTENSION" => "扩展驱动",
        "WPD" => "便携设备",
        "SMARTCARDREADER" => "智能卡读卡器",
        "NETSERVICE" or "NETTRANS" or "NETCLIENT" => "网络组件",
        "" => "其他",
        _ => cls,
    };

    internal static string? ExtractJson(string s)
    {
        var i = s.IndexOfAny(new[] { '{', '[' });
        return i < 0 ? null : s[i..].Trim();
    }

    internal static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    internal static IEnumerable<JsonElement> Arr(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) yield break;
        if (v.ValueKind == JsonValueKind.Array) foreach (var x in v.EnumerateArray()) yield return x;
        else if (v.ValueKind == JsonValueKind.Object) yield return v;
    }
}

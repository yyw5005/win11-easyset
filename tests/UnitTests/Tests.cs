using System.IO;
using System.Text.RegularExpressions;
using Xunit;
using YiWeiPCToolbox.Core;
using YiWeiPCToolbox.Services;
using YiWeiPCToolbox.Services.Sources;

namespace YiWeiPCToolbox.Tests;

/// <summary>多下载源：校验规则、域名限制、页面取地址、清单格式。</summary>
public class MultiSourceTests
{
    [Fact]
    public void Verification_prefers_sha256_then_publisher_else_refuse()
    {
        Assert.Equal("sha256", MultiSource.VerificationRule(new string('a', 64), Array.Empty<string>()));
        Assert.Equal("sha256", MultiSource.VerificationRule(new string('a', 64), new[] { "X" }));
        Assert.Equal("publisher", MultiSource.VerificationRule(null, new[] { "Tencent Technology (Shenzhen) Company Limited" }));
        Assert.Equal("publisher", MultiSource.VerificationRule("short", new[] { "X" }));
        Assert.Null(MultiSource.VerificationRule(null, Array.Empty<string>()));
    }

    [Theory]
    [InlineData("https://dldir1v6.qq.com/weixin/a.exe", "qq.com", true)]
    [InlineData("https://qq.com/a.exe", "qq.com", true)]
    [InlineData("https://evilqq.com/a.exe", "qq.com", false)]
    [InlineData("https://qq.com.evil.cn/a.exe", "qq.com", false)]
    [InlineData("ftp://qq.com/a.exe", "qq.com", false)]
    public void Host_allow_list_is_suffix_on_label_boundary(string url, string host, bool ok) =>
        Assert.Equal(ok, MultiSource.HostAllowed(url, new[] { host }));

    // v1.11.0 检查：清单里的包名 / 商店 ID 会拼进命令行，只允许安全字符
    [Theory]
    [InlineData("extras/vscode", true)]
    [InlineData("9NKSQGP7F2NH", true)]
    [InlineData("Git.Git", true)]
    [InlineData("vscode; Remove-Item C:\\ -Recurse", false)]
    [InlineData("a $(calc)", false)]
    [InlineData("", false)]
    [InlineData("-rf", false)]
    public void Package_ids_must_be_safe(string id, bool ok) => Assert.Equal(ok, MultiSource.IsSafeId(id));

    [Fact]
    public void Manifest_ids_are_all_safe()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "software-sources.json");
        if (!File.Exists(path)) return;
        foreach (Match m in Regex.Matches(File.ReadAllText(path), "\"(scoop|choco|msStore)\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase))
            Assert.True(MultiSource.IsSafeId(m.Groups[2].Value), m.Value);
    }

    [Fact]
    public void Page_pick_max_version()
    {
        var html = "a https://download.z.weixin.qq.com/app/win/WeTypeSetup_1.2.3.655_3.exe b https://download.z.weixin.qq.com/app/win/WeTypeSetup_3.0.4.12_3.exe c https://download.z.weixin.qq.com/app/win/WeTypeSetup_3.0.3.11_17.exe";
        var r = new OfficialRule { Type = "page", Regex = @"https://download\.z\.weixin\.qq\.com/app/win/WeTypeSetup_[0-9._]+\.exe", Pick = "max", Version = "WeTypeSetup_([0-9.]+)_" };
        Assert.EndsWith("WeTypeSetup_3.0.4.12_3.exe", MultiSource.PickFromPage(html, r));
    }

    [Fact]
    public void Page_regex_group_and_escaped_slashes()
    {
        var js = "{\"ntDownloadX64Url\":\"https:\\/\\/qqdl.gtimg.cn\\/qqfile\\/QQ_9.9.36_x64.exe\"}";
        var r = new OfficialRule { Type = "page", Regex = "\"ntDownloadX64Url\"\\s*:\\s*\"(https:[^\"]+\\.exe)\"" };
        Assert.Equal("https://qqdl.gtimg.cn/qqfile/QQ_9.9.36_x64.exe", MultiSource.PickFromPage(js, r));
    }

    [Fact]
    public void Json_path()
    {
        using var d = System.Text.Json.JsonDocument.Parse("{\"data\":{\"downloadUrl\":\"https://x/y.exe\",\"n\":3}}");
        Assert.Equal("https://x/y.exe", MultiSource.JsonPath(d.RootElement, "data.downloadUrl"));
        Assert.Equal("3", MultiSource.JsonPath(d.RootElement, "data.n"));
        Assert.Null(MultiSource.JsonPath(d.RootElement, "data.missing"));
    }

    [Fact]
    public void Source_order_respects_settings_and_disabled()
    {
        var o = MultiSource.Order(new[] { "github", "winget" }, new[] { "choco" });
        Assert.Equal(SourceKind.Github, o[0]);
        Assert.Equal(SourceKind.Winget, o[1]);
        Assert.DoesNotContain(SourceKind.Choco, o);
        Assert.Contains(SourceKind.Official, o);
    }

    [Fact]
    public void Repo_manifest_is_valid_and_every_regex_compiles()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "software-sources.json");
        var m = SourceManifest.Parse(File.ReadAllText(path));
        Assert.True(m.Items.Count >= 30);
        foreach (var e in m.Items)
        {
            if (e.Match != null) _ = new Regex(e.Match);
            if (e.Github != null) _ = new Regex(e.Github.Asset);
            if (e.Official?.Regex != null) _ = new Regex(e.Official.Regex);
            if (e.Official?.Version != null) _ = new Regex(e.Official.Version);
            // 没有 GitHub 摘要的官网来源必须写期望的签名发布者
            if (e.Official is { Type: "direct" or "page" or "json" }) Assert.NotEmpty(e.Publisher);
            Assert.DoesNotContain("360", e.Name ?? "");
        }
        Assert.Equal(m.Items.Count, m.Items.Select(i => i.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Embedded_manifest_loads()
    {
        Assert.True(SourceManifest.Current.Items.Count >= 30);
        Assert.NotNull(SourceManifest.Find("Tencent.WeChat"));
    }

    [Fact]
    public void Manifest_rejects_http_and_missing_hosts()
    {
        Assert.ThrowsAny<Exception>(() => SourceManifest.Parse("{\"version\":1,\"items\":[{\"id\":\"a\",\"official\":{\"type\":\"page\",\"url\":\"http://x\",\"regex\":\"x\",\"hosts\":[\"x\"]}}]}"));
        Assert.ThrowsAny<Exception>(() => SourceManifest.Parse("{\"version\":1,\"items\":[{\"id\":\"a\",\"official\":{\"type\":\"page\",\"url\":\"https://x\",\"regex\":\"x\"}}]}"));
        Assert.ThrowsAny<Exception>(() => SourceManifest.Parse("{\"version\":1,\"items\":[]}"));
    }

    [Fact]
    public void Github_release_digest_parsed()
    {
        var json = "{\"tag_name\":\"v1\",\"html_url\":\"h\",\"prerelease\":false,\"assets\":[{\"name\":\"a.exe\",\"size\":3,\"digest\":\"sha256:ABCDEF\",\"browser_download_url\":\"https://github.com/o/r/releases/download/v1/a.exe\"},{\"name\":\"b.exe\",\"size\":1,\"browser_download_url\":\"u\"}]}";
        var r = GithubReleases.Parse("o", "r", json);
        Assert.Equal("abcdef", r.Assets[0].Sha256);
        Assert.Equal("", r.Assets[1].Sha256);
        Assert.True(GithubReleases.IsOfficialAssetUrl(r.Assets[0].Url, "o", "r"));
        Assert.False(GithubReleases.IsOfficialAssetUrl("https://github.com/o/r2/releases/download/v1/a.exe", "o", "r"));
    }

    [Theory]
    [InlineData("Tencent Technology (Shenzhen) Company Limited", "Tencent Technology (Shenzhen) Company Limited", true)]
    [InlineData("NetEase (Hangzhou) Network Co., Ltd", "NetEase (Hangzhou) Network Co.,Ltd", true)]
    [InlineData("Tencent Technology (Shenzhen) Company Limited", "Tencent", true)]
    [InlineData("Evil Corp", "Tencent Technology (Shenzhen) Company Limited", false)]
    [InlineData("Microsoft Corporation Fake", "Microsoft Corp", false)]
    [InlineData("", "Microsoft Corporation", false)]
    public void Publisher_match(string signer, string expected, bool ok) =>
        Assert.Equal(ok, Authenticode.PublisherMatches(signer, new[] { expected }));
}

/// <summary>winget 检测。</summary>
public class WingetTests
{
    [Theory]
    [InlineData("v1.29.380", true)]
    [InlineData("1.9.25200", true)]
    [InlineData("v1.10.0-preview", true)]
    [InlineData("", false)]
    [InlineData("'winget' is not recognized", false)]
    [InlineData("程序无法运行", false)]
    public void Version_text(string s, bool ok) => Assert.Equal(ok, WingetLocator.IsVersionText(s));

    [Fact]
    public void Candidates_include_path_current_and_interactive_user_alias()
    {
        var c = WingetLocator.QuickCandidates(@"C:\A;C:\B", @"C:\Users\admin\AppData\Local", @"C:\Users\me\AppData\Local").ToList();
        Assert.Equal(@"C:\A\winget.exe", c[0]);
        Assert.Contains(@"C:\Users\admin\AppData\Local\Microsoft\WindowsApps\winget.exe", c);
        Assert.Contains(@"C:\Users\me\AppData\Local\Microsoft\WindowsApps\winget.exe", c);
        var same = WingetLocator.QuickCandidates("", @"C:\U\L", @"C:\U\L").ToList();
        Assert.Single(same);
    }
}

/// <summary>驱动：问题代码映射、无害设备建议、角标计数。</summary>
public class DriverTests
{
    [Fact]
    public void Problem_codes_and_soft_states()
    {
        Assert.True(new ProblemDevice { Code = 22 }.IsSoft);
        Assert.True(new ProblemDevice { Code = 45 }.IsSoft);
        Assert.False(new ProblemDevice { Code = 10 }.IsSoft);
        Assert.False(string.IsNullOrWhiteSpace(DriverUpdateService.ErrorText(10)));
        Assert.False(string.IsNullOrWhiteSpace(DriverUpdateService.ErrorText(28)));
    }

    [Fact]
    public void Ti_usb_pd_controller_gets_specific_harmless_advice()
    {
        var a = DeviceAdvice.For(new ProblemDevice { Name = "TPS65988 Device", Code = 10, HardwareIds = new[] { @"ACPI\VEN_TXN&DEV_0000" } });
        Assert.Equal("typec", a.Kind);
        Assert.True(a.LikelyHarmless);
        Assert.DoesNotContain("联想", a.Text);
    }

    [Fact]
    public void Pci_vendor_advice()
    {
        var a = DeviceAdvice.For(new ProblemDevice { Name = "网卡", Code = 28, HardwareIds = new[] { @"PCI\VEN_10EC&DEV_8168" } });
        Assert.Equal("vendor", a.Kind);
        Assert.NotNull(a.Url);
    }

    [Fact]
    public void Badge_is_problems_plus_updates()
    {
        IssueCounts.SetDriverProblems(2);
        IssueCounts.SetDriverUpdates(3);
        Assert.Equal(5, IssueCounts.DriverBadge);
        IssueCounts.SetDriverProblems(1); // 修好一个：计数立即减一
        Assert.Equal(4, IssueCounts.DriverBadge);
        IssueCounts.SetDriverProblems(-5);
        Assert.Equal(3, IssueCounts.DriverBadge);
    }
}

/// <summary>系统锁定项：判定与体检计分。</summary>
public class LockedTests
{
    [Fact]
    public void Lock_errors_are_recognised()
    {
        Assert.True(LockedSettings.IsLockError(new TweakBlockedException("x")));
        Assert.True(LockedSettings.IsLockError(new UnauthorizedAccessException()));
        Assert.True(LockedSettings.IsLockError(new AggregateException(new System.Security.SecurityException())));
        Assert.True(LockedSettings.IsLockError(new Exception("outer", new UnauthorizedAccessException())));
        Assert.False(LockedSettings.IsLockError(new FriendlyException("网络错误")));
        Assert.False(LockedSettings.IsLockError(new InvalidOperationException()));
    }

    [Fact]
    public void Mark_and_clear()
    {
        var key = "test:" + Guid.NewGuid();
        Assert.False(LockedSettings.IsLocked(key));
        LockedSettings.Mark(key);
        Assert.True(LockedSettings.IsLocked(key));
        LockedSettings.Clear(key);
        Assert.False(LockedSettings.IsLocked(key));
    }

    [Fact]
    public void Locked_health_item_never_deducts()
    {
        var items = HealthCheckService.CreateItems();
        var ads = items.First(i => i.Id == "ads");
        ads.Status = CheckStatus.Locked;
        ads.Deduction = 0;
        Assert.Equal("系统已锁定", ads.StatusText);
        Assert.Equal(100, HealthCheckService.Score(items));
        var uac = items.First(i => i.Id == "uac");
        uac.Status = CheckStatus.Bad; uac.Deduction = 15;
        Assert.Equal(85, HealthCheckService.Score(items));
        uac.Deduction = 0; uac.Status = CheckStatus.Good; // 修好就不再扣分
        Assert.Equal(100, HealthCheckService.Score(items));
    }
}

/// <summary>TranslucentTB 依赖解析：只接受官方仓库地址。</summary>
public class TranslucentTbTests
{
    [Fact]
    public void Appinstaller_dependencies_filtered_by_arch_and_official_repo()
    {
        var xml = """
            <AppInstaller><Dependencies>
            <Package Name="Microsoft.VCLibs.140.00" ProcessorArchitecture="x64" Uri="https://github.com/TranslucentTB/TranslucentTB/releases/download/2024.3/vclibs-uwp-x64.appx" />
            <Package Name="Microsoft.UI.Xaml.2.8" ProcessorArchitecture="arm64" Uri="https://github.com/TranslucentTB/TranslucentTB/releases/download/2026.1/winui-arm64.appx" />
            <Package Name="Microsoft.UI.Xaml.2.8" ProcessorArchitecture="x64" Uri="https://evil.example.com/winui-x64.appx" />
            </Dependencies></AppInstaller>
            """;
        var d = TranslucentTbService.ParseAppInstallerDependencies(xml, "x64");
        Assert.Single(d);
        Assert.Equal("Microsoft.VCLibs.140.00", d[0].Name);
    }
}

/// <summary>v1.11.0 检查：GitHub 发布接口返回非 JSON（被代理 / 认证页拦截）时给出可读的错误，大小显示不出现「1 KB」之类的假值。</summary>
public class GithubReleasesTests
{
    [Fact]
    public void Non_json_response_gives_friendly_error()
    {
        var e = Assert.ThrowsAny<Exception>(() => GithubReleases.Parse("a", "b", "<html>blocked</html>"));
        Assert.Contains("GitHub", e.Message);
    }

    [Fact]
    public void Unknown_size_is_not_shown_as_1kb()
    {
        Assert.Equal("未知大小", GithubReleases.Fmt(0));
        Assert.Equal("2.0 MB", GithubReleases.Fmt(2 * 1048576));
    }
}

/// <summary>v1.11.0 检查：驱动回滚 / 撤销只删除第三方驱动包（oemNN.inf）。</summary>
public class DriverPackageNameTests
{
    [Theory]
    [InlineData("oem12.inf", true)]
    [InlineData("OEM3.INF", true)]
    [InlineData("usbstor.inf", false)]
    [InlineData("oem1.inf /force", false)]
    [InlineData("", false)]
    public void Only_oem_inf_can_be_deleted(string inf, bool ok) => Assert.Equal(ok, DeviceRepairService.IsOemInf(inf));
}

/// <summary>v1.11.0：powercfg 「什么都没有」的英文输出换成中文结论（冒烟截图发现英文原文）。</summary>
public class SleepDiagSummaryTests
{
    [Fact]
    public void Empty_results_become_chinese_sentences()
    {
        Assert.Equal("没有程序或设备在阻止睡眠。", Assert.Single(SleepDiagService.SummarizeRequests(new() { "DISPLAY:", "None.", "SYSTEM:", "None." })));
        Assert.Contains("没有唤醒记录", Assert.Single(SleepDiagService.SummarizeLastWake(new() { "Wake History Count - 0" })));
        Assert.Equal("没有已设置的唤醒定时器。", Assert.Single(SleepDiagService.SummarizeTimers(new() { "There are no active wake timers in the system." })));
        Assert.Equal("没有设备被允许唤醒电脑。", Assert.Single(SleepDiagService.SummarizeDevices(new() { "NONE" })));
    }

    [Fact]
    public void Real_entries_are_kept()
    {
        var l = new List<string> { "DISPLAY:", "[PROCESS] chrome.exe", "SYSTEM:", "None." };
        Assert.Equal(l, SleepDiagService.SummarizeRequests(l));
    }
}

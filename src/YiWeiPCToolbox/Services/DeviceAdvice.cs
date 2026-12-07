namespace YiWeiPCToolbox.Services;

/// <summary>
/// v1.11.0：自动修复失败后，按设备的硬件 ID / 名称给出更具体的建议（驱动通常由谁提供、去哪里找、能不能放着不管）。
/// 只给方向性建议和官方支持页，不推荐任何第三方驱动工具；界面不出现具体整机品牌名。
/// </summary>
public static class DeviceAdvice
{
    public sealed record Advice(string Kind, string Text, string? Url, bool LikelyHarmless);

    private static readonly (string Pattern, string Vendor, string Url)[] PciVendors =
    {
        ("VEN_8086", "Intel", "https://www.intel.cn/content/www/cn/zh/support/detect.html"),
        ("VEN_10DE", "NVIDIA", "https://www.nvidia.cn/drivers/lookup/"),
        ("VEN_1002", "AMD", "https://www.amd.com/zh-cn/support/download/drivers.html"),
        ("VEN_1022", "AMD", "https://www.amd.com/zh-cn/support/download/drivers.html"),
        ("VEN_10EC", "Realtek（瑞昱）", "https://www.realtek.com/Download/List?cate_id=584"),
        ("VEN_14E4", "Broadcom", "https://www.broadcom.com/support/download-search"),
        ("VEN_168C", "Qualcomm Atheros", "https://www.qualcomm.com/support"),
        ("VEN_17CB", "Qualcomm", "https://www.qualcomm.com/support"),
        ("VEN_1B21", "ASMedia", "https://www.asmedia.com.tw/"),
        ("VEN_144D", "Samsung", "https://semiconductor.samsung.com/consumer-storage/support/tools/"),
        ("VEN_15B7", "SanDisk / WD", "https://support-cn.wd.com/"),
        ("VEN_1E0F", "KIOXIA", "https://www.kioxia.com/zh-cn/personal/support.html"),
        ("VEN_8087", "Intel", "https://www.intel.cn/content/www/cn/zh/support/detect.html"),
    };

    public static Advice For(ProblemDevice p)
    {
        var ids = string.Join(" ", p.HardwareIds.Append(p.DeviceId)).ToUpperInvariant();
        var name = p.Name.ToUpperInvariant();

        // TI USB-PD / Type-C 控制器（TPS65xxx）：驱动随整机的雷电 / 芯片组 / 固件包提供
        if (name.Contains("TPS65") || ids.Contains("TPS65") || name.Contains("USB-PD") || name.Contains("UCM-UCSI") || ids.Contains("PNP0CA0"))
            return new("typec",
                "这是 USB-C 接口的供电 / 协议控制芯片（如 TI TPS65988）。它的驱动和固件只由电脑厂商随「雷电 / 芯片组 / Type-C」驱动包提供，Windows 更新里通常没有。" +
                "如果 USB-C 充电、扩展坞、外接显示都正常，可以点「忽略此设备」；需要处理时到电脑品牌官网支持页，按机型下载芯片组 / 雷电驱动和 BIOS 更新。",
                null, true);

        if (ids.Contains("ACPI\\INT33") || ids.Contains("ACPI\\INTC") || ids.Contains("ACPI\\INT34"))
            return new("intel-acpi", "这是 Intel 平台上的主板 / 传感器类设备，驱动在电脑厂商的「芯片组 / 串行 IO / 动态平台与散热框架」驱动包里。请到电脑品牌官网按机型下载；也可以用 Intel 官方的驱动与支持助理检测。",
                "https://www.intel.cn/content/www/cn/zh/support/detect.html", false);
        if (ids.Contains("ACPI\\AMDI") || ids.Contains("ACPI\\AMD"))
            return new("amd-acpi", "这是 AMD 平台的主板类设备，安装 AMD 芯片组驱动通常能解决。",
                "https://www.amd.com/zh-cn/support/download/drivers.html", false);
        if (ids.StartsWith("ACPI\\") || ids.Contains(" ACPI\\"))
            return new("acpi", "这是主板固件（ACPI）声明的设备，驱动只由电脑 / 主板厂商提供。请到电脑或主板品牌官网按型号下载芯片组驱动，并考虑更新 BIOS。", null, false);
        if (ids.Contains("SWD\\") || ids.Contains("ROOT\\"))
            return new("software", "这是软件创建的虚拟设备（通常由某个已卸载或损坏的软件留下）。重新安装 / 修复对应软件，或在「更多」里打开设备属性查看来源后卸载该设备。", null, true);
        if (ids.Contains("BTH") || name.Contains("BLUETOOTH") || name.Contains("蓝牙"))
            return new("bluetooth", "蓝牙设备：先确认蓝牙已在系统设置中打开、设备已配对；仍有问题时到无线网卡厂商或电脑品牌官网下载蓝牙驱动。", null, false);

        foreach (var (pat, vendor, url) in PciVendors)
            if (ids.Contains(pat))
                return new("vendor", $"这台设备的芯片厂商是 {vendor}。可以先到电脑品牌官网按机型下载对应驱动（与整机匹配，最稳妥），或到芯片厂商官网下载通用驱动。", url, false);

        return new("generic", "Windows 更新和本机驱动库里都没有合适的驱动。可以在「更多」里复制硬件 ID，到设备 / 电脑品牌官网或微软更新目录搜索；确认不影响使用也可以忽略此设备。", null, false);
    }
}

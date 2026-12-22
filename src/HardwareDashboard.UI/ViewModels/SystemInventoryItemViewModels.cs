using System.Text.RegularExpressions;
using Avalonia.Media;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.ViewModels;

public sealed record SystemDriveItemViewModel(
    string Name,
    string CapacityText,
    string AvailableText,
    double UsedPercent = 0,
    string UsedSummaryText = "",
    bool IsLowSpace = false,
    bool IsCriticalSpace = false);

public sealed record SystemNetworkItemViewModel(
    string Name,
    string StateText,
    string SpeedText);

public sealed record SystemHardwareDetailItemViewModel(
    string Name,
    string? Detail,
    bool IsUnavailable,
    string FieldLabel = "规格")
{
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
    public IReadOnlyList<SystemHardwareFieldViewModel> Fields => string.IsNullOrWhiteSpace(Detail)
        ? Array.Empty<SystemHardwareFieldViewModel>()
        : Detail.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(part =>
            {
                var separator = part.IndexOf('：');
                var sepLen = 1;
                if (separator < 0)
                {
                    separator = part.IndexOf(": ", StringComparison.Ordinal);
                    sepLen = 2;
                }

                return separator > 0 && separator < 32
                    ? new SystemHardwareFieldViewModel(part[..separator].Trim(), part[(separator + sepLen)..].Trim())
                    : InferFieldLabelAndValue(part, FieldLabel);
            }).ToArray();

    private static SystemHardwareFieldViewModel InferFieldLabelAndValue(string part, string fallbackLabel)
    {
        var en = string.Equals(fallbackLabel, "Specification", StringComparison.OrdinalIgnoreCase);
        if (part.StartsWith("BIOS ", StringComparison.OrdinalIgnoreCase) && part.Length > 5)
        {
            return new(en ? "BIOS Version" : "BIOS 版本", part[5..].Trim());
        }

        if (part.StartsWith("Driver ", StringComparison.OrdinalIgnoreCase) && part.Length > 7)
        {
            return new(en ? "Driver Version" : "驱动版本", part[7..].Trim());
        }

        if (part.StartsWith("可用 ", StringComparison.Ordinal) && part.Length > 3)
        {
            return new("可用空间", part[3..].Trim());
        }

        if (part.EndsWith(" available", StringComparison.OrdinalIgnoreCase) && part.Length > 10)
        {
            return new(en ? "Available" : "可用空间", part[..^10].Trim());
        }

        if (Regex.IsMatch(part, @"^\d+\s*(cores|核心)$", RegexOptions.IgnoreCase))
        {
            return new(en ? "Physical Cores" : "物理核心", part);
        }

        if (Regex.IsMatch(part, @"^\d+\s*(threads|线程|逻辑处理器|逻辑线程)$", RegexOptions.IgnoreCase))
        {
            return new(en ? "Logical Threads" : "逻辑线程", part);
        }

        if (part.Contains("MHz", StringComparison.OrdinalIgnoreCase) || part.Contains("GHz", StringComparison.OrdinalIgnoreCase))
        {
            var cleaned = part
                .Replace(" max", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace(" 最大频率", string.Empty, StringComparison.Ordinal)
                .Trim();
            return new(en ? "Clock Frequency" : "最高频率", cleaned);
        }

        if (part.Contains("MT/s", StringComparison.OrdinalIgnoreCase) || part.Contains("GT/s", StringComparison.OrdinalIgnoreCase))
        {
            return new(en ? "Data Rate" : "传输速率", part);
        }

        if (Regex.IsMatch(part, @"^LP?DDR\d", RegexOptions.IgnoreCase))
        {
            return new(en ? "Memory Type" : "内存代数", part);
        }

        if (Regex.IsMatch(part, @"^\d+(?:\.\d+)?\s*(GiB|TiB|MiB|GB|TB|MB)$", RegexOptions.IgnoreCase))
        {
            return new(en ? "Capacity" : "容量规模", part);
        }

        if (part.Contains("Gbps", StringComparison.OrdinalIgnoreCase) || part.Contains("Mbps", StringComparison.OrdinalIgnoreCase))
        {
            return new(en ? "Link Speed" : "链路速率", part);
        }

        if (Regex.IsMatch(part, @"^(NVMe|SATA|PCIe|USB|HDMI|DisplayPort|eDP|Wireless|Ethernet|Wi-Fi)$", RegexOptions.IgnoreCase))
        {
            return new(en ? "Interface" : "接口类型", part);
        }

        if (Regex.IsMatch(part, @"^(UP|DOWN|OK|active|Enabled|Disabled|已启用|已禁用|正常)$", RegexOptions.IgnoreCase))
        {
            return new(en ? "Operating State" : "运行状态", part);
        }

        if (part.Contains("分区", StringComparison.Ordinal) || part.Contains("partition", StringComparison.OrdinalIgnoreCase))
        {
            return new(en ? "Partitions" : "分区数量", part);
        }

        if (part.Contains("内存", StringComparison.Ordinal) || part.Contains("memory", StringComparison.OrdinalIgnoreCase))
        {
            return new(en ? "Type" : "设备类型", part);
        }

        return new(fallbackLabel, part);
    }
}

public sealed record SystemHardwareFieldViewModel(string Label, string Value);

public sealed record SystemHardwareGroupViewModel(
    string Label,
    IReadOnlyList<SystemHardwareDetailItemViewModel> Items,
    HardwareInventoryCategory Category)
{
    public Geometry Icon => IconGeometries[Category];
    public int AvailableCount => Items.Count(item => !item.IsUnavailable);
    public string Summary => Items.FirstOrDefault(item => !item.IsUnavailable)?.Name ?? Items.FirstOrDefault()?.Name ?? "--";

    private static readonly IReadOnlyDictionary<HardwareInventoryCategory, Geometry> IconGeometries = new Dictionary<HardwareInventoryCategory, Geometry>
    {
        [HardwareInventoryCategory.Processor] = Geometry.Parse("M12 20v2m0-20v2m5 16v2m0-20v2M2 12h2m-2 5h2M2 7h2m16 5h2m-2 5h2M20 7h2M7 20v2M7 2v2 M6.0 4.0 H18.0 A2.0 2.0 0 0 1 20.0 6.0 V18.0 A2.0 2.0 0 0 1 18.0 20.0 H6.0 A2.0 2.0 0 0 1 4.0 18.0 V6.0 A2.0 2.0 0 0 1 6.0 4.0 Z M9.0 8.0 H15.0 A1.0 1.0 0 0 1 16.0 9.0 V15.0 A1.0 1.0 0 0 1 15.0 16.0 H9.0 A1.0 1.0 0 0 1 8.0 15.0 V9.0 A1.0 1.0 0 0 1 9.0 8.0 Z"),
        [HardwareInventoryCategory.Motherboard] = Geometry.Parse("M5.0 3.0 H19.0 A2.0 2.0 0 0 1 21.0 5.0 V19.0 A2.0 2.0 0 0 1 19.0 21.0 H5.0 A2.0 2.0 0 0 1 3.0 19.0 V5.0 A2.0 2.0 0 0 1 5.0 3.0 Z M11 9h4a2 2 0 0 0 2-2V3 M11.0 9.0 A2.0 2.0 0 1 1 7.0 9.0 A2.0 2.0 0 1 1 11.0 9.0 Z M7 21v-4a2 2 0 0 1 2-2h4 M17.0 15.0 A2.0 2.0 0 1 1 13.0 15.0 A2.0 2.0 0 1 1 17.0 15.0 Z"),
        [HardwareInventoryCategory.Memory] = Geometry.Parse("M12 12v-2m0 8v-2m4-4v-2m0 8v-2M2 11h1.5M20 18v-2m.5-5H22M4 18v-2m4-4v-2m0 8v-2 M4.0 6.0 H20.0 A2.0 2.0 0 0 1 22.0 8.0 V14.0 A2.0 2.0 0 0 1 20.0 16.0 H4.0 A2.0 2.0 0 0 1 2.0 14.0 V8.0 A2.0 2.0 0 0 1 4.0 6.0 Z"),
        [HardwareInventoryCategory.Graphics] = Geometry.Parse("M2 17h18a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2H2m0 16V3m5 14v3a1 1 0 0 0 1 1h5a1 1 0 0 0 1-1v-3 M18.0 11.0 A2.0 2.0 0 1 1 14.0 11.0 A2.0 2.0 0 1 1 18.0 11.0 Z M10.0 11.0 A2.0 2.0 0 1 1 6.0 11.0 A2.0 2.0 0 1 1 10.0 11.0 Z"),
        [HardwareInventoryCategory.Display] = Geometry.Parse("M4.0 3.0 H20.0 A2.0 2.0 0 0 1 22.0 5.0 V15.0 A2.0 2.0 0 0 1 20.0 17.0 H4.0 A2.0 2.0 0 0 1 2.0 15.0 V5.0 A2.0 2.0 0 0 1 4.0 3.0 Z M8 21h8m-4-4v4"),
        [HardwareInventoryCategory.Storage] = Geometry.Parse("M10 16h.01m-7.798-4.423a2 2 0 0 0-.212.896V18a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-5.527a2 2 0 0 0-.212-.896L18.55 5.11A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11zm19.734.436H2.054M6 16h.01"),
        [HardwareInventoryCategory.Audio] = Geometry.Parse("M6.0 2.0 H18.0 A2.0 2.0 0 0 1 20.0 4.0 V20.0 A2.0 2.0 0 0 1 18.0 22.0 H6.0 A2.0 2.0 0 0 1 4.0 20.0 V4.0 A2.0 2.0 0 0 1 6.0 2.0 Z M12 6h.01 M16.0 14.0 A4.0 4.0 0 1 1 8.0 14.0 A4.0 4.0 0 1 1 16.0 14.0 Z M12 14h.01"),
        [HardwareInventoryCategory.Network] = Geometry.Parse("M17.0 16.0 H21.0 A1.0 1.0 0 0 1 22.0 17.0 V21.0 A1.0 1.0 0 0 1 21.0 22.0 H17.0 A1.0 1.0 0 0 1 16.0 21.0 V17.0 A1.0 1.0 0 0 1 17.0 16.0 Z M3.0 16.0 H7.0 A1.0 1.0 0 0 1 8.0 17.0 V21.0 A1.0 1.0 0 0 1 7.0 22.0 H3.0 A1.0 1.0 0 0 1 2.0 21.0 V17.0 A1.0 1.0 0 0 1 3.0 16.0 Z M10.0 2.0 H14.0 A1.0 1.0 0 0 1 15.0 3.0 V7.0 A1.0 1.0 0 0 1 14.0 8.0 H10.0 A1.0 1.0 0 0 1 9.0 7.0 V3.0 A1.0 1.0 0 0 1 10.0 2.0 Z M5 16v-3a1 1 0 0 1 1-1h12a1 1 0 0 1 1 1v3m-7-4V8"),
        [HardwareInventoryCategory.Battery] = Geometry.Parse("M3 7H19V17H3Z M19 10H21V14H19 M7 10V14 M11 10V14"),
        [HardwareInventoryCategory.Keyboard] = Geometry.Parse("M3 6H21V18H3Z M6 9H7 M10 9H11 M14 9H15 M18 9H19 M6 12H7 M10 12H11 M14 12H15 M18 12H19 M7 15H17"),
        [HardwareInventoryCategory.PointingDevice] = Geometry.Parse("M12 2C8 2 6 5 6 9V15C6 19 8 22 12 22C16 22 18 19 18 15V9C18 5 16 2 12 2Z M12 3V9"),
        [HardwareInventoryCategory.Bluetooth] = Geometry.Parse("M12 2V22L18 17L6 7 M6 17L18 7L12 2"),
        [HardwareInventoryCategory.UsbController] = Geometry.Parse("M12 22V4 M9 7L12 4L15 7 M12 13L7 9 M12 16L17 12 M5 7H9V11H5Z M15 10H19V14H15Z"),
    };
}

using System.Globalization;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Application;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private void ApplySystemInventory(SystemInventorySnapshot inventory)
    {
        _latestSystemInventory = inventory;
        LocalOperatingSystemText =
            $"{inventory.OperatingSystem.Description} · {inventory.OperatingSystem.Version}";
        var archLabel = inventory.OperatingSystem.OperatingSystemArchitecture.ToString().Equals("X64", StringComparison.OrdinalIgnoreCase)
            ? (IsEnglishLanguage ? "64-bit OS" : "64 位系统")
            : inventory.OperatingSystem.OperatingSystemArchitecture.ToString();
        var biosSuffix = !string.IsNullOrWhiteSpace(_fanControlReadiness.BiosVersion) &&
                         !_fanControlReadiness.BiosVersion.Equals("UNKNOWN", StringComparison.OrdinalIgnoreCase)
            ? $" · BIOS {_fanControlReadiness.BiosVersion}"
            : string.Empty;
        LocalArchitectureText = $"{archLabel}{biosSuffix}";
        LocalMachineText = JoinAvailableValues(
            inventory.Machine.Manufacturer,
            inventory.Machine.ManufacturerStatus,
            inventory.Machine.Model,
            inventory.Machine.ModelStatus);
        LocalProcessorText = IsEnglishLanguage
            ? $"{FormatInventoryValue(inventory.Processor.Model, inventory.Processor.ModelStatus)} · {inventory.Processor.LogicalProcessorCount} LOGICAL"
            : $"{FormatInventoryValue(inventory.Processor.Model, inventory.Processor.ModelStatus)} · {inventory.Processor.LogicalProcessorCount} 逻辑线程";
        LocalMemoryText = inventory.Memory.Status.IsAvailable
            ? FormatBytes(inventory.Memory.TotalPhysicalBytes!.Value)
            : inventory.Memory.Status.State.ToString().ToUpperInvariant();
        LocalFixedDrives = inventory.FixedDrives
            .Select(drive =>
            {
                var total = Math.Max(1d, drive.TotalBytes);
                var usedBytes = Math.Max(0L, drive.TotalBytes - drive.AvailableBytes);
                var usedPct = Math.Clamp(usedBytes * 100d / total, 0d, 100d);
                var freePct = 100d - usedPct;
                return new SystemDriveItemViewModel(
                    drive.Name,
                    FormatBytes((ulong)drive.TotalBytes),
                    IsEnglishLanguage
                        ? $"{FormatBytes((ulong)drive.AvailableBytes)} FREE"
                        : $"可用 {FormatBytes((ulong)drive.AvailableBytes)}",
                    usedPct,
                    $"{FormatBytes((ulong)usedBytes)} / {FormatBytes((ulong)drive.TotalBytes)} ({usedPct:0.0}%)",
                    freePct < 15d,
                    freePct < 8d);
            })
            .ToArray();
        LocalNetworkAdapters = inventory.ActiveNetworkAdapters
            .Select(static adapter => new SystemNetworkItemViewModel(
                adapter.Name,
                adapter.State.ToString().ToUpperInvariant(),
                FormatLinkSpeed(adapter.SpeedBitsPerSecond)))
            .ToArray();
        RefreshHardwareGroups(inventory);
        LocalInventoryCapturedText = inventory.CapturedAt
            .ToLocalTime()
            .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        LocalInventoryStatusText = "AVAILABLE";
    }

    private void RefreshHardwareGroups(SystemInventorySnapshot inventory)
    {
        var selectedCategory = SelectedHardwareGroup?.Category ?? HardwareInventoryCategory.Processor;
        var groups = CreateHardwareGroups(inventory);
        LocalHardwareGroups = groups;
        SelectedHardwareGroup = groups.FirstOrDefault(group => group.Category == selectedCategory) ?? groups.FirstOrDefault();
    }

    private IReadOnlyList<SystemHardwareGroupViewModel> CreateHardwareGroups(
        SystemInventorySnapshot inventory)
    {
        var entries = inventory.DetailedHardware.ToList();
        if (!entries.Any(static entry => entry.Category == HardwareInventoryCategory.Processor) &&
            inventory.Processor.ModelStatus.IsAvailable && inventory.Processor.Model is not null)
        {
            entries.Add(new HardwareInventoryEntry(
                HardwareInventoryCategory.Processor,
                inventory.Processor.Model,
                IsEnglishLanguage
                    ? $"{inventory.Processor.LogicalProcessorCount} logical processors"
                    : $"{inventory.Processor.LogicalProcessorCount} 个逻辑处理器"));
        }

        if (!entries.Any(static entry => entry.Category == HardwareInventoryCategory.Memory) &&
            inventory.Memory.Status.IsAvailable && inventory.Memory.TotalPhysicalBytes is { } totalMemory)
        {
            entries.Add(new HardwareInventoryEntry(
                HardwareInventoryCategory.Memory,
                FormatBytes(totalMemory),
                IsEnglishLanguage ? "Installed physical memory" : "已安装物理内存"));
        }

        if (!entries.Any(static entry => entry.Category == HardwareInventoryCategory.Storage))
        {
            foreach (var drive in inventory.FixedDrives)
            {
                entries.Add(new HardwareInventoryEntry(
                    HardwareInventoryCategory.Storage,
                    IsEnglishLanguage ? $"Volume {drive.Name}" : $"卷 {drive.Name}",
                    IsEnglishLanguage
                        ? $"{FormatBytes((ulong)drive.TotalBytes)} · {FormatBytes((ulong)drive.AvailableBytes)} available"
                        : $"{FormatBytes((ulong)drive.TotalBytes)} · 可用 {FormatBytes((ulong)drive.AvailableBytes)}"));
            }
        }

        foreach (var adapter in inventory.ActiveNetworkAdapters)
        {
            if (entries.Any(entry => entry.Category == HardwareInventoryCategory.Network &&
                string.Equals(entry.Name, adapter.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            entries.Add(new HardwareInventoryEntry(
                HardwareInventoryCategory.Network,
                adapter.Name,
                $"{adapter.State.ToString().ToUpperInvariant()} · {FormatLinkSpeed(adapter.SpeedBitsPerSecond)}"));
        }

        // Filter noisy Windows WAN Miniport / Kernel Debug virtual adapters when real network adapters exist
        var hasRealNetworkAdapters = entries.Any(static entry =>
            entry.Category == HardwareInventoryCategory.Network &&
            !IsVirtualNoiseNetworkAdapter(entry.Name));

        var groups = new List<SystemHardwareGroupViewModel>();
        foreach (var category in Enum.GetValues<HardwareInventoryCategory>())
        {
            var items = entries
                .Where(entry => entry.Category == category)
                .Where(entry => category != HardwareInventoryCategory.Network || !hasRealNetworkAdapters || !IsVirtualNoiseNetworkAdapter(entry.Name))
                .Select(entry => new SystemHardwareDetailItemViewModel(
                    entry.Name,
                    NormalizeAndLocalizeHardwareDetail(entry.Detail),
                    false,
                    IsEnglishLanguage ? "Specification" : "规格"))
                .ToArray();
            if (items.Length == 0)
            {
                // Desktops without a battery or Bluetooth need not clutter the primary hardware directory with [0]
                if (category is HardwareInventoryCategory.Battery or HardwareInventoryCategory.Bluetooth)
                {
                    continue;
                }

                items =
                [
                    new SystemHardwareDetailItemViewModel(
                        IsEnglishLanguage ? "Not detected or not exposed" : "未检测到或系统未暴露",
                        null,
                        true),
                ];
            }

            groups.Add(new SystemHardwareGroupViewModel(HardwareCategoryText(category), items, category));
        }

        return groups;
    }

    private static bool IsVirtualNoiseNetworkAdapter(string name) =>
        name.Contains("WAN Miniport", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Kernel Debug", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("RAS Async", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Teredo", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("6to4", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("IP-HTTPS", StringComparison.OrdinalIgnoreCase);

    private string? NormalizeAndLocalizeHardwareDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return detail;
        }

        var normalized = detail
            .Replace("Vendor: GenuineIntel", "Vendor: Intel (GenuineIntel)", StringComparison.Ordinal)
            .Replace("Vendor: AuthenticAMD", "Vendor: AMD (AuthenticAMD)", StringComparison.Ordinal)
            .Replace("Socket: U3E1", "Socket: LGA1200 (U3E1)", StringComparison.Ordinal);

        return LocalizeHardwareDetail(normalized);
    }

    private string? LocalizeHardwareDetail(string? detail)
    {
        if (IsEnglishLanguage || string.IsNullOrWhiteSpace(detail)) return detail;
        return detail
            .Replace("Vendor: ", "厂商：", StringComparison.Ordinal)
            .Replace("VRAM: ", "显存容量：", StringComparison.Ordinal)
            .Replace("Driver date: ", "驱动日期：", StringComparison.Ordinal)
            .Replace("Role: Virtual display", "角色：虚拟显示驱动", StringComparison.Ordinal)
            .Replace("Output: Standby", "输出：待机", StringComparison.Ordinal)
            .Replace("Screen size: ", "屏幕尺寸：", StringComparison.Ordinal)
            .Replace("Manufactured: ", "生产周期：", StringComparison.Ordinal)
            .Replace("Bus: ", "总线协议：", StringComparison.Ordinal)
            .Replace("Volumes: ", "挂载分区：", StringComparison.Ordinal)
            .Replace("Health: Healthy", "健康状态：良好", StringComparison.Ordinal)
            .Replace("Health: Warning", "健康状态：警告", StringComparison.Ordinal)
            .Replace("Health: Unhealthy", "健康状态：异常", StringComparison.Ordinal)
            .Replace("Power-on hours: ", "通电时长：", StringComparison.Ordinal)
            .Replace("BIOS date: ", "BIOS 日期：", StringComparison.Ordinal)
            .Replace("SMBIOS: ", "SMBIOS 版本：", StringComparison.Ordinal)
            .Replace("Slots: ", "插槽占用：", StringComparison.Ordinal)
            .Replace("Form factor: ", "封装规格：", StringComparison.Ordinal)
            .Replace("Rated speed: ", "标称速率：", StringComparison.Ordinal)
            .Replace("Voltage: ", "工作电压：", StringComparison.Ordinal)
            .Replace("Board max: ", "主板最大支持：", StringComparison.Ordinal)
            .Replace("Virtualization: Enabled", "虚拟化：已开启", StringComparison.Ordinal)
            .Replace("Virtualization: Disabled", "虚拟化：未开启", StringComparison.Ordinal)
            .Replace("Connection: ", "连接名称：", StringComparison.Ordinal)
            .Replace("Adapter type: ", "适配器类型：", StringComparison.Ordinal)
            .Replace("Link speed: ", "链路速率：", StringComparison.Ordinal)
            .Replace("Status: Enabled", "状态：已启用", StringComparison.Ordinal)
            .Replace("Status: Disabled", "状态：已禁用", StringComparison.Ordinal)
            .Replace("Status: Unknown", "状态：未知", StringComparison.Ordinal)
            .Replace("Cores: ", "核心数：", StringComparison.Ordinal)
            .Replace("Threads: ", "线程数：", StringComparison.Ordinal)
            .Replace("Status: ", "状态：", StringComparison.Ordinal)
            .Replace("Interface: ", "接口：", StringComparison.Ordinal)
            .Replace("Media type: ", "介质类型：", StringComparison.Ordinal)
            .Replace("Partitions: ", "分区数：", StringComparison.Ordinal)
            .Replace("Refresh rate: ", "刷新率：", StringComparison.Ordinal)
            .Replace("Output: ", "输出：", StringComparison.Ordinal)
            .Replace("Socket: ", "插槽：", StringComparison.Ordinal)
            .Replace("Board version: ", "主板版本：", StringComparison.Ordinal)
            .Replace("Slot: ", "槽位：", StringComparison.Ordinal)
            .Replace("Bank: ", "通道：", StringComparison.Ordinal)
            .Replace("Driver: ", "驱动版本：", StringComparison.Ordinal)
            .Replace("Output ", "输出 ", StringComparison.Ordinal)
            .Replace("Firmware: ", "固件版本：", StringComparison.Ordinal)
            .Replace("Manufactured ", "生产于 ", StringComparison.Ordinal)
            .Replace(", week ", " 年第 ", StringComparison.Ordinal)
            .Replace(" partitions", " 个分区", StringComparison.Ordinal)
            .Replace(" cores", " 核心", StringComparison.Ordinal)
            .Replace(" threads", " 线程", StringComparison.Ordinal)
            .Replace(" MHz max", " MHz 最大频率", StringComparison.Ordinal)
            .Replace("Max frequency: ", "基准频率：", StringComparison.Ordinal)
            .Replace("Capacity: ", "容量：", StringComparison.Ordinal)
            .Replace("Memory type: ", "内存类型：", StringComparison.Ordinal)
            .Replace("Configured speed: ", "运行频率：", StringComparison.Ordinal)
            .Replace("Rated ", "标称 ", StringComparison.Ordinal)
            .Replace("Fixed drive", "固定磁盘", StringComparison.Ordinal)
            .Replace("state unavailable", "状态不可用", StringComparison.Ordinal)
            .Replace("disabled", "已禁用", StringComparison.Ordinal)
            .Replace("enabled", "已启用", StringComparison.Ordinal);
    }

    private string HardwareCategoryText(HardwareInventoryCategory category) => category switch
    {
        HardwareInventoryCategory.Processor => Text.Get("HardwareProcessor"),
        HardwareInventoryCategory.Motherboard => Text.Get("HardwareMotherboard"),
        HardwareInventoryCategory.Memory => Text.Get("HardwareMemory"),
        HardwareInventoryCategory.Graphics => Text.Get("HardwareGraphics"),
        HardwareInventoryCategory.Display => Text.Get("HardwareDisplay"),
        HardwareInventoryCategory.Storage => Text.Get("HardwareStorage"),
        HardwareInventoryCategory.Audio => Text.Get("HardwareAudio"),
        HardwareInventoryCategory.Network => Text.Get("HardwareNetwork"),
        HardwareInventoryCategory.Battery => Text.Get("HardwareBattery"),
        HardwareInventoryCategory.Keyboard => Text.Get("HardwareKeyboard"),
        HardwareInventoryCategory.PointingDevice => Text.Get("HardwarePointing"),
        HardwareInventoryCategory.Bluetooth => Text.Get("HardwareBluetooth"),
        HardwareInventoryCategory.UsbController => Text.Get("HardwareUsb"),
        _ => category.ToString(),
    };

}

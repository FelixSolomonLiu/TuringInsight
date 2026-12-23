// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Linux;

/// <summary>
/// Read-only Linux detailed hardware inventory reader covering OS/session, CPU topology,
/// DRM GPUs, physical block disks, mounted volumes, and network interfaces.
/// </summary>
public static class LinuxSystemInventoryReader
{
    public static string? ReadOperatingSystemDescription(string etcRoot = "/etc")
    {
        var pretty = ReadOsReleaseValue(Path.Combine(etcRoot, "os-release"), "PRETTY_NAME");
        var kernel = RuntimeInformation.OSDescription;
        var win = LinuxWindowingInfo.Detect();
        var sessionTag = win.DisplayServer != LinuxDisplayServer.Unknown
            ? $"{win.SessionType}/{win.DesktopName}"
            : null;
        var parts = new[] { pretty, string.IsNullOrWhiteSpace(kernel) ? null : kernel, sessionTag }
            .Where(static s => !string.IsNullOrWhiteSpace(s));
        var joined = string.Join(" · ", parts);
        return joined.Length > 0 ? joined : null;
    }

    public static IReadOnlyList<HardwareInventoryEntry> ReadDetailedHardware(
        string procRoot = "/proc",
        string sysRoot = "/sys",
        string etcRoot = "/etc")
    {
        var entries = new List<HardwareInventoryEntry>();

        // CPU summary from /proc/cpuinfo & /sys/devices/system/cpu
        var model = ReadProcCpuInfoField(Path.Combine(procRoot, "cpuinfo"), "model name")
            ?? ReadProcCpuInfoField(Path.Combine(procRoot, "cpuinfo"), "Hardware");
        var vendor = ReadProcCpuInfoField(Path.Combine(procRoot, "cpuinfo"), "vendor_id");
        var maxKhz = LinuxTelemetryFiles.ReadInt64(Path.Combine(sysRoot, "devices", "system", "cpu", "cpu0", "cpufreq", "cpuinfo_max_freq"));
        var cpuDetails = new List<string>();
        if (!string.IsNullOrWhiteSpace(vendor)) cpuDetails.Add($"Vendor: {vendor}");
        cpuDetails.Add($"Threads: {Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture)}");
        if (maxKhz is > 0) cpuDetails.Add($"Max frequency: {(maxKhz.Value / 1_000d).ToString("0", CultureInfo.InvariantCulture)} MHz");
        var l3 = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(sysRoot, "devices", "system", "cpu", "cpu0", "cache", "index3", "size"));
        if (!string.IsNullOrWhiteSpace(l3)) cpuDetails.Add($"L3: {l3}");
        if (!string.IsNullOrWhiteSpace(model))
        {
            entries.Add(new HardwareInventoryEntry(HardwareInventoryCategory.Processor, model, string.Join(" · ", cpuDetails)));
        }

        // Memory summary from /proc/meminfo
        var totalKb = ReadMemInfoKilobytes(Path.Combine(procRoot, "meminfo"), "MemTotal");
        if (totalKb is > 0)
        {
            var gib = totalKb.Value / 1024d / 1024d;
            entries.Add(new HardwareInventoryEntry(HardwareInventoryCategory.Memory, $"{gib.ToString("0.0", CultureInfo.InvariantCulture)} GiB System RAM", "Source: /proc/meminfo"));
        }

        // Motherboard from DMI sysfs (read-only, no serial numbers)
        var boardVendor = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(sysRoot, "devices", "virtual", "dmi", "id", "board_vendor"));
        var boardName = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(sysRoot, "devices", "virtual", "dmi", "id", "board_name"));
        var biosVersion = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(sysRoot, "devices", "virtual", "dmi", "id", "bios_version"));
        if (!string.IsNullOrWhiteSpace(boardName))
        {
            var boardDetail = string.Join(" · ", new[]
            {
                !string.IsNullOrWhiteSpace(boardVendor) ? $"Vendor: {boardVendor}" : null,
                !string.IsNullOrWhiteSpace(biosVersion) ? $"BIOS: {biosVersion}" : null,
            }.Where(static s => s is not null));
            entries.Add(new HardwareInventoryEntry(HardwareInventoryCategory.Motherboard, boardName, boardDetail));
        }

        // GPU adapters from /sys/class/drm/card*
        foreach (var cardDir in LinuxTelemetryFiles.EnumerateDirectoriesSafe(Path.Combine(sysRoot, "class", "drm")))
        {
            var cardName = Path.GetFileName(cardDir);
            if (!Regex.IsMatch(cardName, @"^card\d+$", RegexOptions.CultureInvariant)) continue;
            var devDir = Path.Combine(cardDir, "device");
            var vendorHex = (LinuxTelemetryFiles.ReadTrimmed(Path.Combine(devDir, "vendor")) ?? string.Empty).ToLowerInvariant();
            var driver = LinuxTelemetryFiles.ReadAllLinesSafe(Path.Combine(devDir, "uevent"))
                .FirstOrDefault(static l => l.StartsWith("DRIVER=", StringComparison.Ordinal))?["DRIVER=".Length..].Trim();
            var vramBytes = LinuxTelemetryFiles.ReadUInt64(Path.Combine(devDir, "mem_info_vram_total"));
            var mfg = vendorHex switch { "0x10de" => "NVIDIA", "0x1002" => "AMD", "0x8086" => "Intel", _ => "GPU" };
            var details = new List<string> { $"Adapter: {cardName}" };
            if (!string.IsNullOrWhiteSpace(driver)) details.Add($"Driver: {driver}");
            if (vramBytes is > 0) details.Add($"VRAM: {(vramBytes.Value / (1024d * 1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture)} GiB");
            entries.Add(new HardwareInventoryEntry(HardwareInventoryCategory.Graphics, $"{mfg} Graphics ({driver ?? cardName})", string.Join(" · ", details)));
        }

        // Physical disks from /sys/block/*
        foreach (var blockDir in LinuxTelemetryFiles.EnumerateDirectoriesSafe(Path.Combine(sysRoot, "block")))
        {
            var name = Path.GetFileName(blockDir);
            if (!LinuxStorageTelemetryProbe.IsPhysicalDiskName(name)) continue;
            var sectors = LinuxTelemetryFiles.ReadUInt64(Path.Combine(blockDir, "size")) ?? 0UL;
            var sizeGib = sectors * 512d / (1024d * 1024d * 1024d);
            var diskModel = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(blockDir, "device", "model")) ?? name;
            var rotational = LinuxTelemetryFiles.ReadInt64(Path.Combine(blockDir, "queue", "rotational"));
            var media = name.StartsWith("nvme", StringComparison.Ordinal) ? "NVMe SSD"
                : rotational == 0 ? "SSD" : rotational == 1 ? "HDD" : "Disk";
            entries.Add(new HardwareInventoryEntry(HardwareInventoryCategory.Storage, diskModel, $"{name} · {media} · {sizeGib.ToString("0.0", CultureInfo.InvariantCulture)} GiB"));
        }

        // Network interfaces (privacy-safe: status & link speed only, no MAC/IP addresses)
        if (string.Equals(sysRoot, "/sys", StringComparison.Ordinal))
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()
                             .Where(static n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)))
                {
                    var speedMbps = ni.Speed > 0 ? ni.Speed / 1_000_000L : 0L;
                    var state = ni.OperationalStatus.ToString();
                    var details = string.Join(" · ", new[]
                    {
                        $"Status: {state}",
                        speedMbps > 0 ? $"Link: {speedMbps} Mb/s" : null,
                    }.Where(static s => s is not null));
                    entries.Add(new HardwareInventoryEntry(HardwareInventoryCategory.Network, ni.Name, details));
                }
            }
            catch
            {
                // Keep inventory resilient on restricted container environments.
            }
        }

        return entries;
    }

    private static string? ReadOsReleaseValue(string path, string key)
    {
        foreach (var line in LinuxTelemetryFiles.ReadAllLinesSafe(path))
        {
            if (line.StartsWith(key + "=", StringComparison.Ordinal))
            {
                return line[(key.Length + 1)..].Trim().Trim('"');
            }
        }

        return null;
    }

    private static string? ReadProcCpuInfoField(string path, string key)
    {
        foreach (var line in LinuxTelemetryFiles.ReadAllLinesSafe(path))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            if (line[..colon].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                var value = line[(colon + 1)..].Trim();
                if (value.Length > 0) return value;
            }
        }

        return null;
    }

    private static ulong? ReadMemInfoKilobytes(string path, string key)
    {
        foreach (var line in LinuxTelemetryFiles.ReadAllLinesSafe(path))
        {
            if (!line.StartsWith(key + ":", StringComparison.Ordinal)) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && ulong.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var kb))
            {
                return kb;
            }
        }

        return null;
    }
}

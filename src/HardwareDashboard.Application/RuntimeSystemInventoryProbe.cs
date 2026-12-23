using System.ComponentModel;
using System.Globalization;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using HardwareDashboard.Domain;
using Microsoft.Win32;

namespace HardwareDashboard.Application;

internal sealed class RuntimeSystemInventoryProbe : ISystemInventoryProbe
{
    private const string WindowsBiosRegistryPath =
        @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
    private const string WindowsProcessorRegistryPath =
        @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0";
    private const string WindowsCurrentVersionRegistryPath =
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    public string OperatingSystemDescription => OperatingSystem.IsWindows()
        ? ReadWindowsOperatingSystemDescription()
        : OperatingSystem.IsLinux()
            ? (Linux.LinuxSystemInventoryReader.ReadOperatingSystemDescription() ?? RuntimeInformation.OSDescription)
            : RuntimeInformation.OSDescription;

    public string OperatingSystemVersion => Environment.OSVersion.Version.ToString();

    public string OperatingSystemArchitecture => RuntimeInformation.OSArchitecture.ToString();

    public string ProcessArchitecture => RuntimeInformation.ProcessArchitecture.ToString();

    public int LogicalProcessorCount => Environment.ProcessorCount;

    public string? ReadMachineManufacturer(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (OperatingSystem.IsWindows())
        {
            return ReadWindowsRegistryText(WindowsBiosRegistryPath, "SystemManufacturer");
        }

        if (OperatingSystem.IsLinux())
        {
            return ReadFirstLineIfPresent("/sys/devices/virtual/dmi/id/sys_vendor", cancellationToken);
        }

        if (OperatingSystem.IsMacOS())
        {
            return "Apple Inc.";
        }

        return null;
    }

    public string? ReadMachineModel(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (OperatingSystem.IsWindows())
        {
            return ReadWindowsRegistryText(WindowsBiosRegistryPath, "SystemProductName");
        }

        if (OperatingSystem.IsLinux())
        {
            return ReadFirstLineIfPresent("/sys/devices/virtual/dmi/id/product_name", cancellationToken);
        }

        return OperatingSystem.IsMacOS() ? ReadMacSystemControlString("hw.model") : null;
    }

    public string? ReadProcessorModel(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (OperatingSystem.IsWindows())
        {
            return ReadWindowsRegistryText(WindowsProcessorRegistryPath, "ProcessorNameString");
        }

        if (OperatingSystem.IsLinux())
        {
            return ReadLinuxProcessorModel(cancellationToken);
        }

        return OperatingSystem.IsMacOS()
            ? ReadMacSystemControlString("machdep.cpu.brand_string")
            : null;
    }

    public ulong? ReadTotalPhysicalMemoryBytes(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (OperatingSystem.IsWindows())
        {
            var status = new MemoryStatusEx
            {
                Length = (uint)Marshal.SizeOf<MemoryStatusEx>(),
            };

            if (!GlobalMemoryStatusEx(ref status))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            return status.TotalPhysicalBytes > 0 ? status.TotalPhysicalBytes : null;
        }

        if (OperatingSystem.IsLinux())
        {
            return ReadLinuxPhysicalMemory(cancellationToken);
        }

        return OperatingSystem.IsMacOS() ? ReadMacSystemControlUInt64("hw.memsize") : null;
    }

    public IReadOnlyList<FixedDriveInventory> ReadFixedDrives(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var drives = new List<FixedDriveInventory>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                drives.Add(new FixedDriveInventory(
                    drive.Name,
                    drive.TotalSize,
                    drive.AvailableFreeSpace));
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // A single disappearing or inaccessible volume must not hide healthy volumes.
            }
        }

        return drives
            .OrderBy(static drive => drive.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<NetworkAdapterInventory> ReadActiveNetworkAdapters(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var adapters = new List<(NetworkAdapterInventory Item, bool IsVirtual)>();
        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up ||
                    networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback or
                        NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var rawName = networkInterface.Name ?? string.Empty;
                var rawDesc = networkInterface.Description ?? string.Empty;
                if (IsNdisFilterPseudoInterface(rawName) || IsNdisFilterPseudoInterface(rawDesc))
                {
                    continue;
                }

                var name = string.IsNullOrWhiteSpace(rawName) ? rawDesc : rawName;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                long? speed = null;
                try
                {
                    var reportedSpeed = networkInterface.Speed;
                    if (reportedSpeed > 0 && reportedSpeed < 1_000_000_000_000L)
                    {
                        speed = reportedSpeed;
                    }
                }
                catch (Exception exception) when (
                    exception is NetworkInformationException or PlatformNotSupportedException)
                {
                    // Link speed is optional; the active adapter itself is still useful.
                }

                var isVirtual = IsVirtualNetworkAdapter(rawName, rawDesc);
                adapters.Add((new NetworkAdapterInventory(name, NetworkAdapterState.Up, speed), isVirtual));
            }
            catch (Exception exception) when (
                exception is NetworkInformationException or InvalidOperationException)
            {
                // Network interfaces can disappear while they are being enumerated.
            }
        }

        return adapters
            .OrderBy(static entry => entry.IsVirtual ? 1 : 0)
            .ThenByDescending(static entry => entry.Item.SpeedBitsPerSecond ?? 0)
            .ThenBy(static entry => entry.Item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static entry => entry.Item)
            .ToArray();
    }

    private static bool IsNdisFilterPseudoInterface(string text) =>
        !string.IsNullOrWhiteSpace(text) &&
        (text.Contains("Filter Driver", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("Npcap Packet Driver", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("QoS Packet Scheduler", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("LightWeight Filter", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("Virtual Switch Extension", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("-WFP ", StringComparison.OrdinalIgnoreCase));

    private static bool IsVirtualNetworkAdapter(string name, string description)
    {
        var combined = $"{name} {description}";
        return combined.Contains("Mihomo", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("singbox", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("WireGuard", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("Meta Tunnel", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("Clash", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("vEthernet", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("vSwitch", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("TAP-", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("TUN", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("本地连接*", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("Local Area Connection*", StringComparison.OrdinalIgnoreCase);
    }

    // Every System.Management call below is protected by the explicit Windows guard.
    // CA1416 cannot follow that guard through the query projector delegates.
#pragma warning disable CA1416
    public IReadOnlyList<HardwareInventoryEntry> ReadDetailedHardware(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (OperatingSystem.IsLinux())
        {
            return Linux.LinuxSystemInventoryReader.ReadDetailedHardware();
        }

        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var entries = new List<(HardwareInventoryEntry Entry, int SortPriority)>();

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Name, Manufacturer, SocketDesignation, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, VirtualizationFirmwareEnabled FROM Win32_Processor",
            cancellationToken,
            row =>
            {
                var name = ManagementText(row, "Name");
                if (name is null)
                {
                    return null;
                }

                var details = new List<string>();
                AddNamedDetail(details, "Vendor", ManagementText(row, "Manufacturer"));
                AddNamedDetail(details, "Socket", ManagementText(row, "SocketDesignation"));
                AddNamedDetail(details, "Cores", ManagementUInt64(row, "NumberOfCores")?.ToString(CultureInfo.InvariantCulture));
                AddNamedDetail(details, "Threads", ManagementUInt64(row, "NumberOfLogicalProcessors")?.ToString(CultureInfo.InvariantCulture));
                var maxClock = ManagementUInt64(row, "MaxClockSpeed");
                details.Add(maxClock is > 0
                    ? $"Max frequency: {maxClock.Value.ToString(CultureInfo.InvariantCulture)} MHz"
                    : "Max frequency: --");
                AddCacheDetail(details, "L2", ManagementUInt64(row, "L2CacheSize"));
                AddCacheDetail(details, "L3", ManagementUInt64(row, "L3CacheSize"));
                var virt = ManagementBoolean(row, "VirtualizationFirmwareEnabled");
                if (virt.HasValue)
                {
                    details.Add($"Virtualization: {(virt.Value ? "Enabled" : "Disabled")}");
                }

                return (new HardwareInventoryEntry(
                    HardwareInventoryCategory.Processor,
                    name,
                    JoinDetails(details)), 0);
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard",
            cancellationToken,
            row =>
            {
                var name = JoinNonEmpty(ManagementText(row, "Manufacturer"), ManagementText(row, "Product"));
                return name is null ? null : (new HardwareInventoryEntry(
                    HardwareInventoryCategory.Motherboard,
                    name,
                    $"Board version: {ManagementText(row, "Version") ?? "--"}"), 0);
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate, SMBIOSMajorVersion, SMBIOSMinorVersion FROM Win32_BIOS",
            cancellationToken,
            row =>
            {
                var version = ManagementText(row, "SMBIOSBIOSVersion");
                if (version is null)
                {
                    return null;
                }

                var biosDetails = new List<string>();
                var vendor = ManagementText(row, "Manufacturer");
                if (vendor is not null)
                {
                    biosDetails.Add($"Vendor: {vendor}");
                }

                var releaseDate = ParseWmiDate(ManagementText(row, "ReleaseDate"));
                if (releaseDate is not null)
                {
                    biosDetails.Add($"BIOS date: {releaseDate}");
                }

                var smMajor = ManagementUInt64(row, "SMBIOSMajorVersion");
                var smMinor = ManagementUInt64(row, "SMBIOSMinorVersion");
                if (smMajor is > 0)
                {
                    biosDetails.Add($"SMBIOS: {smMajor}.{smMinor ?? 0}");
                }

                return (new HardwareInventoryEntry(
                    HardwareInventoryCategory.Motherboard,
                    $"BIOS {version}",
                    JoinDetails(biosDetails)), 1);
            },
            entries);

        var (totalMemorySlots, maxSupportedMemoryBytes) = ReadMemoryArraySummary(cancellationToken);
        var populatedMemoryModules = CountWmiRows(@"root\cimv2", "SELECT Capacity FROM Win32_PhysicalMemory", cancellationToken);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Manufacturer, PartNumber, Capacity, ConfiguredClockSpeed, Speed, SMBIOSMemoryType, FormFactor, ConfiguredVoltage, DeviceLocator, BankLabel FROM Win32_PhysicalMemory",
            cancellationToken,
            row =>
            {
                var manufacturer = NormalizeMemoryManufacturer(ManagementText(row, "Manufacturer"));
                var partNumber = ManagementText(row, "PartNumber");
                var capacity = ManagementUInt64(row, "Capacity");
                var configuredSpeed = ManagementUInt64(row, "ConfiguredClockSpeed") ?? ManagementUInt64(row, "Speed");
                var memoryType = MemoryTypeText(ManagementUInt64(row, "SMBIOSMemoryType"));
                var formFactor = MemoryFormFactorText(ManagementUInt64(row, "FormFactor"));
                var voltageMv = ManagementUInt64(row, "ConfiguredVoltage");
                var name = JoinNonEmpty(manufacturer, partNumber) ?? "Memory module";
                var details = new List<string>();
                AddNamedDetail(details, "Slot", ManagementText(row, "DeviceLocator"));
                AddNamedDetail(details, "Bank", ManagementText(row, "BankLabel"));
                if (totalMemorySlots > 0 && populatedMemoryModules > 0)
                {
                    details.Add($"Slots: {populatedMemoryModules} / {totalMemorySlots}");
                }

                details.Add(capacity is > 0 ? $"Capacity: {FormatCapacity(capacity.Value)}" : "Capacity: --");
                details.Add(memoryType is not null ? $"Memory type: {memoryType}" : "Memory type: --");
                if (formFactor is not null)
                {
                    details.Add($"Form factor: {formFactor}");
                }

                details.Add(configuredSpeed is > 0
                    ? $"Configured speed: {configuredSpeed.Value.ToString(CultureInfo.InvariantCulture)} MT/s"
                    : "Configured speed: --");
                var ratedSpeed = ManagementUInt64(row, "Speed");
                if (ratedSpeed is > 0 && ratedSpeed != configuredSpeed)
                {
                    details.Add($"Rated speed: {ratedSpeed.Value.ToString(CultureInfo.InvariantCulture)} MT/s");
                }

                if (voltageMv is >= 500 and <= 5_000)
                {
                    details.Add($"Voltage: {(voltageMv.Value / 1000d).ToString("0.00", CultureInfo.InvariantCulture)} V");
                }

                if (maxSupportedMemoryBytes > 0)
                {
                    details.Add($"Board max: {FormatCapacity(maxSupportedMemoryBytes)}");
                }

                return (new HardwareInventoryEntry(
                    HardwareInventoryCategory.Memory,
                    name,
                    JoinDetails(details)), 0);
            },
            entries);

        var registryVramByAdapter = ReadRegistryGpuMemorySizes();
        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Name, VideoProcessor, AdapterCompatibility, AdapterRAM, DriverVersion, DriverDate, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController",
            cancellationToken,
            row =>
            {
                var name = ManagementText(row, "Name");
                if (name is null)
                {
                    return null;
                }

                var vendor = ManagementText(row, "AdapterCompatibility");
                var isVirtualDisplay = IsVirtualDisplayAdapter(name, vendor);
                var details = new List<string>();
                AddNamedDetail(details, "Vendor", vendor);
                var vramBytes = ResolveAdapterVramBytes(name, ManagementUInt64(row, "AdapterRAM"), registryVramByAdapter);
                if (vramBytes is > 0)
                {
                    details.Add($"VRAM: {FormatCapacity(vramBytes.Value)}");
                }

                AddNamedDetail(details, "Driver", ManagementText(row, "DriverVersion"));
                var driverDate = ParseWmiDate(ManagementText(row, "DriverDate"));
                if (driverDate is not null)
                {
                    details.Add($"Driver date: {driverDate}");
                }

                var width = ManagementUInt64(row, "CurrentHorizontalResolution");
                var height = ManagementUInt64(row, "CurrentVerticalResolution");
                if (width is > 0 && height is > 0)
                {
                    details.Add($"Output: {width} × {height}");
                }
                else if (isVirtualDisplay)
                {
                    details.Add("Role: Virtual display");
                }
                else
                {
                    details.Add("Output: Standby");
                }

                var refresh = ManagementUInt64(row, "CurrentRefreshRate");
                if (refresh is > 1 && refresh != uint.MaxValue)
                {
                    details.Add($"Refresh rate: {refresh} Hz");
                }

                return (new HardwareInventoryEntry(HardwareInventoryCategory.Graphics, name, JoinDetails(details)), isVirtualDisplay ? 1 : 0);
            },
            entries);

        var monitorSizesByInstance = ReadMonitorPhysicalSizes(cancellationToken);
        AddWindowsManagementRows(
            @"root\wmi",
            "SELECT InstanceName, UserFriendlyName, ManufacturerName, YearOfManufacture, WeekOfManufacture FROM WmiMonitorID WHERE Active = True",
            cancellationToken,
            row =>
            {
                var name = DecodeManagementCharacterArray(row["UserFriendlyName"]);
                var manufacturer = DecodeManagementCharacterArray(row["ManufacturerName"]);
                if (name is null) return null;
                var details = new List<string>();
                AddNamedDetail(details, "Vendor", manufacturer);
                var instanceName = ManagementText(row, "InstanceName");
                if (instanceName is not null && monitorSizesByInstance.TryGetValue(instanceName, out var sizeText))
                {
                    details.Add($"Screen size: {sizeText}");
                }

                var year = ManagementUInt64(row, "YearOfManufacture");
                var week = ManagementUInt64(row, "WeekOfManufacture");
                if (year is >= 1990 and <= 2100)
                {
                    details.Add(week is >= 1 and <= 53
                        ? $"Manufactured: {year}, week {week}"
                        : $"Manufactured: {year}");
                }
                return (new HardwareInventoryEntry(HardwareInventoryCategory.Display, name, JoinDetails(details)), 0);
            },
            entries);

        var storageMetaByIndex = ReadPhysicalDiskMetadata(cancellationToken);
        var driveLettersByIndex = ReadDiskDriveLetters(cancellationToken);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Index, Model, Size, InterfaceType, MediaType, FirmwareRevision, Partitions FROM Win32_DiskDrive",
            cancellationToken,
            row =>
            {
                var model = ManagementText(row, "Model");
                if (model is null)
                {
                    return null;
                }

                var index = ManagementUInt64(row, "Index");
                var details = new List<string>();
                var size = ManagementUInt64(row, "Size");
                if (size is > 0)
                {
                    details.Add($"Capacity: {FormatCapacity(size.Value)}");
                }

                StorageDiskMeta? meta = null;
                if (index.HasValue && storageMetaByIndex.TryGetValue((int)index.Value, out var foundMeta))
                {
                    meta = foundMeta;
                }

                var bus = meta?.BusType ?? NormalizeLegacyDiskInterface(ManagementText(row, "InterfaceType"), model);
                if (bus is not null)
                {
                    details.Add($"Bus: {bus}");
                }

                var media = meta?.MediaType ?? NormalizeLegacyMediaType(ManagementText(row, "MediaType"), bus);
                if (media is not null)
                {
                    details.Add($"Media type: {media}");
                }

                if (index.HasValue && driveLettersByIndex.TryGetValue((int)index.Value, out var letters) && letters.Length > 0)
                {
                    details.Add($"Volumes: {letters}");
                }

                if (meta?.HealthStatus is not null)
                {
                    details.Add($"Health: {meta.HealthStatus}");
                }

                if (meta?.PowerOnHours is > 0)
                {
                    details.Add($"Power-on hours: {meta.PowerOnHours.Value.ToString(CultureInfo.InvariantCulture)} h");
                }

                AddNamedDetail(details, "Firmware", ManagementText(row, "FirmwareRevision"));
                var partitions = ManagementUInt64(row, "Partitions");
                if (partitions is > 0) details.Add($"Partitions: {partitions}");

                var isSystemDisk = index.HasValue &&
                                   driveLettersByIndex.TryGetValue((int)index.Value, out var vol) &&
                                   vol.Contains("C:", StringComparison.OrdinalIgnoreCase);
                return (new HardwareInventoryEntry(
                    HardwareInventoryCategory.Storage,
                    model,
                    JoinDetails(details)), isSystemDisk ? 0 : 1);
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Name, Manufacturer, Status, ProductName FROM Win32_SoundDevice",
            cancellationToken,
            row =>
            {
                var name = ManagementText(row, "Name");
                if (name is null) return null;
                var audioDetails = new List<string>();
                var vendor = ManagementText(row, "Manufacturer");
                if (vendor is not null) audioDetails.Add($"Vendor: {vendor}");
                var status = ManagementText(row, "Status");
                if (status is not null) audioDetails.Add($"Status: {status}");
                return (new HardwareInventoryEntry(
                    HardwareInventoryCategory.Audio,
                    name,
                    JoinDetails(audioDetails)), 0);
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Name, NetConnectionID, Manufacturer, AdapterType, Speed, NetEnabled FROM Win32_NetworkAdapter WHERE PhysicalAdapter = True",
            cancellationToken,
            row =>
            {
                var name = ManagementText(row, "Name");
                if (name is null)
                {
                    return null;
                }

                var connId = ManagementText(row, "NetConnectionID");
                var vendor = ManagementText(row, "Manufacturer");
                var isVirtual = IsVirtualNetworkAdapter(connId ?? string.Empty, $"{name} {vendor}");
                var details = new List<string>();
                if (connId is not null)
                {
                    details.Add($"Connection: {connId}");
                }

                AddNamedDetail(details, "Vendor", vendor);
                var adapterType = ManagementText(row, "AdapterType");
                if (adapterType is not null)
                {
                    details.Add($"Adapter type: {adapterType}");
                }

                var speed = ManagementUInt64(row, "Speed");
                if (speed is > 0 and < 1_000_000_000_000UL)
                {
                    details.Add($"Link speed: {FormatLinkSpeed((long)Math.Min(speed.Value, (ulong)long.MaxValue))}");
                }

                details.Add(ManagementBoolean(row, "NetEnabled") switch
                {
                    true => "Status: Enabled",
                    false => "Status: Disabled",
                    null => "Status: Unknown",
                });
                return (new HardwareInventoryEntry(
                    HardwareInventoryCategory.Network,
                    name,
                    JoinDetails(details)), isVirtual ? 1 : 0);
            },
            entries);

        foreach (var (category, query, hasManufacturer) in new[]
        {
            (HardwareInventoryCategory.Battery, "SELECT Name, Status FROM Win32_Battery", false),
            (HardwareInventoryCategory.Keyboard, "SELECT Name, Status FROM Win32_Keyboard", false),
            (HardwareInventoryCategory.PointingDevice, "SELECT Name, Manufacturer, Status FROM Win32_PointingDevice", true),
            (HardwareInventoryCategory.Bluetooth, "SELECT Name, Manufacturer, Status FROM Win32_PnPEntity WHERE PNPClass = 'Bluetooth'", true),
            (HardwareInventoryCategory.UsbController, "SELECT Name, Manufacturer, Status FROM Win32_USBController", true),
        })
        {
            AddWindowsManagementRows(@"root\cimv2", query, cancellationToken, row =>
            {
                var name = ManagementText(row, "Name");
                if (name is null) return null;
                var details = new List<string>();
                var manufacturer = hasManufacturer ? ManagementText(row, "Manufacturer") : null;
                var status = ManagementText(row, "Status");
                if (manufacturer is not null) AddNamedDetail(details, "Vendor", manufacturer);
                if (status is not null) AddNamedDetail(details, "Status", status);
                return (new HardwareInventoryEntry(category, name, JoinDetails(details)), 0);
            }, entries);
        }

        return entries
            .OrderBy(static item => item.Entry.Category)
            .ThenBy(static item => item.SortPriority)
            .ThenBy(static item => item.Entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(static item => item.Entry)
            .ToArray();
    }

    private static string ReadWindowsOperatingSystemDescription()
    {
        var productName = ReadWindowsRegistryText(WindowsCurrentVersionRegistryPath, "ProductName")
            ?? "Microsoft Windows";
        var buildText = ReadWindowsRegistryText(WindowsCurrentVersionRegistryPath, "CurrentBuildNumber");
        if (int.TryParse(buildText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var build) &&
            build >= 22000 && productName.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
        {
            productName = productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
        }

        // Win10 1809~2004 exposes ReleaseId instead of DisplayVersion.
        var displayVersion = ReadWindowsRegistryText(WindowsCurrentVersionRegistryPath, "DisplayVersion")
            ?? ReadWindowsRegistryText(WindowsCurrentVersionRegistryPath, "ReleaseId");
        var ubr = ReadWindowsRegistryDwordText(WindowsCurrentVersionRegistryPath, "UBR");
        var buildSuffix = !string.IsNullOrWhiteSpace(buildText)
            ? (ubr is not null ? $"(Build {buildText}.{ubr})" : $"(Build {buildText})")
            : null;
        return JoinNonEmpty(productName, displayVersion, buildSuffix) ?? productName;
    }

    private static string? ReadWindowsRegistryDwordText(string keyName, string valueName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var value = Registry.GetValue(keyName, valueName, null);
            return value is int i ? i.ToString(CultureInfo.InvariantCulture) : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static void AddWindowsManagementRows(
        string namespacePath,
        string query,
        CancellationToken cancellationToken,
        Func<ManagementBaseObject, (HardwareInventoryEntry Entry, int SortPriority)?> projector,
        ICollection<(HardwareInventoryEntry Entry, int SortPriority)> destination)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(namespacePath, query);
            using var results = searcher.Get();
            foreach (ManagementBaseObject row in results)
            {
                using (row)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = projector(row);
                    if (entry is not null)
                    {
                        destination.Add(entry.Value);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is ManagementException
            or UnauthorizedAccessException
            or InvalidOperationException
            or COMException)
        {
            // One unavailable WMI class must not hide independently readable hardware groups.
        }
    }

    private sealed record StorageDiskMeta(
        string? BusType,
        string? MediaType,
        string? HealthStatus,
        ulong? PowerOnHours);

    private static (int TotalSlots, ulong MaxCapacityBytes) ReadMemoryArraySummary(CancellationToken cancellationToken)
    {
        var slots = 0;
        ulong maxBytes = 0;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\cimv2",
                "SELECT MemoryDevices, MaxCapacity, MaxCapacityEx FROM Win32_PhysicalMemoryArray WHERE Use = 3");
            using var results = searcher.Get();
            foreach (ManagementBaseObject row in results)
            {
                using (row)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var dev = ManagementUInt64(row, "MemoryDevices");
                    if (dev is > 0 and <= 128)
                    {
                        slots += (int)dev.Value;
                    }

                    var capExKb = ManagementUInt64(row, "MaxCapacityEx") ?? ManagementUInt64(row, "MaxCapacity");
                    if (capExKb is > 0 and < 1_000_000_000UL)
                    {
                        maxBytes += capExKb.Value * 1024UL;
                    }
                }
            }
        }
        catch
        {
            // Optional SMBIOS memory array metadata.
        }

        return (slots, maxBytes);
    }

    private static int CountWmiRows(string namespacePath, string query, CancellationToken cancellationToken)
    {
        var count = 0;
        try
        {
            using var searcher = new ManagementObjectSearcher(namespacePath, query);
            using var results = searcher.Get();
            foreach (ManagementBaseObject row in results)
            {
                using (row)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    count++;
                }
            }
        }
        catch
        {
            return 0;
        }

        return count;
    }

    private static Dictionary<string, ulong> ReadRegistryGpuMemorySizes()
    {
        var map = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var displayClass = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (displayClass is null)
            {
                return map;
            }

            foreach (var subName in displayClass.GetSubKeyNames())
            {
                if (subName.Length != 4 || !char.IsDigit(subName[0]))
                {
                    continue;
                }

                using var sub = displayClass.OpenSubKey(subName);
                var desc = sub?.GetValue("DriverDesc") as string;
                if (string.IsNullOrWhiteSpace(desc))
                {
                    continue;
                }

                ulong bytes = 0;
                var qw = sub?.GetValue("HardwareInformation.qwMemorySize");
                if (qw is long l && l > 0)
                {
                    bytes = (ulong)l;
                }
                else if (qw is byte[] arr && arr.Length >= 8)
                {
                    bytes = BitConverter.ToUInt64(arr, 0);
                }

                if (bytes > 0)
                {
                    map[desc.Trim()] = Math.Max(map.GetValueOrDefault(desc.Trim()), bytes);
                }
            }
        }
        catch
        {
            // Optional 64-bit VRAM size lookup.
        }

        return map;
    }

    private static ulong? ResolveAdapterVramBytes(
        string adapterName,
        ulong? wmiAdapterRam,
        IReadOnlyDictionary<string, ulong> registryVram)
    {
        if (registryVram.TryGetValue(adapterName, out var exactBytes) && exactBytes > 0)
        {
            return exactBytes;
        }

        // Win32_VideoController.AdapterRAM is uint32 and saturates at ~4 GiB (4293918720).
        return wmiAdapterRam is > 0 and < 4_290_000_000UL ? wmiAdapterRam : null;
    }

    private static bool IsVirtualDisplayAdapter(string name, string? vendor)
    {
        var text = $"{name} {vendor}";
        return text.Contains("OrayIdd", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Parsec", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Virtual Display", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Indirect Display", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Basic Display", StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> ReadMonitorPhysicalSizes(CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi",
                "SELECT InstanceName, MaxHorizontalImageSize, MaxVerticalImageSize FROM WmiMonitorBasicDisplayParams WHERE Active = True");
            using var results = searcher.Get();
            foreach (ManagementBaseObject row in results)
            {
                using (row)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var instance = ManagementText(row, "InstanceName");
                    var widthCm = ManagementUInt64(row, "MaxHorizontalImageSize");
                    var heightCm = ManagementUInt64(row, "MaxVerticalImageSize");
                    if (instance is not null && widthCm is >= 15 and <= 250 && heightCm is >= 10 and <= 160)
                    {
                        var diagInches = Math.Sqrt(widthCm.Value * widthCm.Value + heightCm.Value * heightCm.Value) / 2.54d;
                        map[instance] = $"{diagInches:0.0}\" ({widthCm} × {heightCm} cm)";
                    }
                }
            }
        }
        catch
        {
            // Optional EDID physical display dimensions.
        }

        return map;
    }

    private static Dictionary<int, StorageDiskMeta> ReadPhysicalDiskMetadata(CancellationToken cancellationToken)
    {
        var map = new Dictionary<int, StorageDiskMeta>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT * FROM MSFT_PhysicalDisk");
            using var results = searcher.Get();
            foreach (ManagementObject disk in results)
            {
                using (disk)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var idText = ManagementText(disk, "DeviceId");
                    if (!int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var diskIndex))
                    {
                        continue;
                    }

                    var bus = ManagementUInt64(disk, "BusType") switch
                    {
                        17 => "NVMe",
                        11 => "SATA",
                        10 => "SAS",
                        8 => "RAID",
                        7 => "USB",
                        3 => "ATA",
                        1 => "SCSI",
                        _ => null,
                    };
                    var media = ManagementUInt64(disk, "MediaType") switch
                    {
                        4 => "SSD",
                        3 => "HDD",
                        5 => "SCM",
                        _ => null,
                    };
                    var health = ManagementUInt64(disk, "HealthStatus") switch
                    {
                        0 => "Healthy",
                        1 => "Warning",
                        2 => "Unhealthy",
                        _ => null,
                    };

                    ulong? hours = null;
                    try
                    {
                        using var related = disk.GetRelated("MSFT_StorageReliabilityCounter");
                        if (related is not null)
                        {
                            foreach (ManagementBaseObject rel in related)
                            {
                                using (rel)
                                {
                                    hours ??= ManagementUInt64(rel, "PowerOnHours");
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Optional reliability association.
                    }

                    map[diskIndex] = new StorageDiskMeta(bus, media, health, hours);
                }
            }
        }
        catch
        {
            // Optional Windows Storage WMI enrichment.
        }

        return map;
    }

    private static Dictionary<int, string> ReadDiskDriveLetters(CancellationToken cancellationToken)
    {
        var map = new Dictionary<int, string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\cimv2",
                "SELECT * FROM Win32_DiskDrive");
            using var drives = searcher.Get();
            foreach (ManagementObject drive in drives)
            {
                using (drive)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var idx = ManagementUInt64(drive, "Index");
                    if (!idx.HasValue)
                    {
                        continue;
                    }

                    var letters = new List<string>();
                    using var partitions = drive.GetRelated("Win32_DiskPartition");
                    if (partitions is not null)
                    {
                        foreach (ManagementObject part in partitions)
                        {
                            using (part)
                            {
                                using var logicals = part.GetRelated("Win32_LogicalDisk");
                                if (logicals is null)
                                {
                                    continue;
                                }

                                foreach (ManagementBaseObject logical in logicals)
                                {
                                    using (logical)
                                    {
                                        var letter = ManagementText(logical, "DeviceID");
                                        if (!string.IsNullOrWhiteSpace(letter))
                                        {
                                            letters.Add(letter);
                                        }
                                    }
                                }
                            }
                        }
                    }

                    if (letters.Count > 0)
                    {
                        map[(int)idx.Value] = string.Join(", ", letters.OrderBy(static x => x, StringComparer.OrdinalIgnoreCase));
                    }
                }
            }
        }
        catch
        {
            // Optional drive-to-volume association.
        }

        return map;
    }

    private static string? NormalizeLegacyDiskInterface(string? raw, string model)
    {
        if (model.Contains("NVMe", StringComparison.OrdinalIgnoreCase))
        {
            return "NVMe";
        }

        return raw switch
        {
            "IDE" => "SATA",
            _ => raw,
        };
    }

    private static string? NormalizeLegacyMediaType(string? raw, string? bus)
    {
        if (string.Equals(bus, "NVMe", StringComparison.OrdinalIgnoreCase))
        {
            return "SSD";
        }

        if (raw is not null && raw.Contains("Fixed hard disk", StringComparison.OrdinalIgnoreCase))
        {
            return "Fixed drive";
        }

        return raw;
    }

    private static string? ParseWmiDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length < 8)
        {
            return null;
        }

        for (var i = 0; i < 8; i++)
        {
            if (!char.IsAsciiDigit(raw[i]))
            {
                return null;
            }
        }

        return $"{raw[..4]}-{raw[4..6]}-{raw[6..8]}";
    }

    private static string? NormalizeMemoryManufacturer(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        return trimmed.ToUpperInvariant() switch
        {
            "0875" => "Jiahe Jinwei (0875)",
            "80AD" or "00AD" => "SK Hynix",
            "80CE" or "00CE" => "Samsung",
            "802C" or "002C" => "Micron",
            "0198" or "7F98" => "Kingston",
            "04CB" => "ADATA",
            "029E" => "Corsair",
            "04CD" => "G.Skill",
            "859B" => "Crucial",
            "0B03" => "CXMT",
            "0710" => "KingBank",
            _ => trimmed,
        };
    }

    private static string? MemoryFormFactorText(ulong? value) => value switch
    {
        8 => "DIMM",
        12 => "SODIMM",
        13 => "SRIMM",
        _ => null,
    };

    private static void AddCacheDetail(List<string> details, string label, ulong? kibibytes)
    {
        if (kibibytes is not > 0)
        {
            details.Add($"{label}: --");
            return;
        }

        details.Add(kibibytes.Value >= 1024
            ? $"{label}: {(kibibytes.Value / 1024d).ToString("0.#", CultureInfo.InvariantCulture)} MiB"
            : $"{label}: {kibibytes.Value.ToString(CultureInfo.InvariantCulture)} KiB");
    }

    private static void AddNamedDetail(List<string> details, string label, string? value)
    {
        details.Add($"{label}: {(string.IsNullOrWhiteSpace(value) ? "--" : value)}");
    }

    private static string? ManagementText(ManagementBaseObject row, string propertyName)
    {
        var value = row[propertyName]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static ulong? ManagementUInt64(ManagementBaseObject row, string propertyName)
    {
        var value = row[propertyName];
        if (value is null)
        {
            return null;
        }

        try
        {
            return Convert.ToUInt64(value, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException)
        {
            return null;
        }
    }

    private static bool? ManagementBoolean(ManagementBaseObject row, string propertyName)
    {
        var value = row[propertyName];
        if (value is null)
        {
            return null;
        }

        try
        {
            return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is FormatException or InvalidCastException)
        {
            return null;
        }
    }
#pragma warning restore CA1416

    private static string? DecodeManagementCharacterArray(object? value)
    {
        if (value is not ushort[] characters)
        {
            return null;
        }

        var text = new string(characters
            .TakeWhile(static character => character != 0)
            .Select(static character => (char)character)
            .ToArray()).Trim();
        return text.Length == 0 ? null : text;
    }

    private static void AddCountDetail(ICollection<string> details, ulong? value, string suffix)
    {
        if (value is > 0)
        {
            details.Add($"{value.Value.ToString(CultureInfo.InvariantCulture)} {suffix}");
        }
    }

    private static string? MemoryTypeText(ulong? value) => value switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => null,
    };

    private static string FormatCapacity(ulong bytes)
    {
        const double gibibyte = 1024d * 1024d * 1024d;
        return bytes >= gibibyte
            ? $"{bytes / gibibyte:0.#} GiB"
            : $"{bytes / (1024d * 1024d):0.#} MiB";
    }

    private static string FormatLinkSpeed(long bitsPerSecond)
    {
        const double gigabit = 1_000_000_000d;
        const double megabit = 1_000_000d;
        return bitsPerSecond >= gigabit
            ? $"{bitsPerSecond / gigabit:0.#} Gbps"
            : $"{bitsPerSecond / megabit:0.#} Mbps";
    }

    private static string? JoinNonEmpty(params string?[] values)
    {
        var available = values.Where(static value => !string.IsNullOrWhiteSpace(value)).ToArray();
        return available.Length == 0 ? null : string.Join(" · ", available);
    }

    private static string? JoinDetails(IReadOnlyCollection<string> values) =>
        values.Count == 0 ? null : string.Join(" · ", values);

    private static string? ReadWindowsRegistryText(string keyName, string valueName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return Registry.GetValue(keyName, valueName, null) as string;
    }

    private static string? ReadFirstLineIfPresent(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var reader = new StreamReader(path);
        return reader.ReadLine();
    }

    private static string? ReadLinuxProcessorModel(CancellationToken cancellationToken)
    {
        const string cpuInfoPath = "/proc/cpuinfo";
        if (!File.Exists(cpuInfoPath))
        {
            return null;
        }

        string? hardware = null;
        string? processor = null;

        foreach (var line in File.ReadLines(cpuInfoPath))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var separator = line.IndexOf(':');
            if (separator < 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (value.Length == 0)
            {
                continue;
            }

            if (key.Equals("model name", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }

            if (key.Equals("Hardware", StringComparison.OrdinalIgnoreCase))
            {
                hardware ??= value;
            }
            else if (key.Equals("Processor", StringComparison.OrdinalIgnoreCase))
            {
                processor ??= value;
            }
        }

        return hardware ?? processor;
    }

    private static ulong? ReadLinuxPhysicalMemory(CancellationToken cancellationToken)
    {
        const string memoryInfoPath = "/proc/meminfo";
        if (!File.Exists(memoryInfoPath))
        {
            return null;
        }

        foreach (var line in File.ReadLines(memoryInfoPath))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!line.StartsWith("MemTotal:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var tokens = line["MemTotal:".Length..]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tokens.Length == 0 || !ulong.TryParse(tokens[0], out var kibibytes))
            {
                return null;
            }

            return checked(kibibytes * 1024UL);
        }

        return null;
    }

    private static string? ReadMacSystemControlString(string name)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        nuint length = 0;
        if (SysctlByName(name, IntPtr.Zero, ref length, IntPtr.Zero, 0) != 0 ||
            length is 0 or > 4096)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(checked((int)length));
        try
        {
            if (SysctlByName(name, buffer, ref length, IntPtr.Zero, 0) != 0)
            {
                return null;
            }

            return Marshal.PtrToStringUTF8(buffer, checked((int)length)).TrimEnd('\0');
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static ulong? ReadMacSystemControlUInt64(string name)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        nuint length = sizeof(ulong);
        var buffer = Marshal.AllocHGlobal(sizeof(ulong));
        try
        {
            if (SysctlByName(name, buffer, ref length, IntPtr.Zero, 0) != 0 ||
                length != sizeof(ulong))
            {
                return null;
            }

            return unchecked((ulong)Marshal.ReadInt64(buffer));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("libSystem.B.dylib", EntryPoint = "sysctlbyname", SetLastError = true)]
    private static extern int SysctlByName(
        [MarshalAs(UnmanagedType.LPStr)] string name,
        IntPtr oldValue,
        ref nuint oldLength,
        IntPtr newValue,
        nuint newLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysicalBytes;
        public ulong AvailablePhysicalBytes;
        public ulong TotalPageFileBytes;
        public ulong AvailablePageFileBytes;
        public ulong TotalVirtualBytes;
        public ulong AvailableVirtualBytes;
        public ulong AvailableExtendedVirtualBytes;
    }
}

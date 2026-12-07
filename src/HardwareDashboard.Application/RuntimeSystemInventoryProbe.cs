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

        var adapters = new List<NetworkAdapterInventory>();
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

                var name = string.IsNullOrWhiteSpace(networkInterface.Name)
                    ? networkInterface.Description
                    : networkInterface.Name;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                long? speed = null;
                try
                {
                    var reportedSpeed = networkInterface.Speed;
                    if (reportedSpeed > 0)
                    {
                        speed = reportedSpeed;
                    }
                }
                catch (Exception exception) when (
                    exception is NetworkInformationException or PlatformNotSupportedException)
                {
                    // Link speed is optional; the active adapter itself is still useful.
                }

                adapters.Add(new NetworkAdapterInventory(name, NetworkAdapterState.Up, speed));
            }
            catch (Exception exception) when (
                exception is NetworkInformationException or InvalidOperationException)
            {
                // Network interfaces can disappear while they are being enumerated.
            }
        }

        return adapters
            .OrderBy(static adapter => adapter.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    // Every System.Management call below is protected by the explicit Windows guard.
    // CA1416 cannot follow that guard through the query projector delegates.
#pragma warning disable CA1416
    public IReadOnlyList<HardwareInventoryEntry> ReadDetailedHardware(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var entries = new List<HardwareInventoryEntry>();

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Name, Manufacturer, SocketDesignation, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize FROM Win32_Processor",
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
                if (maxClock is > 0)
                {
                    details.Add($"Max frequency: {maxClock.Value.ToString(CultureInfo.InvariantCulture)} MHz");
                }
                else
                {
                    details.Add("Max frequency: --");
                }
                AddKilobyteDetail(details, "L2", ManagementUInt64(row, "L2CacheSize"));
                AddKilobyteDetail(details, "L3", ManagementUInt64(row, "L3CacheSize"));

                return new HardwareInventoryEntry(
                    HardwareInventoryCategory.Processor,
                    name,
                    JoinDetails(details));
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Manufacturer, Product, Version FROM Win32_BaseBoard",
            cancellationToken,
            row =>
            {
                var name = JoinNonEmpty(ManagementText(row, "Manufacturer"), ManagementText(row, "Product"));
                return name is null ? null : new HardwareInventoryEntry(
                    HardwareInventoryCategory.Motherboard, name,
                    $"Board version: {ManagementText(row, "Version") ?? "--"}");
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Manufacturer, SMBIOSBIOSVersion FROM Win32_BIOS",
            cancellationToken,
            row =>
            {
                var version = ManagementText(row, "SMBIOSBIOSVersion");
                return version is null
                    ? null
                    : new HardwareInventoryEntry(
                        HardwareInventoryCategory.Motherboard,
                        $"BIOS {version}",
                        ManagementText(row, "Manufacturer"));
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Manufacturer, PartNumber, Capacity, ConfiguredClockSpeed, Speed, SMBIOSMemoryType, DeviceLocator, BankLabel FROM Win32_PhysicalMemory",
            cancellationToken,
            row =>
            {
                var manufacturer = ManagementText(row, "Manufacturer");
                var partNumber = ManagementText(row, "PartNumber");
                var capacity = ManagementUInt64(row, "Capacity");
                var configuredSpeed = ManagementUInt64(row, "ConfiguredClockSpeed") ?? ManagementUInt64(row, "Speed");
                var memoryType = MemoryTypeText(ManagementUInt64(row, "SMBIOSMemoryType"));
                var name = JoinNonEmpty(manufacturer, partNumber) ?? "Memory module";
                var details = new List<string>();
                AddNamedDetail(details, "Slot", ManagementText(row, "DeviceLocator"));
                AddNamedDetail(details, "Bank", ManagementText(row, "BankLabel"));
                if (capacity is > 0)
                {
                    details.Add($"Capacity: {FormatCapacity(capacity.Value)}");
                }
                else
                {
                    details.Add("Capacity: --");
                }
                if (memoryType is not null)
                {
                    details.Add($"Memory type: {memoryType}");
                }
                else
                {
                    details.Add("Memory type: --");
                }
                if (configuredSpeed is > 0)
                {
                    details.Add($"Configured speed: {configuredSpeed.Value.ToString(CultureInfo.InvariantCulture)} MT/s");
                }
                else
                {
                    details.Add("Configured speed: --");
                }
                var ratedSpeed = ManagementUInt64(row, "Speed");
                if (ratedSpeed is > 0 && ratedSpeed != configuredSpeed)
                {
                    details.Add($"Rated {ratedSpeed.Value.ToString(CultureInfo.InvariantCulture)} MT/s");
                }

                return new HardwareInventoryEntry(
                    HardwareInventoryCategory.Memory,
                    name,
                    JoinDetails(details));
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Name, VideoProcessor, AdapterCompatibility, DriverVersion, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController",
            cancellationToken,
            row =>
            {
                var name = ManagementText(row, "Name");
                if (name is null)
                {
                    return null;
                }

                var details = new List<string>();
                AddNamedDetail(details, "Vendor", ManagementText(row, "AdapterCompatibility"));
                AddNamedDetail(details, "Driver", ManagementText(row, "DriverVersion"));
                var width = ManagementUInt64(row, "CurrentHorizontalResolution");
                var height = ManagementUInt64(row, "CurrentVerticalResolution");
                if (width is > 0 && height is > 0)
                {
                    details.Add($"Output: {width} × {height}");
                }
                else
                {
                    details.Add("Output --");
                }
                var refresh = ManagementUInt64(row, "CurrentRefreshRate");
                if (refresh is > 1 && refresh != uint.MaxValue)
                {
                    details.Add($"Refresh rate: {refresh} Hz");
                }
                return new HardwareInventoryEntry(HardwareInventoryCategory.Graphics, name, JoinDetails(details));
            },
            entries);

        AddWindowsManagementRows(
            @"root\wmi",
            "SELECT UserFriendlyName, ManufacturerName, YearOfManufacture, WeekOfManufacture FROM WmiMonitorID WHERE Active = True",
            cancellationToken,
            row =>
            {
                var name = DecodeManagementCharacterArray(row["UserFriendlyName"]);
                var manufacturer = DecodeManagementCharacterArray(row["ManufacturerName"]);
                if (name is null) return null;
                var details = new List<string>();
                AddNamedDetail(details, "Vendor", manufacturer);
                var year = ManagementUInt64(row, "YearOfManufacture");
                var week = ManagementUInt64(row, "WeekOfManufacture");
                if (year is >= 1990 and <= 2100)
                {
                    details.Add(week is >= 1 and <= 53 ? $"Manufactured {year}, week {week}" : $"Manufactured {year}");
                }
                return new HardwareInventoryEntry(HardwareInventoryCategory.Display, name, JoinDetails(details));
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Model, Size, InterfaceType, MediaType, FirmwareRevision, Partitions FROM Win32_DiskDrive",
            cancellationToken,
            row =>
            {
                var model = ManagementText(row, "Model");
                if (model is null)
                {
                    return null;
                }

                var details = new List<string>();
                var size = ManagementUInt64(row, "Size");
                if (size is > 0)
                {
                    details.Add($"Capacity: {FormatCapacity(size.Value)}");
                }
                var interfaceType = ManagementText(row, "InterfaceType");
                if (interfaceType is not null)
                {
                    details.Add($"Interface: {interfaceType}");
                }
                var mediaType = ManagementText(row, "MediaType");
                if (mediaType is not null)
                {
                    details.Add($"Media type: {mediaType}");
                }
                AddNamedDetail(details, "Firmware", ManagementText(row, "FirmwareRevision"));
                var partitions = ManagementUInt64(row, "Partitions");
                if (partitions is > 0) details.Add($"Partitions: {partitions}");

                return new HardwareInventoryEntry(
                    HardwareInventoryCategory.Storage,
                    model,
                    JoinDetails(details));
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Name, Manufacturer, Status, ProductName FROM Win32_SoundDevice",
            cancellationToken,
            row =>
            {
                var name = ManagementText(row, "Name");
                return name is null
                    ? null
                    : new HardwareInventoryEntry(
                        HardwareInventoryCategory.Audio,
                        name,
                        JoinNonEmpty(ManagementText(row, "Manufacturer"), ManagementText(row, "ProductName"), ManagementText(row, "Status")));
            },
            entries);

        AddWindowsManagementRows(
            @"root\cimv2",
            "SELECT Name, Manufacturer, AdapterType, Speed, NetEnabled FROM Win32_NetworkAdapter WHERE PhysicalAdapter = True",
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
                var adapterType = ManagementText(row, "AdapterType");
                if (adapterType is not null)
                {
                    details.Add(adapterType);
                }
                var speed = ManagementUInt64(row, "Speed");
                if (speed is > 0)
                {
                    details.Add(FormatLinkSpeed((long)Math.Min(speed.Value, (ulong)long.MaxValue)));
                }
                details.Add(ManagementBoolean(row, "NetEnabled") switch
                {
                    true => "enabled", false => "disabled", null => "state unavailable",
                });
                return new HardwareInventoryEntry(
                    HardwareInventoryCategory.Network,
                    name,
                    JoinDetails(details));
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
                return new HardwareInventoryEntry(category, name, JoinDetails(details));
            }, entries);
        }

        return entries
            .OrderBy(static entry => entry.Category)
            .ThenBy(static entry => entry.Name, StringComparer.OrdinalIgnoreCase)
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

        var displayVersion = ReadWindowsRegistryText(WindowsCurrentVersionRegistryPath, "DisplayVersion");
        return JoinNonEmpty(productName, displayVersion) ?? productName;
    }

    private static void AddWindowsManagementRows(
        string namespacePath,
        string query,
        CancellationToken cancellationToken,
        Func<ManagementBaseObject, HardwareInventoryEntry?> projector,
        ICollection<HardwareInventoryEntry> destination)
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
                        destination.Add(entry);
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

    private static void AddNamedDetail(List<string> details, string label, string? value)
    {
        details.Add($"{label}: {(string.IsNullOrWhiteSpace(value) ? "--" : value)}");
    }

    private static void AddKilobyteDetail(List<string> details, string label, ulong? value)
    {
        details.Add(value is > 0 ? $"{label}: {value.Value.ToString(CultureInfo.InvariantCulture)} KiB" : $"{label}: --");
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

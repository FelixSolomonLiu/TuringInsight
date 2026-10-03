using System.ComponentModel;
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

    public string OperatingSystemDescription => RuntimeInformation.OSDescription;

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

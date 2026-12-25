// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace HardwareDashboard.Application;

internal interface ISystemTelemetryProbe
{
    ProbeResult<CpuTimeCounters> ReadCpuTimeCounters();

    ProbeResult<MemoryCounters> ReadMemoryCounters();

    ProbeResult<NetworkByteCounters> ReadNetworkByteCounters();

    ProbeResult<DriveSpaceCounters> ReadSystemDriveSpaceCounters();
}

internal readonly record struct CpuTimeCounters(ulong Total, ulong Idle);

internal readonly record struct MemoryCounters(
    ulong TotalBytes,
    ulong AvailableBytes,
    ulong? CommittedBytes = null,
    ulong? CommitLimitBytes = null,
    ulong? CachedBytes = null,
    ulong? KernelPagedBytes = null,
    ulong? KernelNonpagedBytes = null,
    uint? ProcessCount = null,
    uint? ThreadCount = null,
    uint? HandleCount = null);

internal readonly record struct NetworkByteCounters(
    ulong ReceivedBytes,
    ulong TransmittedBytes,
    string InterfaceSetSignature = "");

internal readonly record struct DriveSpaceCounters(ulong TotalBytes, ulong AvailableBytes);

internal readonly record struct ProbeResult<T>
    where T : struct
{
    private ProbeResult(T? value, string? diagnostic)
    {
        Value = value;
        Diagnostic = diagnostic;
    }

    public bool IsSuccess => Value.HasValue;

    public T? Value { get; }

    public string? Diagnostic { get; }

    public static ProbeResult<T> Success(T value) => new(value, null);

    public static ProbeResult<T> Unavailable(string diagnostic) =>
        new(null, string.IsNullOrWhiteSpace(diagnostic) ? "Telemetry is unavailable." : diagnostic.Trim());
}

/// <summary>
/// Reads only operating-system counters. It does not invoke external commands, access the
/// network, load a driver, request elevation, or perform hardware control.
/// </summary>
internal sealed class SystemTelemetryProbe : ISystemTelemetryProbe
{
    private const string ProcStatPath = "/proc/stat";
    private const string ProcMemInfoPath = "/proc/meminfo";
    private const string ProcNetDevPath = "/proc/net/dev";

    public ProbeResult<CpuTimeCounters> ReadCpuTimeCounters()
    {
        if (OperatingSystem.IsWindows())
        {
            return ReadWindowsCpuTimeCounters();
        }

        if (OperatingSystem.IsLinux())
        {
            return ReadLinuxFile(ProcStatPath, LinuxProcTelemetryParser.ParseCpuTimeCounters);
        }

        return Unsupported<CpuTimeCounters>();
    }

    public ProbeResult<MemoryCounters> ReadMemoryCounters()
    {
        if (OperatingSystem.IsWindows())
        {
            return ReadWindowsMemoryCounters();
        }

        if (OperatingSystem.IsLinux())
        {
            return ReadLinuxFile(ProcMemInfoPath, LinuxProcTelemetryParser.ParseMemoryCounters);
        }

        return Unsupported<MemoryCounters>();
    }

    public ProbeResult<NetworkByteCounters> ReadNetworkByteCounters()
    {
        if (OperatingSystem.IsWindows())
        {
            return ReadWindowsNetworkByteCounters();
        }

        if (OperatingSystem.IsLinux())
        {
            return ReadLinuxFile(ProcNetDevPath, LinuxProcTelemetryParser.ParseNetworkByteCounters);
        }

        return Unsupported<NetworkByteCounters>();
    }

    public ProbeResult<DriveSpaceCounters> ReadSystemDriveSpaceCounters()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            return Unsupported<DriveSpaceCounters>();
        }

        var root = OperatingSystem.IsWindows()
            ? Path.GetPathRoot(Environment.SystemDirectory)
            : Path.DirectorySeparatorChar.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(root))
        {
            return ProbeResult<DriveSpaceCounters>.Unavailable(
                "The system-drive root could not be determined.");
        }

        try
        {
            var drive = new DriveInfo(root);
            if (!drive.IsReady || drive.TotalSize <= 0 || drive.AvailableFreeSpace < 0 ||
                drive.AvailableFreeSpace > drive.TotalSize)
            {
                return ProbeResult<DriveSpaceCounters>.Unavailable(
                    "The system drive returned inconsistent free-space counters.");
            }

            return ProbeResult<DriveSpaceCounters>.Success(new DriveSpaceCounters(
                (ulong)drive.TotalSize,
                (ulong)drive.AvailableFreeSpace));
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or PlatformNotSupportedException
            or System.Security.SecurityException)
        {
            return ProbeResult<DriveSpaceCounters>.Unavailable(
                $"System-drive space could not be read ({exception.GetType().Name}).");
        }
    }

    private static ProbeResult<CpuTimeCounters> ReadWindowsCpuTimeCounters()
    {
        if (!WindowsNativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return Win32Failure<CpuTimeCounters>("GetSystemTimes");
        }

        try
        {
            var idleValue = idle.ToUInt64();
            var total = checked(kernel.ToUInt64() + user.ToUInt64());
            if (idleValue > total)
            {
                return ProbeResult<CpuTimeCounters>.Unavailable(
                    "GetSystemTimes returned inconsistent CPU counters.");
            }

            return ProbeResult<CpuTimeCounters>.Success(new CpuTimeCounters(total, idleValue));
        }
        catch (OverflowException)
        {
            return ProbeResult<CpuTimeCounters>.Unavailable(
                "GetSystemTimes CPU counters overflowed during aggregation.");
        }
    }

    private static ProbeResult<MemoryCounters> ReadWindowsMemoryCounters()
    {
        var status = new WindowsNativeMethods.MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<WindowsNativeMethods.MemoryStatusEx>(),
        };

        if (!WindowsNativeMethods.GlobalMemoryStatusEx(ref status))
        {
            return Win32Failure<MemoryCounters>("GlobalMemoryStatusEx");
        }

        if (status.TotalPhysical == 0 || status.AvailablePhysical > status.TotalPhysical)
        {
            return ProbeResult<MemoryCounters>.Unavailable(
                "GlobalMemoryStatusEx returned inconsistent physical-memory counters.");
        }

        ulong? committedBytes = null;
        ulong? commitLimitBytes = null;
        if (status.TotalPageFile > 0 && status.AvailablePageFile <= status.TotalPageFile)
        {
            commitLimitBytes = status.TotalPageFile;
            committedBytes = status.TotalPageFile - status.AvailablePageFile;
        }

        ulong? cachedBytes = null;
        ulong? kernelPagedBytes = null;
        ulong? kernelNonpagedBytes = null;
        uint? processCount = null;
        uint? threadCount = null;
        uint? handleCount = null;
        if (Native.TuringNativeInterop.TryReadSystem(out var nativeSys) && nativeSys.ProcessCount > 0)
        {
            processCount = nativeSys.ProcessCount;
            threadCount = nativeSys.ThreadCount > 0 ? nativeSys.ThreadCount : null;
            handleCount = nativeSys.HandleCount > 0 ? nativeSys.HandleCount : null;
        }

        var performance = new WindowsNativeMethods.PerformanceInformation
        {
            Size = (uint)Marshal.SizeOf<WindowsNativeMethods.PerformanceInformation>(),
        };
        if (WindowsNativeMethods.GetPerformanceInfo(ref performance, performance.Size))
        {
            var pageSize = performance.PageSize.ToUInt64();
            if (!processCount.HasValue && performance.ProcessCount > 0)
            {
                processCount = performance.ProcessCount;
            }

            if (!threadCount.HasValue && performance.ThreadCount > 0)
            {
                threadCount = performance.ThreadCount;
            }

            if (!handleCount.HasValue && performance.HandleCount > 0)
            {
                handleCount = performance.HandleCount;
            }

            try
            {
                var candidate = checked(performance.SystemCache.ToUInt64() * pageSize);
                if (candidate <= status.TotalPhysical)
                {
                    cachedBytes = candidate;
                }
            }
            catch (OverflowException)
            {
                // The primary physical-memory counters remain valid. Cache is optional.
            }

            try
            {
                kernelPagedBytes = checked(performance.KernelPaged.ToUInt64() * pageSize);
            }
            catch (OverflowException)
            {
            }

            try
            {
                kernelNonpagedBytes = checked(performance.KernelNonPaged.ToUInt64() * pageSize);
            }
            catch (OverflowException)
            {
            }
        }

        return ProbeResult<MemoryCounters>.Success(new MemoryCounters(
            status.TotalPhysical,
            status.AvailablePhysical,
            committedBytes,
            commitLimitBytes,
            cachedBytes,
            kernelPagedBytes,
            kernelNonpagedBytes,
            processCount,
            threadCount,
            handleCount));
    }

    private static ProbeResult<NetworkByteCounters> ReadWindowsNetworkByteCounters()
    {
        try
        {
            ulong received = 0;
            ulong transmitted = 0;
            var eligibleCount = 0;
            var interfaceIds = new List<string>();

            foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                var statistics = networkInterface.GetIPStatistics();
                if (statistics.BytesReceived < 0 || statistics.BytesSent < 0)
                {
                    return ProbeResult<NetworkByteCounters>.Unavailable(
                        "A network interface returned a negative byte counter.");
                }

                received = checked(received + (ulong)statistics.BytesReceived);
                transmitted = checked(transmitted + (ulong)statistics.BytesSent);
                interfaceIds.Add(networkInterface.Id);
                eligibleCount++;
            }

            return eligibleCount == 0
                ? ProbeResult<NetworkByteCounters>.Unavailable(
                    "No non-loopback network interfaces were available.")
                : ProbeResult<NetworkByteCounters>.Success(
                    new NetworkByteCounters(
                        received,
                        transmitted,
                        CreateInterfaceSetSignature(interfaceIds)));
        }
        catch (Exception exception) when (exception is NetworkInformationException
            or PlatformNotSupportedException
            or InvalidOperationException
            or OverflowException)
        {
            return ProbeResult<NetworkByteCounters>.Unavailable(
                $"Network counters could not be read ({exception.GetType().Name}).");
        }
    }

    private static ProbeResult<T> ReadLinuxFile<T>(
        string path,
        Func<IEnumerable<string>, ProbeResult<T>> parser)
        where T : struct
    {
        try
        {
            return parser(File.ReadLines(path));
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException)
        {
            return ProbeResult<T>.Unavailable(
                $"Linux telemetry file '{path}' could not be read ({exception.GetType().Name}).");
        }
    }

    private static ProbeResult<T> Unsupported<T>()
        where T : struct =>
        ProbeResult<T>.Unavailable(
            "Runtime telemetry is currently supported on Windows and Linux only.");

    private static ProbeResult<T> Win32Failure<T>(string api)
        where T : struct =>
        ProbeResult<T>.Unavailable(
            $"{api} failed with Win32 error {Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture)}.");

    private static string CreateInterfaceSetSignature(IEnumerable<string> interfaceIds) =>
        string.Join(
            '\n',
            interfaceIds.Order(StringComparer.Ordinal));

    private static class WindowsNativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct FileTime
        {
            public uint LowDateTime;
            public uint HighDateTime;

            public readonly ulong ToUInt64() =>
                ((ulong)HighDateTime << 32) | LowDateTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MemoryStatusEx
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhysical;
            public ulong AvailablePhysical;
            public ulong TotalPageFile;
            public ulong AvailablePageFile;
            public ulong TotalVirtual;
            public ulong AvailableVirtual;
            public ulong AvailableExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PerformanceInformation
        {
            public uint Size;
            public UIntPtr CommitTotal;
            public UIntPtr CommitLimit;
            public UIntPtr CommitPeak;
            public UIntPtr PhysicalTotal;
            public UIntPtr PhysicalAvailable;
            public UIntPtr SystemCache;
            public UIntPtr KernelTotal;
            public UIntPtr KernelPaged;
            public UIntPtr KernelNonPaged;
            public UIntPtr PageSize;
            public uint HandleCount;
            public uint ProcessCount;
            public uint ThreadCount;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetSystemTimes(
            out FileTime idleTime,
            out FileTime kernelTime,
            out FileTime userTime);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetPerformanceInfo(
            ref PerformanceInformation performanceInformation,
            uint size);
    }
}

internal static class LinuxProcTelemetryParser
{
    private const ulong BytesPerKibibyte = 1_024;

    public static ProbeResult<CpuTimeCounters> ParseCpuTimeCounters(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var aggregateLine = lines.FirstOrDefault(static line =>
            line.StartsWith("cpu ", StringComparison.Ordinal) ||
            line.StartsWith("cpu\t", StringComparison.Ordinal));
        if (aggregateLine is null)
        {
            return ProbeResult<CpuTimeCounters>.Unavailable(
                "/proc/stat did not contain an aggregate CPU row.");
        }

        var fields = aggregateLine.Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (fields.Length < 5)
        {
            return ProbeResult<CpuTimeCounters>.Unavailable(
                "/proc/stat aggregate CPU row did not contain enough counters.");
        }

        Span<ulong> counters = stackalloc ulong[Math.Min(fields.Length - 1, 8)];
        for (var index = 0; index < counters.Length; index++)
        {
            if (!ulong.TryParse(
                fields[index + 1],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out counters[index]))
            {
                return ProbeResult<CpuTimeCounters>.Unavailable(
                    "/proc/stat contained a malformed aggregate CPU counter.");
            }
        }

        try
        {
            ulong total = 0;
            foreach (var counter in counters)
            {
                total = checked(total + counter);
            }

            var idle = counters.Length > 4
                ? checked(counters[3] + counters[4])
                : counters[3];
            if (total == 0 || idle > total)
            {
                return ProbeResult<CpuTimeCounters>.Unavailable(
                    "/proc/stat returned inconsistent aggregate CPU counters.");
            }

            return ProbeResult<CpuTimeCounters>.Success(new CpuTimeCounters(total, idle));
        }
        catch (OverflowException)
        {
            return ProbeResult<CpuTimeCounters>.Unavailable(
                "/proc/stat CPU counters overflowed during aggregation.");
        }
    }

    public static ProbeResult<MemoryCounters> ParseMemoryCounters(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        ulong? totalKibibytes = null;
        ulong? availableKibibytes = null;
        ulong? committedKibibytes = null;
        ulong? commitLimitKibibytes = null;
        ulong? cachedKibibytes = null;
        foreach (var line in lines)
        {
            if (TryParseMemoryValue(line, "MemTotal:", out var total))
            {
                totalKibibytes = total;
            }
            else if (TryParseMemoryValue(line, "MemAvailable:", out var available))
            {
                availableKibibytes = available;
            }
            else if (TryParseMemoryValue(line, "Committed_AS:", out var committed))
            {
                committedKibibytes = committed;
            }
            else if (TryParseMemoryValue(line, "CommitLimit:", out var commitLimit))
            {
                commitLimitKibibytes = commitLimit;
            }
            else if (TryParseMemoryValue(line, "Cached:", out var cached))
            {
                cachedKibibytes = cached;
            }
        }

        if (!totalKibibytes.HasValue || !availableKibibytes.HasValue)
        {
            return ProbeResult<MemoryCounters>.Unavailable(
                "/proc/meminfo did not contain MemTotal and MemAvailable values.");
        }

        try
        {
            var totalBytes = checked(totalKibibytes.Value * BytesPerKibibyte);
            var availableBytes = checked(availableKibibytes.Value * BytesPerKibibyte);
            if (totalBytes == 0 || availableBytes > totalBytes)
            {
                return ProbeResult<MemoryCounters>.Unavailable(
                    "/proc/meminfo returned inconsistent physical-memory counters.");
            }

            var committedBytes = committedKibibytes.HasValue
                ? checked(committedKibibytes.Value * BytesPerKibibyte)
                : (ulong?)null;
            var commitLimitBytes = commitLimitKibibytes.HasValue
                ? checked(commitLimitKibibytes.Value * BytesPerKibibyte)
                : (ulong?)null;
            var cachedBytes = cachedKibibytes.HasValue
                ? checked(cachedKibibytes.Value * BytesPerKibibyte)
                : (ulong?)null;
            if (committedBytes.HasValue && commitLimitBytes.HasValue &&
                (commitLimitBytes.Value == 0 || committedBytes.Value > commitLimitBytes.Value))
            {
                committedBytes = null;
                commitLimitBytes = null;
            }

            return ProbeResult<MemoryCounters>.Success(new MemoryCounters(
                totalBytes,
                availableBytes,
                committedBytes,
                commitLimitBytes,
                cachedBytes));
        }
        catch (OverflowException)
        {
            return ProbeResult<MemoryCounters>.Unavailable(
                "/proc/meminfo values overflowed during byte conversion.");
        }
    }

    public static ProbeResult<NetworkByteCounters> ParseNetworkByteCounters(
        IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        ulong received = 0;
        ulong transmitted = 0;
        var eligibleCount = 0;
        var interfaceNames = new List<string>();

        try
        {
            foreach (var line in lines)
            {
                var separator = line.IndexOf(':');
                if (separator < 0)
                {
                    continue;
                }

                var interfaceName = line[..separator].Trim();
                if (interfaceName.Length == 0 || string.Equals(interfaceName, "lo", StringComparison.Ordinal))
                {
                    continue;
                }

                var fields = line[(separator + 1)..].Split(
                    (char[]?)null,
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (fields.Length < 9 ||
                    !ulong.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var interfaceReceived) ||
                    !ulong.TryParse(fields[8], NumberStyles.None, CultureInfo.InvariantCulture, out var interfaceTransmitted))
                {
                    return ProbeResult<NetworkByteCounters>.Unavailable(
                        "/proc/net/dev contained a malformed interface row.");
                }

                received = checked(received + interfaceReceived);
                transmitted = checked(transmitted + interfaceTransmitted);
                interfaceNames.Add(interfaceName);
                eligibleCount++;
            }
        }
        catch (OverflowException)
        {
            return ProbeResult<NetworkByteCounters>.Unavailable(
                "/proc/net/dev counters overflowed during aggregation.");
        }

        return eligibleCount == 0
            ? ProbeResult<NetworkByteCounters>.Unavailable(
                "/proc/net/dev did not contain a non-loopback interface.")
            : ProbeResult<NetworkByteCounters>.Success(
                new NetworkByteCounters(
                    received,
                    transmitted,
                    string.Join('\n', interfaceNames.Order(StringComparer.Ordinal))));
    }

    private static bool TryParseMemoryValue(string line, string key, out ulong value)
    {
        value = 0;
        if (!line.StartsWith(key, StringComparison.Ordinal))
        {
            return false;
        }

        var fields = line[key.Length..].Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return fields.Length >= 1 &&
            ulong.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}

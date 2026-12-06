// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Separates Windows kernel uptime from the current user's logon duration. Fast Startup can
/// preserve the kernel across an apparent shutdown, so neither duration is called "time since
/// the power button was pressed". Every source is read-only and may be unavailable.
/// </summary>
public sealed record SystemUptimeSnapshot(
    long KernelUptimeMinutes,
    long? SignInUptimeMinutes,
    bool? FastStartupEnabled);

public static class SystemUptimeProbe
{
    private const uint CurrentSession = uint.MaxValue;
    private const int WtsSessionInfoEx = 25;
    private static readonly Lazy<DateTimeOffset?> SessionLogonAt = new(ReadSessionLogonAt);
    private static readonly Lazy<bool?> FastStartupSetting = new(ReadFastStartupSetting);

    public static SystemUptimeSnapshot Capture() => Compose(
        TimeSpan.FromMilliseconds(Math.Max(0L, Environment.TickCount64)),
        SessionLogonAt.Value,
        FastStartupSetting.Value,
        DateTimeOffset.Now);

    internal static SystemUptimeSnapshot Compose(
        TimeSpan kernelUptime,
        DateTimeOffset? signInAt,
        bool? fastStartupEnabled,
        DateTimeOffset now)
    {
        var kernelMinutes = Math.Max(0L, (long)Math.Floor(kernelUptime.TotalMinutes));
        var signInMinutes = signInAt is { } valid && valid <= now
            ? Math.Max(0L, (long)Math.Floor((now - valid).TotalMinutes))
            : (long?)null;
        return new SystemUptimeSnapshot(kernelMinutes, signInMinutes, fastStartupEnabled);
    }

    public static string FormatDuration(long totalMinutes, bool english)
    {
        totalMinutes = Math.Max(0L, totalMinutes);
        var days = totalMinutes / (24L * 60L);
        var hours = totalMinutes / 60L % 24L;
        var minutes = totalMinutes % 60L;
        return english
            ? days > 0
                ? $"{days}d {hours:00}h {minutes:00}m"
                : $"{hours:00}h {minutes:00}m"
            : days > 0
                ? $"{days}天 {hours:00}小时 {minutes:00}分钟"
                : $"{hours:00}小时 {minutes:00}分钟";
    }

    private static DateTimeOffset? ReadSessionLogonAt()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        nint buffer = nint.Zero;
        try
        {
            if (!WTSQuerySessionInformationW(nint.Zero, CurrentSession, WtsSessionInfoEx, out buffer, out var byteCount) ||
                buffer == nint.Zero)
            {
                return null;
            }

            // WTSSessionInfoEx returns a level discriminator followed by the aligned
            // WTSINFOEX_LEVEL1_W structure. WTSLogonTime (class 18) is not supported on
            // every Windows build, so read the documented Level1.LogonTime field instead.
            var level = Marshal.ReadInt32(buffer);
            var logonOffset = Marshal.OffsetOf<WtsInfoExPrefix>(nameof(WtsInfoExPrefix.Data)).ToInt32() +
                              Marshal.OffsetOf<WtsInfoExLevel1Prefix>(nameof(WtsInfoExLevel1Prefix.LogonTime)).ToInt32();
            if (level != 1 || byteCount < logonOffset + sizeof(long))
            {
                return null;
            }

            var fileTime = Marshal.ReadInt64(buffer, logonOffset);
            return fileTime > 0 ? DateTimeOffset.FromFileTime(fileTime) : null;
        }
        catch (Exception exception) when (exception is DllNotFoundException
            or EntryPointNotFoundException
            or ArgumentOutOfRangeException)
        {
            return null;
        }
        finally
        {
            if (buffer != nint.Zero)
            {
                WTSFreeMemory(buffer);
            }
        }
    }

    private static bool? ReadFastStartupSetting()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            var value = Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power",
                "HiberbootEnabled",
                null);
            return value is int number ? number != 0 : null;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException)
        {
            return null;
        }
    }

    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
    private static extern bool WTSQuerySessionInformationW(
        nint server,
        uint sessionId,
        int informationClass,
        out nint buffer,
        out uint byteCount);

    [DllImport("wtsapi32.dll", EntryPoint = "WTSFreeMemory")]
    private static extern void WTSFreeMemory(nint buffer);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WtsInfoExPrefix
    {
        public int Level;
        public WtsInfoExLevel1Prefix Data;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WtsInfoExLevel1Prefix
    {
        public uint SessionId;
        public int SessionState;
        public int SessionFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 33)] public string WinStationName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 21)] public string UserName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 18)] public string DomainName;
        public long LogonTime;
    }
}

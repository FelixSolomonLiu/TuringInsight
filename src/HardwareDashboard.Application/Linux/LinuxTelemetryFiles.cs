// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;

namespace HardwareDashboard.Application.Linux;

/// <summary>
/// Safe read-only helpers for Linux /proc and /sys files. Every method returns null/empty
/// on missing files, permission errors (EACCES), or transient sysfs read failures.
/// </summary>
public static class LinuxTelemetryFiles
{
    public static string? ReadTrimmed(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var value = File.ReadAllText(path).Trim();
            return value.Length == 0 ? null : value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    public static string[] ReadAllLinesSafe(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllLines(path) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return [];
        }
    }

    public static long? ReadInt64(string path)
    {
        var text = ReadTrimmed(path);
        return text is not null && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    public static ulong? ReadUInt64(string path)
    {
        var text = ReadTrimmed(path);
        return text is not null && ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    public static string[] EnumerateDirectoriesSafe(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return [];
            }

            var items = Directory.GetDirectories(path);
            Array.Sort(items, StringComparer.Ordinal);
            return items;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return [];
        }
    }

    public static string[] EnumerateFilesSafe(string path, string searchPattern = "*")
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return [];
            }

            var items = Directory.GetFiles(path, searchPattern);
            Array.Sort(items, StringComparer.Ordinal);
            return items;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return [];
        }
    }
}

public enum LinuxDisplayServer
{
    Unknown = 0,
    X11 = 1,
    Wayland = 2,
    Headless = 3,
}

public sealed record LinuxWindowingInfo(
    LinuxDisplayServer DisplayServer,
    string SessionType,
    string DesktopName)
{
    public bool IsWayland => DisplayServer == LinuxDisplayServer.Wayland;
    public bool IsX11 => DisplayServer == LinuxDisplayServer.X11;
    public bool SupportsGlobalEdgePlacement => IsX11;

    public static LinuxWindowingInfo Detect() => DetectFromEnvironment(
        Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
        Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"),
        Environment.GetEnvironmentVariable("DISPLAY"),
        Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"));

    public static LinuxWindowingInfo DetectFromEnvironment(
        string? xdgSessionType,
        string? waylandDisplay,
        string? x11Display,
        string? currentDesktop)
    {
        var session = (xdgSessionType ?? string.Empty).Trim().ToLowerInvariant();
        var desktop = string.IsNullOrWhiteSpace(currentDesktop) ? "Unknown" : currentDesktop.Trim();

        if (session == "wayland" || !string.IsNullOrWhiteSpace(waylandDisplay))
        {
            return new LinuxWindowingInfo(LinuxDisplayServer.Wayland, "wayland", desktop);
        }

        if (session == "x11" || !string.IsNullOrWhiteSpace(x11Display))
        {
            return new LinuxWindowingInfo(LinuxDisplayServer.X11, "x11", desktop);
        }

        return new LinuxWindowingInfo(
            LinuxDisplayServer.Headless,
            string.IsNullOrEmpty(session) ? "tty" : session,
            desktop);
    }
}

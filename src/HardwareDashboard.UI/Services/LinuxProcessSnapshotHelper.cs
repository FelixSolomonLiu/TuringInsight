// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Read-only Linux /proc process snapshot, icon lookup, and freedesktop file-manager /
/// system-monitor helpers. Root-injectable for unit testing on Windows and Linux.
/// </summary>
public static class LinuxProcessSnapshotHelper
{
    private const long DefaultClkTck = 100L;
    private static readonly long ClkTck = ReadClockTicksPerSecond();
    private static readonly object IconIndexLock = new();
    private static Dictionary<string, string>? _desktopIconByExec;

    public static IReadOnlyList<RawProcessMemorySample> EnumerateMemorySamples(string procRoot = "/proc")
    {
        var pageSize = (ulong)Math.Max(4096, Environment.SystemPageSize);
        var list = new List<RawProcessMemorySample>(192);
        if (!Directory.Exists(procRoot))
        {
            return list;
        }

        string[] dirs;
        try
        {
            dirs = Directory.GetDirectories(procRoot);
        }
        catch
        {
            return list;
        }

        foreach (var dir in dirs)
        {
            var pidText = Path.GetFileName(dir);
            if (!int.TryParse(pidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
            {
                continue;
            }

            var statm = ReadTrimmedSafe(Path.Combine(dir, "statm"));
            if (statm is null) continue;
            var parts = statm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            if (!ulong.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var residentPages) ||
                !ulong.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sharedPages))
            {
                continue;
            }

            var rssBytes = residentPages * pageSize;
            var privatePages = residentPages > sharedPages ? residentPages - sharedPages : 0UL;
            var privateBytes = privatePages * pageSize;
            if (rssBytes == 0) continue;

            var name = ReadProcessName(dir);
            if (name.Length == 0) continue;

            list.Add(new RawProcessMemorySample(pid, name, rssBytes, privateBytes > 0 ? privateBytes : rssBytes));
        }

        return list;
    }

    public static Dictionary<int, (ulong TotalTicks, string Name)> EnumerateCpuTimes(string procRoot = "/proc")
    {
        var map = new Dictionary<int, (ulong, string)>(256);
        if (!Directory.Exists(procRoot))
        {
            return map;
        }

        string[] dirs;
        try
        {
            dirs = Directory.GetDirectories(procRoot);
        }
        catch
        {
            return map;
        }

        foreach (var dir in dirs)
        {
            var pidText = Path.GetFileName(dir);
            if (!int.TryParse(pidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
            {
                continue;
            }

            var stat = ReadTrimmedSafe(Path.Combine(dir, "stat"));
            if (stat is null || !TryParseProcStat(stat, out var comm, out var totalTicks))
            {
                continue;
            }

            if (comm.Length > 0)
            {
                map[pid] = (totalTicks, comm);
            }
        }

        return map;
    }

    /// <summary>
    /// Parses a single Linux /proc/[pid]/stat line safely even when comm contains spaces or parentheses.
    /// Returns total CPU ticks (utime + stime) in CLK_TCK units.
    /// </summary>
    public static bool TryParseProcStat(string statLine, out string comm, out ulong totalCpuTicks)
    {
        comm = string.Empty;
        totalCpuTicks = 0;
        var openParen = statLine.IndexOf('(');
        var closeParen = statLine.LastIndexOf(')');
        if (openParen < 0 || closeParen <= openParen + 1 || closeParen + 2 >= statLine.Length)
        {
            return false;
        }

        comm = statLine[(openParen + 1)..closeParen].Trim();
        var rest = statLine[(closeParen + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // After ')': index 0=state(field 3), 11=utime(field 14), 12=stime(field 15).
        if (rest.Length <= 12)
        {
            return false;
        }

        if (!ulong.TryParse(rest[11], NumberStyles.Integer, CultureInfo.InvariantCulture, out var utime) ||
            !ulong.TryParse(rest[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out var stime))
        {
            return false;
        }

        totalCpuTicks = unchecked(utime + stime);
        return true;
    }

    public static long ClockTicksPerSecond => ClkTck;

    public static string? TryGetExecutablePath(int pid, string procRoot = "/proc")
    {
        try
        {
            var exeLink = Path.Combine(procRoot, pid.ToString(CultureInfo.InvariantCulture), "exe");
            var target = File.ResolveLinkTarget(exeLink, returnFinalTarget: true);
            return target?.FullName;
        }
        catch
        {
            return null;
        }
    }

    public static bool OpenFolderSelectingFile(string? executablePath)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        // Ignore Windows drive-letter paths passed on Linux so Path.GetFullPath
        // never resolves them against the current working directory.
        if (executablePath.Length >= 3 && char.IsAsciiLetter(executablePath[0]) &&
            executablePath[1] == ':' && (executablePath[2] == '\\' || executablePath[2] == '/'))
        {
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(executablePath);
            if (File.Exists(fullPath))
            {
                var uri = new Uri(fullPath).AbsoluteUri;
                var start = new ProcessStartInfo("gdbus") { UseShellExecute = false, CreateNoWindow = true };
                start.ArgumentList.Add("call");
                start.ArgumentList.Add("--session");
                start.ArgumentList.Add("--dest");
                start.ArgumentList.Add("org.freedesktop.FileManager1");
                start.ArgumentList.Add("--object-path");
                start.ArgumentList.Add("/org/freedesktop/FileManager1");
                start.ArgumentList.Add("--method");
                start.ArgumentList.Add("org.freedesktop.FileManager1.ShowItems");
                start.ArgumentList.Add($"['{uri}']");
                start.ArgumentList.Add(string.Empty);
                using var proc = Process.Start(start);
                if (proc is not null && proc.WaitForExit(1_500) && proc.ExitCode == 0)
                {
                    return true;
                }
            }

            var dir = Directory.Exists(fullPath) ? fullPath : Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                var fallback = new ProcessStartInfo("xdg-open") { UseShellExecute = false, CreateNoWindow = true };
                fallback.ArgumentList.Add(dir);
                Process.Start(fallback);
                return true;
            }
        }
        catch
        {
            // Keep UI responsive when no file manager is available.
        }

        return false;
    }

    public static void OpenSystemMonitor()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        foreach (var candidate in new[] { "gnome-system-monitor", "plasma-systemmonitor", "xfce4-taskmanager", "mate-system-monitor", "lxtask" })
        {
            try
            {
                var proc = Process.Start(new ProcessStartInfo(candidate) { UseShellExecute = false });
                if (proc is not null)
                {
                    return;
                }
            }
            catch
            {
                // Try the next installed desktop system monitor.
            }
        }
    }

    public static string? TryResolveIconFilePath(string? executablePath)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        var exeName = Path.GetFileName(executablePath).ToLowerInvariant();
        if (exeName.Length == 0)
        {
            return null;
        }

        string? iconName;
        lock (IconIndexLock)
        {
            _desktopIconByExec ??= BuildDesktopIconIndex();
            _desktopIconByExec.TryGetValue(exeName, out iconName);
        }

        iconName ??= exeName;
        if (Path.IsPathRooted(iconName) && File.Exists(iconName) && iconName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            return iconName;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var searchDirs = new[]
        {
            Path.Combine(home, ".local/share/icons/hicolor/48x48/apps"),
            Path.Combine(home, ".local/share/icons/hicolor/32x32/apps"),
            "/usr/share/icons/hicolor/48x48/apps",
            "/usr/share/icons/hicolor/32x32/apps",
            "/usr/share/icons/hicolor/64x64/apps",
            "/usr/share/icons/hicolor/128x128/apps",
            "/usr/share/pixmaps",
        };

        foreach (var dir in searchDirs)
        {
            var candidate = Path.Combine(dir, $"{iconName}.png");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static Dictionary<string, string> BuildDesktopIconIndex()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new[]
        {
            Path.Combine(home, ".local/share/applications"),
            "/usr/share/applications",
            "/var/lib/flatpak/exports/share/applications",
        };

        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            string[] files;
            try { files = Directory.GetFiles(dir, "*.desktop"); }
            catch { continue; }

            foreach (var file in files)
            {
                string? exec = null;
                string? icon = null;
                try
                {
                    foreach (var line in File.ReadLines(file))
                    {
                        if (exec is null && line.StartsWith("Exec=", StringComparison.Ordinal))
                        {
                            var raw = line["Exec=".Length..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                            if (!string.IsNullOrWhiteSpace(raw))
                            {
                                exec = Path.GetFileName(raw.Trim('"'));
                            }
                        }
                        else if (icon is null && line.StartsWith("Icon=", StringComparison.Ordinal))
                        {
                            icon = line["Icon=".Length..].Trim();
                        }

                        if (exec is not null && icon is not null) break;
                    }
                }
                catch
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(exec) && !string.IsNullOrWhiteSpace(icon))
                {
                    map.TryAdd(exec, icon);
                }
            }
        }

        return map;
    }

    private static string ReadProcessName(string procPidDir)
    {
        var comm = ReadTrimmedSafe(Path.Combine(procPidDir, "comm"));
        if (!string.IsNullOrWhiteSpace(comm))
        {
            return comm;
        }

        var stat = ReadTrimmedSafe(Path.Combine(procPidDir, "stat"));
        return stat is not null && TryParseProcStat(stat, out var parsed, out _) ? parsed : string.Empty;
    }

    private static string? ReadTrimmedSafe(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path).Trim();
            return text.Length > 0 ? text : null;
        }
        catch
        {
            return null;
        }
    }

    private static long ReadClockTicksPerSecond()
    {
        if (!OperatingSystem.IsLinux())
        {
            return DefaultClkTck;
        }

        try
        {
            // _SC_CLK_TCK = 2 on Linux glibc/musl.
            var value = sysconf(2);
            return value > 0 ? value : DefaultClkTck;
        }
        catch
        {
            return DefaultClkTck;
        }
    }

    [DllImport("libc", EntryPoint = "sysconf")]
    private static extern long sysconf(int name);
}

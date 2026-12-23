// SPDX-License-Identifier: GPL-3.0-or-later

using System.Management;
using System.Text.Json;

namespace HardwareDashboard.Application.FanControl;

/// <summary>
/// Exports a sanitized hardware compatibility report (read-only metadata + backend diagnostics
/// + detected WMI/hwmon interface presence) so unsupported PCs can be diagnosed and adapted quickly.
/// </summary>
public static class FanCompatibilityReportService
{
    public sealed record CompatibilityReport(
        DateTimeOffset GeneratedAtUtc,
        MachineFingerprint Machine,
        string[] BackendDiagnostics,
        string[] DetectedVendorInterfaces,
        FanChannel[] Channels);

    public static CompatibilityReport Build(FanChannel[] channels, string[]? backendDiagnostics = null)
    {
        var machine = MachineFingerprintProvider.Read();
        var interfaces = ProbeVendorInterfacesReadOnly();
        return new CompatibilityReport(
            DateTimeOffset.UtcNow,
            machine,
            backendDiagnostics ?? [],
            interfaces,
            channels);
    }

    public static string ExportToFile(FanChannel[] channels, string[]? backendDiagnostics = null, string? directory = null)
    {
        var report = Build(channels, backendDiagnostics);
        var targetDir = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "TuringInsight",
            "Diagnostics");
        Directory.CreateDirectory(targetDir);
        var fileName = $"turing-insight-fan-compat-{report.Machine.ShortFingerprint}-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        var fullPath = Path.Combine(targetDir, fileName);
        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(fullPath, json);
        return fullPath;
    }

    private static string[] ProbeVendorInterfacesReadOnly()
    {
        var found = new List<string>();
        if (OperatingSystem.IsLinux())
        {
            const string hwmonDir = "/sys/class/hwmon";
            if (Directory.Exists(hwmonDir))
            {
                foreach (var dir in Directory.EnumerateDirectories(hwmonDir))
                {
                    var nameFile = Path.Combine(dir, "name");
                    if (File.Exists(nameFile))
                    {
                        try { found.Add("hwmon:" + File.ReadAllText(nameFile).Trim()); } catch { }
                    }
                }
            }
            if (File.Exists("/sys/firmware/acpi/platform_profile"))
                found.Add("acpi:platform_profile");
            return found.ToArray();
        }

        if (!OperatingSystem.IsWindows()) return [];

        (string Scope, string ClassName)[] candidates =
        [
            (@"root\WMI", "LENOVO_GAMEZONE_DATA"),
            (@"root\WMI", "LENOVO_FAN_METHOD"),
            (@"root\WMI", "AsusAtkWmi_WMNB"),
            (@"root\WMI", "AWCCWmiMethodFunction"),
            (@"root\WMI", "hpqBIntM"),
            (@"root\DCIM\SYSMAN", "DCIM_ThermalInformation"),
        ];

        foreach (var (scope, cls) in candidates)
        {
            try
            {
                using var searcher = new ManagementObjectSearcher(scope, $"SELECT * FROM meta_class WHERE __CLASS = '{cls}'");
                using var results = searcher.Get();
                if (results.Count > 0) found.Add($"{scope}:{cls}");
            }
            catch
            {
                // Ignore inaccessible or missing namespaces cleanly.
            }
        }
        return found.ToArray();
    }
}

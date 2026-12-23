// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Linux;

/// <summary>
/// Read-only Linux sysfs hwmon + thermal_zone + RAPL telemetry provider.
/// Supports root-path injection so parsers and sensor selection are 100% unit-testable
/// on both Windows and Linux without mocking hardware.
/// </summary>
public sealed class LinuxHwmonTelemetryProvider : IHardwareProvider
{
    public const string ProviderId = "linux-hwmon";

    private readonly string _sysRoot;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private readonly Dictionary<string, (ulong EnergyUj, long TimestampTicks)> _raplPrevious = new(StringComparer.Ordinal);
    private long _sequence = -1;

    private static readonly HashSet<string> CpuDriverNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "coretemp", "k10temp", "zenpower", "cpu_thermal", "acpitz_cpu", "soc_thermal",
    };

    private static readonly HashSet<string> StorageDriverNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "nvme", "drivetemp",
    };

    private static readonly HashSet<string> GpuDriverNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "amdgpu", "radeon", "nouveau", "i915", "xe",
    };

    public LinuxHwmonTelemetryProvider(string sysRoot = "/sys", TimeProvider? timeProvider = null)
    {
        _sysRoot = string.IsNullOrWhiteSpace(sysRoot) ? "/sys" : sysRoot;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => ProviderId;

    public string DisplayName => "Linux hwmon / RAPL direct sensors";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capturedAt = _timeProvider.GetUtcNow();
        var sequence = Interlocked.Increment(ref _sequence);

        if (!OperatingSystem.IsLinux() && string.Equals(_sysRoot, "/sys", StringComparison.Ordinal))
        {
            return ValueTask.FromResult(UnavailableSnapshot(sequence, capturedAt, "Linux hwmon telemetry requires Linux."));
        }

        return ValueTask.FromResult(CaptureFromSysRoot(sequence, capturedAt, Stopwatch.GetTimestamp()));
    }

    public HardwareSnapshot CaptureFromSysRoot(long sequence, DateTimeOffset capturedAt, long stopwatchTicks)
    {
        var hwmonTemps = new List<(string Driver, string ChipName, string Label, double Celsius)>();
        var hwmonFans = new List<(string Driver, string ChipName, string Label, double Rpm)>();
        var hwmonPowers = new List<(string Driver, string ChipName, string Label, double Watts)>();

        var hwmonBase = Path.Combine(_sysRoot, "class", "hwmon");
        foreach (var dir in LinuxTelemetryFiles.EnumerateDirectoriesSafe(hwmonBase))
        {
            var driver = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(dir, "name")) ?? Path.GetFileName(dir);
            var chipName = Path.GetFileName(dir);

            foreach (var tempInput in LinuxTelemetryFiles.EnumerateFilesSafe(dir, "temp*_input"))
            {
                var stem = Path.GetFileName(tempInput)[..^"_input".Length];
                var raw = LinuxTelemetryFiles.ReadInt64(tempInput);
                if (raw is null) continue;
                var celsius = raw.Value / 1_000d;
                if (!double.IsFinite(celsius) || celsius is < -40d or > 150d) continue;
                var label = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(dir, $"{stem}_label")) ?? stem;
                hwmonTemps.Add((driver, chipName, label, celsius));
            }

            foreach (var fanInput in LinuxTelemetryFiles.EnumerateFilesSafe(dir, "fan*_input"))
            {
                var stem = Path.GetFileName(fanInput)[..^"_input".Length];
                var rpm = LinuxTelemetryFiles.ReadInt64(fanInput);
                if (rpm is null || rpm.Value < 0 || rpm.Value > 25_000) continue;
                var label = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(dir, $"{stem}_label")) ?? stem;
                hwmonFans.Add((driver, chipName, label, rpm.Value));
            }

            foreach (var powerFile in LinuxTelemetryFiles.EnumerateFilesSafe(dir, "power*_average"))
            {
                var stem = Path.GetFileName(powerFile)[..^"_average".Length];
                var microWatts = LinuxTelemetryFiles.ReadInt64(powerFile);
                if (microWatts is null || microWatts.Value < 0) continue;
                var label = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(dir, $"{stem}_label")) ?? stem;
                hwmonPowers.Add((driver, chipName, label, microWatts.Value / 1_000_000d));
            }

            // Fallback to power*_input when power*_average is absent for the same channel.
            foreach (var powerFile in LinuxTelemetryFiles.EnumerateFilesSafe(dir, "power*_input"))
            {
                var stem = Path.GetFileName(powerFile)[..^"_input".Length];
                if (File.Exists(Path.Combine(dir, $"{stem}_average"))) continue;
                var microWatts = LinuxTelemetryFiles.ReadInt64(powerFile);
                if (microWatts is null || microWatts.Value < 0) continue;
                var label = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(dir, $"{stem}_label")) ?? stem;
                hwmonPowers.Add((driver, chipName, label, microWatts.Value / 1_000_000d));
            }
        }

        // Fallback thermal_zone* when no hwmon CPU temperature is exposed (common on SBCs/VMs).
        var fallbackThermalZones = new List<(string Name, double Celsius)>();
        var thermalBase = Path.Combine(_sysRoot, "class", "thermal");
        foreach (var zoneDir in LinuxTelemetryFiles.EnumerateDirectoriesSafe(thermalBase))
        {
            if (!Path.GetFileName(zoneDir).StartsWith("thermal_zone", StringComparison.Ordinal)) continue;
            var raw = LinuxTelemetryFiles.ReadInt64(Path.Combine(zoneDir, "temp"));
            if (raw is null) continue;
            var celsius = raw.Value / 1_000d;
            if (!double.IsFinite(celsius) || celsius is < -40d or > 150d) continue;
            var type = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(zoneDir, "type")) ?? Path.GetFileName(zoneDir);
            fallbackThermalZones.Add((type, celsius));
        }

        var raplWatts = ReadRaplPackagePowerWatts(stopwatchTicks);

        var cpuPackageTemp = SelectCpuPackageTemperature(hwmonTemps, fallbackThermalZones);
        var storageMaxTemp = hwmonTemps
            .Where(t => StorageDriverNames.Contains(t.Driver))
            .Select(static t => (double?)t.Celsius)
            .DefaultIfEmpty(null)
            .Max();
        var cpuPackagePower = raplWatts
            ?? hwmonPowers
                .Where(p => CpuDriverNames.Contains(p.Driver) ||
                            p.Label.Contains("pkg", StringComparison.OrdinalIgnoreCase) ||
                            p.Label.Contains("package", StringComparison.OrdinalIgnoreCase) ||
                            p.Label.Contains("cpu", StringComparison.OrdinalIgnoreCase))
                .Select(static p => (double?)p.Watts)
                .FirstOrDefault();

        var nonGpuFans = hwmonFans.Where(f => !GpuDriverNames.Contains(f.Driver)).ToArray();
        var cpuFan = nonGpuFans
            .Where(f => f.Label.Contains("cpu", StringComparison.OrdinalIgnoreCase))
            .Select(static f => (double?)f.Rpm)
            .DefaultIfEmpty(null)
            .Max();
        var chassisFan = nonGpuFans
            .Where(f => !f.Label.Contains("cpu", StringComparison.OrdinalIgnoreCase))
            .Select(static f => (double?)f.Rpm)
            .DefaultIfEmpty(null)
            .Max() ?? nonGpuFans.Select(static f => (double?)f.Rpm).DefaultIfEmpty(null).Max();

        var devices = new List<HardwareDevice>
        {
            new(RuntimeLibreHardwareMonitorProvider.CpuDeviceId, ProviderId, "Linux CPU sensors (hwmon/RAPL)", HardwareDeviceKind.Cpu,
                HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Temperature | HardwareCapability.Power | HardwareCapability.FanSpeed),
            new(RuntimeLibreHardwareMonitorProvider.StorageDeviceId, ProviderId, "Linux Storage sensors (nvme/drivetemp)", HardwareDeviceKind.Storage,
                HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Temperature),
            new(RuntimeLibreHardwareMonitorProvider.CoolingDeviceId, ProviderId, "Linux Cooling fans (hwmon)", HardwareDeviceKind.CoolingDevice,
                HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.FanSpeed),
        };

        var sensors = new List<SensorDescriptor>
        {
            new(RuntimeLibreHardwareMonitorProvider.CpuTemperatureSensorId, RuntimeLibreHardwareMonitorProvider.CpuDeviceId, "CPU Package Temperature", SensorKind.Temperature, SensorUnit.Celsius, -20, 125),
            new(RuntimeLibreHardwareMonitorProvider.CpuPowerSensorId, RuntimeLibreHardwareMonitorProvider.CpuDeviceId, "CPU Package Power", SensorKind.Power, SensorUnit.Watt, 0, 2_000),
            new(RuntimeLibreHardwareMonitorProvider.CpuFanSensorId, RuntimeLibreHardwareMonitorProvider.CpuDeviceId, "CPU Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 25_000),
            new(RuntimeLibreHardwareMonitorProvider.StorageTemperatureSensorId, RuntimeLibreHardwareMonitorProvider.StorageDeviceId, "Storage Maximum Temperature", SensorKind.Temperature, SensorUnit.Celsius, -20, 100),
            new(RuntimeLibreHardwareMonitorProvider.ChassisFanSensorId, RuntimeLibreHardwareMonitorProvider.CoolingDeviceId, "Fastest Non-GPU Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 25_000),
        };

        var readings = new List<SensorReading>
        {
            BuildReading(RuntimeLibreHardwareMonitorProvider.CpuTemperatureSensorId, cpuPackageTemp, capturedAt,
                cpuPackageTemp is not null ? "hwmon/thermal_zone read-only" : "No CPU hwmon or thermal_zone sensor exposed."),
            BuildReading(RuntimeLibreHardwareMonitorProvider.CpuPowerSensorId, cpuPackagePower, capturedAt,
                cpuPackagePower is not null ? "RAPL/hwmon read-only" : "RAPL energy_uj unavailable or requires udev read permission."),
            BuildReading(RuntimeLibreHardwareMonitorProvider.CpuFanSensorId, cpuFan, capturedAt,
                cpuFan is not null ? "hwmon fan read-only" : "No labeled CPU fan exposed by hwmon."),
            BuildReading(RuntimeLibreHardwareMonitorProvider.StorageTemperatureSensorId, storageMaxTemp, capturedAt,
                storageMaxTemp is not null ? "nvme/drivetemp hwmon read-only" : "Load nvme/drivetemp kernel module for drive temperatures."),
            BuildReading(RuntimeLibreHardwareMonitorProvider.ChassisFanSensorId, chassisFan, capturedAt,
                chassisFan is not null ? "hwmon fan read-only" : "No motherboard/chassis fan exposed by hwmon."),
        };

        // Export individual hwmon temperatures & fans for LiveThermalZones / ThermalFanChannels.
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var temp in hwmonTemps)
        {
            if (GpuDriverNames.Contains(temp.Driver)) continue;
            var deviceId = StorageDriverNames.Contains(temp.Driver)
                ? RuntimeLibreHardwareMonitorProvider.StorageDeviceId
                : RuntimeLibreHardwareMonitorProvider.CpuDeviceId;
            var sensorId = MakeUniqueId(usedIds, $"{ProviderId}/{temp.ChipName}/{temp.Driver}/temperature/{SanitizeSlug(temp.Label)}");
            sensors.Add(new SensorDescriptor(sensorId, deviceId, $"{temp.Driver} {temp.Label}", SensorKind.Temperature, SensorUnit.Celsius, -20, 125));
            readings.Add(BuildReading(sensorId, temp.Celsius, capturedAt, $"sysfs hwmon ({temp.Driver})"));
        }

        foreach (var fan in nonGpuFans)
        {
            var sensorId = MakeUniqueId(usedIds, $"{ProviderId}/{fan.ChipName}/{fan.Driver}/fan/{SanitizeSlug(fan.Label)}");
            sensors.Add(new SensorDescriptor(sensorId, RuntimeLibreHardwareMonitorProvider.CoolingDeviceId, $"{fan.Driver} {fan.Label}", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 0, 25_000));
            readings.Add(BuildReading(sensorId, fan.Rpm, capturedAt, $"sysfs hwmon ({fan.Driver})"));
        }

        var goodCount = readings.Count(static r => r.Quality == SensorQuality.Good);
        var health = goodCount >= 2 ? ProviderHealth.Healthy : goodCount > 0 ? ProviderHealth.Degraded : ProviderHealth.Unavailable;
        var diag = goodCount > 0
            ? $"Linux hwmon/RAPL read-only ({hwmonTemps.Count} temp, {nonGpuFans.Length} fan, RAPL={(raplWatts.HasValue ? "ok" : "n/a")})."
            : "No readable Linux hwmon or thermal_zone sensors detected.";

        var status = new ProviderStatus(ProviderId, DisplayName, health, diag);
        return new HardwareSnapshot(sequence, capturedAt, devices, sensors, readings, [status]);
    }

    private double? ReadRaplPackagePowerWatts(long nowTicks)
    {
        var powercapDir = Path.Combine(_sysRoot, "class", "powercap");
        if (!Directory.Exists(powercapDir))
        {
            return null;
        }

        var domains = LinuxTelemetryFiles.EnumerateDirectoriesSafe(powercapDir)
            .Where(d => Regex.IsMatch(Path.GetFileName(d), @"^(intel|amd)-rapl[:\-]\d+$", RegexOptions.CultureInvariant))
            .ToArray();
        if (domains.Length == 0)
        {
            return null;
        }

        double totalWatts = 0;
        var anyComputed = false;
        lock (_gate)
        {
            foreach (var domain in domains)
            {
                var energyPath = Path.Combine(domain, "energy_uj");
                var energy = LinuxTelemetryFiles.ReadUInt64(energyPath);
                if (energy is null) continue;

                var maxRange = LinuxTelemetryFiles.ReadUInt64(Path.Combine(domain, "max_energy_range_uj"));
                if (_raplPrevious.TryGetValue(domain, out var prev) && nowTicks > prev.TimestampTicks)
                {
                    var elapsedSec = (double)(nowTicks - prev.TimestampTicks) / Stopwatch.Frequency;
                    if (elapsedSec is >= 0.1d and <= 30d)
                    {
                        ulong deltaUj;
                        if (energy.Value >= prev.EnergyUj)
                        {
                            deltaUj = energy.Value - prev.EnergyUj;
                        }
                        else if (maxRange is > 0 && maxRange.Value >= prev.EnergyUj)
                        {
                            deltaUj = (maxRange.Value - prev.EnergyUj) + energy.Value;
                        }
                        else
                        {
                            _raplPrevious[domain] = (energy.Value, nowTicks);
                            continue;
                        }

                        var watts = deltaUj / 1_000_000d / elapsedSec;
                        if (double.IsFinite(watts) && watts is >= 0d and <= 1_500d)
                        {
                            totalWatts += watts;
                            anyComputed = true;
                        }
                    }
                }

                _raplPrevious[domain] = (energy.Value, nowTicks);
            }
        }

        return anyComputed ? totalWatts : null;
    }

    private static double? SelectCpuPackageTemperature(
        IReadOnlyList<(string Driver, string ChipName, string Label, double Celsius)> hwmonTemps,
        IReadOnlyList<(string Name, double Celsius)> fallbackThermalZones)
    {
        var cpuTemps = hwmonTemps.Where(t => CpuDriverNames.Contains(t.Driver)).ToArray();
        if (cpuTemps.Length > 0)
        {
            var package = cpuTemps.FirstOrDefault(t =>
                t.Label.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                t.Label.Equals("Tctl", StringComparison.OrdinalIgnoreCase) ||
                t.Label.Equals("Tdie", StringComparison.OrdinalIgnoreCase) ||
                t.Label.Contains("CPU", StringComparison.OrdinalIgnoreCase));
            return package.Driver is not null ? package.Celsius : cpuTemps.Max(static t => t.Celsius);
        }

        var zoneCpu = fallbackThermalZones.FirstOrDefault(z =>
            z.Name.Contains("x86_pkg_temp", StringComparison.OrdinalIgnoreCase) ||
            z.Name.Contains("cpu", StringComparison.OrdinalIgnoreCase) ||
            z.Name.Contains("acpitz", StringComparison.OrdinalIgnoreCase));
        return zoneCpu.Name is not null ? zoneCpu.Celsius : fallbackThermalZones.Select(static z => (double?)z.Celsius).FirstOrDefault();
    }

    private static SensorReading BuildReading(string sensorId, double? value, DateTimeOffset capturedAt, string diagnostic) =>
        value is { } v && double.IsFinite(v)
            ? new SensorReading(sensorId, v, SensorQuality.Good, capturedAt, diagnostic)
            : new SensorReading(sensorId, null, SensorQuality.Unavailable, capturedAt, diagnostic);

    private static string SanitizeSlug(string input)
    {
        var chars = input.Trim().ToLowerInvariant()
            .Select(static c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        return slug.Length == 0 ? "sensor" : slug;
    }

    private static string MakeUniqueId(HashSet<string> used, string candidate)
    {
        if (used.Add(candidate)) return candidate;
        for (var i = 2; i < 1_000; i++)
        {
            var next = $"{candidate}-{i.ToString(CultureInfo.InvariantCulture)}";
            if (used.Add(next)) return next;
        }
        return candidate;
    }

    private HardwareSnapshot UnavailableSnapshot(long sequence, DateTimeOffset capturedAt, string diagnostic) =>
        new(
            sequence,
            capturedAt,
            [],
            [],
            [],
            [new ProviderStatus(ProviderId, DisplayName, ProviderHealth.Unavailable, diagnostic)]);
}

// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Linux;

/// <summary>
/// Read-only Linux storage temperature & SMART health provider.
/// Reads nvme/drivetemp hwmon without privilege; optionally invokes smartctl --json
/// with a bounded interval when smartmontools is installed and readable.
/// </summary>
public sealed class LinuxStorageHealthProvider : IHardwareProvider
{
    private readonly string _sysRoot;
    private readonly TimeProvider _timeProvider;
    private long _sequence = -1;
    private DateTimeOffset _lastSmartPoll = DateTimeOffset.MinValue;
    private (double? Wear, double? PowerOnHours, string? Diag) _cachedSmart;

    public LinuxStorageHealthProvider(string sysRoot = "/sys", TimeProvider? timeProvider = null)
    {
        _sysRoot = string.IsNullOrWhiteSpace(sysRoot) ? "/sys" : sysRoot;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => RuntimeStorageHealthTelemetryProvider.ProviderId;

    public string DisplayName => "Linux Storage Health (hwmon + smartctl)";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capturedAt = _timeProvider.GetUtcNow();
        var sequence = Interlocked.Increment(ref _sequence);

        double? maxTemp = null;
        foreach (var dir in LinuxTelemetryFiles.EnumerateDirectoriesSafe(Path.Combine(_sysRoot, "class", "hwmon")))
        {
            var name = LinuxTelemetryFiles.ReadTrimmed(Path.Combine(dir, "name"));
            if (name is not ("nvme" or "drivetemp")) continue;
            foreach (var file in LinuxTelemetryFiles.EnumerateFilesSafe(dir, "temp*_input"))
            {
                var raw = LinuxTelemetryFiles.ReadInt64(file);
                if (raw is >= -40_000 and <= 120_000)
                {
                    var c = raw.Value / 1_000d;
                    maxTemp = maxTemp.HasValue ? Math.Max(maxTemp.Value, c) : c;
                }
            }
        }

        if (OperatingSystem.IsLinux() && capturedAt - _lastSmartPoll > TimeSpan.FromSeconds(60))
        {
            _lastSmartPoll = capturedAt;
            _cachedSmart = TryReadSmartctlSummary(_sysRoot);
        }

        var device = new HardwareDevice(
            RuntimeStorageHealthTelemetryProvider.StorageDeviceId,
            Id,
            "Linux Physical Storage Health",
            HardwareDeviceKind.Storage,
            HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Temperature);

        var sensors = new SensorDescriptor[]
        {
            new(RuntimeStorageHealthTelemetryProvider.TemperatureSensorId, device.Id, "Storage Maximum Current Temperature", SensorKind.Temperature, SensorUnit.Celsius, -20, 100),
            new(RuntimeStorageHealthTelemetryProvider.WearPercentSensorId, device.Id, "Storage Maximum Wear", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
            new(RuntimeStorageHealthTelemetryProvider.PowerOnHoursSensorId, device.Id, "Storage Maximum Power-On Hours", SensorKind.Unknown, SensorUnit.None, 0, 1_000_000),
        };

        var readings = new SensorReading[]
        {
            maxTemp.HasValue
                ? new(RuntimeStorageHealthTelemetryProvider.TemperatureSensorId, maxTemp.Value, SensorQuality.Good, capturedAt, "Linux nvme/drivetemp hwmon")
                : new(RuntimeStorageHealthTelemetryProvider.TemperatureSensorId, null, SensorQuality.Unavailable, capturedAt, "No nvme/drivetemp hwmon sensor exposed."),
            _cachedSmart.Wear.HasValue
                ? new(RuntimeStorageHealthTelemetryProvider.WearPercentSensorId, _cachedSmart.Wear.Value, SensorQuality.Good, capturedAt, _cachedSmart.Diag)
                : new(RuntimeStorageHealthTelemetryProvider.WearPercentSensorId, null, SensorQuality.Unavailable, capturedAt, _cachedSmart.Diag ?? "Install smartmontools or grant disk read permission for wear%."),
            _cachedSmart.PowerOnHours.HasValue
                ? new(RuntimeStorageHealthTelemetryProvider.PowerOnHoursSensorId, _cachedSmart.PowerOnHours.Value, SensorQuality.Good, capturedAt, _cachedSmart.Diag)
                : new(RuntimeStorageHealthTelemetryProvider.PowerOnHoursSensorId, null, SensorQuality.Unavailable, capturedAt, _cachedSmart.Diag ?? "Install smartmontools or grant disk read permission for POH."),
        };

        var good = readings.Count(static r => r.Quality == SensorQuality.Good);
        var health = good > 0 ? ProviderHealth.Healthy : ProviderHealth.Unavailable;
        var diag = good > 0
            ? $"Linux storage health ({good}/3 metrics; {_cachedSmart.Diag ?? "hwmon only"})."
            : "Linux storage temperature/SMART unavailable (load nvme/drivetemp or install smartmontools).";
        return ValueTask.FromResult(new HardwareSnapshot(
            sequence,
            capturedAt,
            [device],
            sensors,
            readings,
            [new ProviderStatus(Id, DisplayName, health, diag)]));
    }

    private static (double? Wear, double? PowerOnHours, string? Diag) TryReadSmartctlSummary(string sysRoot)
    {
        try
        {
            var blockDirs = LinuxTelemetryFiles.EnumerateDirectoriesSafe(Path.Combine(sysRoot, "block"))
                .Select(Path.GetFileName)
                .Where(static n => n is not null && LinuxStorageTelemetryProbe.IsPhysicalDiskName(n))
                .Cast<string>()
                .Take(4)
                .ToArray();
            if (blockDirs.Length == 0)
            {
                return (null, null, "No physical block devices.");
            }

            double? maxWear = null;
            double? maxPoh = null;
            foreach (var disk in blockDirs)
            {
                var start = new ProcessStartInfo("smartctl")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                start.ArgumentList.Add("--json");
                start.ArgumentList.Add("-A");
                start.ArgumentList.Add($"/dev/{disk}");

                using var proc = Process.Start(start);
                if (proc is null) continue;
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(2_000))
                {
                    try { proc.Kill(true); } catch { }
                    continue;
                }
                _ = stderrTask.GetAwaiter().GetResult();
                var json = stdoutTask.GetAwaiter().GetResult();

                if (string.IsNullOrWhiteSpace(json)) continue;
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("power_on_time", out var pot) &&
                    pot.TryGetProperty("hours", out var hoursEl) && hoursEl.TryGetDouble(out var poh))
                {
                    maxPoh = maxPoh.HasValue ? Math.Max(maxPoh.Value, poh) : poh;
                }

                if (doc.RootElement.TryGetProperty("nvme_smart_health_information_log", out var nvme) &&
                    nvme.TryGetProperty("percentage_used", out var pctEl) && pctEl.TryGetDouble(out var pct))
                {
                    maxWear = maxWear.HasValue ? Math.Max(maxWear.Value, Math.Clamp(pct, 0d, 100d)) : Math.Clamp(pct, 0d, 100d);
                }
            }

            return (maxWear, maxPoh, maxWear.HasValue || maxPoh.HasValue ? "smartctl JSON read-only" : "smartctl returned no accessible SMART data");
        }
        catch
        {
            return (null, null, "smartctl not installed or inaccessible");
        }
    }
}

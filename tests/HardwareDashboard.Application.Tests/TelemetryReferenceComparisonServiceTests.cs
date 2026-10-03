// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class TelemetryReferenceComparisonServiceTests
{
    private static readonly DateTimeOffset SampledAt =
        new(2026, 9, 29, 1, 2, 3, TimeSpan.Zero);

    [Fact]
    public void Compare_ConvertsUnitsAndAppliesMetricSpecificTolerance()
    {
        var outcomes = TelemetryReferenceComparisonService.Compare(
            [
                LocalRow("cpu-temp", "CPU Package", SensorKind.Temperature, SensorUnit.Celsius, 80),
                LocalRow("network", "Network receive", SensorKind.DataRate, SensorUnit.BytePerSecond, 100_000_000),
            ],
            [
                External("cpu-temp", "CPU (Tctl/Tdie)", 82, "°C", SampledAt + TimeSpan.FromSeconds(1)),
                External("network", "Download", 101, "MB/s", SampledAt + TimeSpan.FromSeconds(1)),
            ],
            TimeSpan.FromSeconds(5));

        Assert.All(outcomes, outcome => Assert.Equal(TelemetryComparisonVerdict.Match, outcome.Verdict));
        Assert.Equal(101_000_000, outcomes[1].ExternalValue);
    }

    [Fact]
    public void Compare_RejectsOutOfWindowAndSimulatedRows()
    {
        var simulated = LocalRow("sim", "Simulated fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute, 1200)
            with
        { DataSource = "SIMULATED: not eligible" };
        var outcomes = TelemetryReferenceComparisonService.Compare(
            [LocalRow("cpu", "CPU Total", SensorKind.Utilization, SensorUnit.Percent, 30), simulated],
            [
                External("cpu", "CPU Total", 30, "%", SampledAt + TimeSpan.FromSeconds(6)),
                External("sim", "Fan", 1200, "RPM", SampledAt),
            ],
            TimeSpan.FromSeconds(5));

        Assert.Equal(TelemetryComparisonVerdict.OutOfWindow, outcomes[0].Verdict);
        Assert.Equal(TelemetryComparisonVerdict.Ineligible, outcomes[1].Verdict);
    }

    [Fact]
    public async Task CompareAsync_WritesPrivacyBoundedReportFromFilledTemplate()
    {
        var directory = Path.Combine(Path.GetTempPath(), "TuringInsight.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var referencePath = Path.Combine(directory, "reference.csv");
        try
        {
            await File.WriteAllTextAsync(
                referencePath,
                "local_sensor_id,local_sensor_name,external_sensor_name,external_value,external_unit,external_sampled_at_utc\r\n" +
                $"runtime/cpu/utilization,CPU Total,HWiNFO CPU Total,44,%,{SampledAt:O}\r\n");
            var service = new TelemetryReferenceComparisonService(directory, new FixedTimeProvider());
            var result = await service.CompareAsync(CreateSnapshot(), referencePath);

            Assert.Equal(1, result.ComparedCount);
            Assert.Equal(1, result.MatchCount);
            Assert.True(File.Exists(result.ReportPath));
            var report = await File.ReadAllTextAsync(result.ReportPath);
            using var json = JsonDocument.Parse(report);
            Assert.Equal("reference.csv", json.RootElement.GetProperty("sourceFileName").GetString());
            Assert.DoesNotContain(directory, report, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task LoadReferenceRowsAsync_RejectsUnsupportedHeader()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "sensor,value\r\ncpu,42\r\n");
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
                await TelemetryReferenceComparisonService.LoadReferenceRowsAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static TelemetryComparisonCaptureRow LocalRow(
        string sensorId,
        string name,
        SensorKind kind,
        SensorUnit unit,
        double value) => new(
            1,
            SampledAt,
            sensorId,
            name,
            "device",
            "Device",
            HardwareDeviceKind.Cpu.ToString(),
            kind.ToString(),
            unit.ToString(),
            SensorQuality.Good.ToString(),
            value,
            SampledAt,
            "runtime-system",
            ProviderHealth.Healthy.ToString(),
            "Windows runtime system counters",
            "HWiNFO",
            "Compare");

    private static TelemetryExternalReferenceRow External(
        string localSensorId,
        string externalName,
        double value,
        string unit,
        DateTimeOffset sampledAt) => new(
            localSensorId,
            localSensorId,
            externalName,
            value,
            unit,
            sampledAt);

    private static HardwareSnapshot CreateSnapshot()
    {
        return new HardwareSnapshot(
            1,
            SampledAt,
            [new HardwareDevice("runtime/cpu", "runtime-system", "CPU", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry)],
            [new SensorDescriptor("runtime/cpu/utilization", "runtime/cpu", "CPU Total", SensorKind.Utilization, SensorUnit.Percent, 0, 100)],
            [new SensorReading("runtime/cpu/utilization", 42, SensorQuality.Good, SampledAt)],
            [new ProviderStatus("runtime-system", "Runtime system", ProviderHealth.Healthy)]);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => SampledAt;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}

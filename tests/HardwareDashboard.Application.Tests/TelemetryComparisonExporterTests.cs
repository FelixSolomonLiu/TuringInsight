// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class TelemetryComparisonExporterTests
{
    [Fact]
    public async Task ExportAsync_WritesPrivacyBoundedRowsWithExplicitComparisonGuidance()
    {
        var directory = Path.Combine(Path.GetTempPath(), "TuringInsight.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var exporter = new TelemetryComparisonExporter(directory, new FixedTimeProvider());
            var result = await exporter.ExportAsync(CreateSnapshot(), TimeSpan.FromSeconds(1));

            Assert.Equal(3, result.ReadingCount);
            Assert.Equal(2, result.AvailableReadingCount);
            Assert.True(File.Exists(result.CsvPath));
            Assert.True(File.Exists(result.JsonPath));
            Assert.True(File.Exists(result.ReferenceTemplatePath));

            var csv = await File.ReadAllTextAsync(result.CsvPath);
            Assert.Contains("external_reference", csv, StringComparison.Ordinal);
            Assert.Contains("Task Manager: Performance > CPU", csv, StringComparison.Ordinal);
            Assert.Contains("No local value was exposed", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("ExampleHost", csv, StringComparison.Ordinal);

            var referenceTemplate = await File.ReadAllTextAsync(result.ReferenceTemplatePath);
            Assert.Contains("external_sampled_at_utc", referenceTemplate, StringComparison.Ordinal);
            Assert.Contains("runtime/cpu/utilization", referenceTemplate, StringComparison.Ordinal);
            Assert.DoesNotContain("simulated/fan/speed", referenceTemplate, StringComparison.Ordinal);

            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(result.JsonPath));
            Assert.Equal(1, json.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(10, json.RootElement.GetProperty("comparisonWindowSeconds").GetInt32());
            Assert.False(json.RootElement.GetProperty("purpose").GetString()!.Contains("verified", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(3, json.RootElement.GetProperty("rows").GetArrayLength());
            Assert.DoesNotContain("ExampleHost", json.RootElement.GetRawText(), StringComparison.Ordinal);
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
    public void BuildRows_LabelsSimulatedSensorsAsIneligibleForRealComparison()
    {
        var row = TelemetryComparisonExporter.BuildRows(CreateSnapshot())
            .Single(item => item.ProviderId == "simulated");

        Assert.Contains("SIMULATED", row.DataSource, StringComparison.Ordinal);
        Assert.Contains("exclude", row.ComparisonNote, StringComparison.OrdinalIgnoreCase);
    }

    private static HardwareSnapshot CreateSnapshot()
    {
        var now = new DateTimeOffset(2026, 9, 22, 3, 4, 5, TimeSpan.Zero);
        return new HardwareSnapshot(
            19,
            now,
            [
                new HardwareDevice("runtime/cpu", "runtime-system", "CPU", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry),
                new HardwareDevice("runtime/gpu", "runtime-gpu", "GPU", HardwareDeviceKind.Gpu, HardwareCapability.Telemetry),
                new HardwareDevice("simulated/fan", "simulated", "Sim fan", HardwareDeviceKind.CoolingDevice, HardwareCapability.FanSpeed),
            ],
            [
                new SensorDescriptor("runtime/cpu/utilization", "runtime/cpu", "CPU Total", SensorKind.Utilization, SensorUnit.Percent, 0, 100),
                new SensorDescriptor("runtime/gpu/temperature", "runtime/gpu", "GPU Core", SensorKind.Temperature, SensorUnit.Celsius),
                new SensorDescriptor("simulated/fan/speed", "simulated/fan", "Fan", SensorKind.FanSpeed, SensorUnit.RevolutionsPerMinute),
            ],
            [
                new SensorReading("runtime/cpu/utilization", 12.5, SensorQuality.Good, now, "ExampleHost should not be exported"),
                new SensorReading("runtime/gpu/temperature", null, SensorQuality.Unavailable, now, "ExampleHost should not be exported"),
                new SensorReading("simulated/fan/speed", 1234, SensorQuality.Good, now),
            ],
            [
                new ProviderStatus("runtime-system", "Runtime system", ProviderHealth.Healthy),
                new ProviderStatus("runtime-gpu", "Runtime GPU", ProviderHealth.Degraded),
                new ProviderStatus("simulated", "Simulator", ProviderHealth.Healthy),
            ]);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 9, 22, 3, 4, 5, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}

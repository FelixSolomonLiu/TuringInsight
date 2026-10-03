// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class DiagnosticReportExporterTests
{
    [Fact]
    public async Task ExportAsync_WritesJsonAndReadablePrivacyBoundedReport()
    {
        var directory = Path.Combine(Path.GetTempPath(), "TuringInsight.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var exporter = new DiagnosticReportExporter(directory, new FixedTimeProvider());
            var result = await exporter.ExportAsync(new DiagnosticReportInput(
                [CreateSnapshot()],
                "RealOnly",
                "NORMAL",
                "CONNECTED",
                true,
                "C:\\Users\\Example\\AppData\\Local\\TuringInsight\\agent.log",
                "SAVED",
                "HEALTHY",
                TimeSpan.FromSeconds(1),
                TimeSpan.FromMinutes(5)));

            Assert.Equal(1, result.SnapshotCount);
            Assert.Equal(1, result.SensorCount);
            Assert.True(File.Exists(result.JsonPath));
            Assert.True(File.Exists(result.TextPath));

            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(result.JsonPath));
            Assert.Equal(1, json.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("RealOnly", json.RootElement.GetProperty("session").GetProperty("telemetryMode").GetString());
            Assert.True(json.RootElement.GetProperty("session").GetProperty("agentLogAvailable").GetBoolean());
            Assert.Equal("agent.log", json.RootElement.GetProperty("session").GetProperty("agentLogFileName").GetString());

            var text = await File.ReadAllTextAsync(result.TextPath);
            Assert.Contains("Privacy:", text, StringComparison.Ordinal);
            Assert.Contains("runtime/cpu/utilization", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ExampleHost", text, StringComparison.Ordinal);
            Assert.DoesNotContain("C:\\Users\\Example", text, StringComparison.Ordinal);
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
    public async Task ExportAsync_AllowsReportBeforeFirstSnapshot()
    {
        var directory = Path.Combine(Path.GetTempPath(), "TuringInsight.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var exporter = new DiagnosticReportExporter(directory, new FixedTimeProvider());
            var result = await exporter.ExportAsync(new DiagnosticReportInput(
                [], "RealOnly", "WAITING", "IN-PROCESS", false, null,
                "DEFAULT", "INITIALIZING", TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(5)));

            Assert.Equal(0, result.SnapshotCount);
            Assert.Equal(0, result.SensorCount);
            var text = await File.ReadAllTextAsync(result.TextPath);
            Assert.Contains("Latest snapshot: unavailable", text, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static HardwareSnapshot CreateSnapshot()
    {
        var now = new DateTimeOffset(2026, 9, 5, 1, 2, 3, TimeSpan.Zero);
        return new HardwareSnapshot(
            7,
            now,
            [new HardwareDevice("runtime/cpu", "runtime", "CPU", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry)],
            [new SensorDescriptor("runtime/cpu/utilization", "runtime/cpu", "CPU Total", SensorKind.Utilization, SensorUnit.Percent, 0, 100)],
            [new SensorReading("runtime/cpu/utilization", null, SensorQuality.Unavailable, now, "Warm-up")],
            [new ProviderStatus("runtime", "Runtime", ProviderHealth.Degraded, "Warm-up")]);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 9, 5, 1, 2, 3, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}

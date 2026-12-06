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
                TimeSpan.FromMinutes(5),
                HardwareAccessStatus: "DRIVER NOT DETECTED",
                CpuTemperatureDiagnostic: "Direct CPU temperature unavailable"));

            Assert.Equal(1, result.SnapshotCount);
            Assert.Equal(1, result.SensorCount);
            Assert.True(File.Exists(result.JsonPath));
            Assert.True(File.Exists(result.TextPath));

            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(result.JsonPath));
            Assert.Equal(1, json.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("RealOnly", json.RootElement.GetProperty("session").GetProperty("telemetryMode").GetString());
            Assert.True(json.RootElement.GetProperty("session").GetProperty("agentLogAvailable").GetBoolean());
            Assert.Equal("agent.log", json.RootElement.GetProperty("session").GetProperty("agentLogFileName").GetString());
            Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("product").GetProperty("buildVersion").GetString()));
            Assert.True(json.RootElement.GetProperty("runtime").GetProperty("kernelUptimeMinutes").GetInt64() >= 0);
            Assert.True(json.RootElement.GetProperty("runtime").TryGetProperty("signInUptimeMinutes", out _));
            Assert.True(json.RootElement.GetProperty("runtime").TryGetProperty("fastStartupEnabled", out _));
            Assert.Equal("DRIVER NOT DETECTED", json.RootElement.GetProperty("session").GetProperty("hardwareAccessStatus").GetString());
            var exported = json.RootElement.GetProperty("snapshots")[0];
            Assert.Empty(exported.GetProperty("devices")[0].GetProperty("properties").EnumerateObject());
            Assert.Equal(JsonValueKind.Null, exported.GetProperty("readings")[0].GetProperty("diagnostic").ValueKind);
            Assert.Equal(JsonValueKind.Null, exported.GetProperty("providers")[0].GetProperty("diagnostic").ValueKind);
            Assert.DoesNotContain("ExampleHost", json.RootElement.GetRawText(), StringComparison.Ordinal);

            var text = await File.ReadAllTextAsync(result.TextPath);
            Assert.Contains("Privacy:", text, StringComparison.Ordinal);
            Assert.Contains("runtime/cpu/utilization", text, StringComparison.Ordinal);
            Assert.Contains("Windows kernel uptime", text, StringComparison.Ordinal);
            Assert.Contains("Direct CPU temperature unavailable", text, StringComparison.Ordinal);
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
            [new HardwareDevice("runtime/cpu", "runtime", "CPU", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry,
                properties: new Dictionary<string, string> { ["host"] = "ExampleHost" })],
            [new SensorDescriptor("runtime/cpu/utilization", "runtime/cpu", "CPU Total", SensorKind.Utilization, SensorUnit.Percent, 0, 100)],
            [new SensorReading("runtime/cpu/utilization", null, SensorQuality.Unavailable, now, "Warm-up on ExampleHost")],
            [new ProviderStatus("runtime", "Runtime", ProviderHealth.Degraded, "Device query on ExampleHost")]);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 9, 5, 1, 2, 3, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}

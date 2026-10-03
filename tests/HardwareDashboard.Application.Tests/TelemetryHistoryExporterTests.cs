// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class TelemetryHistoryExporterTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 28, 12, 34, 56, TimeSpan.Zero);

    [Fact]
    public void BuildCsv_WritesLongFormRowsAndEscapesDiagnostics()
    {
        var csv = TelemetryHistoryExporter.BuildCsv([CreateSnapshot()]);

        Assert.StartsWith("snapshot_sequence,captured_at,sensor_id", csv, StringComparison.Ordinal);
        Assert.Contains("runtime/cpu/utilization", csv, StringComparison.Ordinal);
        Assert.Contains("\"counter, said \"\"warm\"\"", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportAsync_WritesCsvAndVersionedJson()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "HardwareDashboard.Tests",
            Guid.NewGuid().ToString("N"));
        try
        {
            var exporter = new TelemetryHistoryExporter(directory, new FixedTimeProvider(FixedNow));
            var result = await exporter.ExportAsync([CreateSnapshot()]);

            Assert.Equal(1, result.SnapshotCount);
            Assert.Equal(1, result.ReadingCount);
            Assert.True(File.Exists(result.CsvPath));
            Assert.True(File.Exists(result.JsonPath));
            Assert.Contains("20260828-123456-000", result.CsvPath, StringComparison.Ordinal);

            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(result.JsonPath));
            var snapshot = Assert.Single(json.RootElement.EnumerateArray());
            Assert.Equal(1, snapshot.GetProperty("sequence").GetInt64());
            var protocol = snapshot.GetProperty("protocolVersion");
            Assert.Equal(1, protocol.GetProperty("major").GetInt32());
            Assert.Equal(0, protocol.GetProperty("minor").GetInt32());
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
    public async Task ExportAsync_RejectsEmptyHistory()
    {
        var exporter = new TelemetryHistoryExporter(Path.GetTempPath());

        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await exporter.ExportAsync([]));
    }

    private static HardwareSnapshot CreateSnapshot()
    {
        const string providerId = "runtime";
        const string deviceId = "runtime/cpu";
        const string sensorId = "runtime/cpu/utilization";
        return new HardwareSnapshot(
            1,
            FixedNow,
            [new HardwareDevice(
                deviceId,
                providerId,
                "CPU",
                HardwareDeviceKind.Cpu,
                HardwareCapability.Telemetry | HardwareCapability.Utilization)],
            [new SensorDescriptor(
                sensorId,
                deviceId,
                "CPU Total",
                SensorKind.Utilization,
                SensorUnit.Percent,
                0,
                100)],
            [new SensorReading(
                sensorId,
                12.345,
                SensorQuality.Estimated,
                FixedNow,
                "counter, said \"warm\"\r\nnext")],
            [new ProviderStatus(providerId, "Runtime", ProviderHealth.Degraded)]);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}

// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class TelemetryHistoryStoreTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AppendThenReadSeries_RoundTripsNumericReading()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);

            var result = await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 42.5));
            var points = await store.ReadSeriesAsync(
                "provider/cpu/load",
                FixedNow.AddMinutes(-1),
                FixedNow.AddMinutes(1));
            var statistics = await store.GetStatisticsAsync();

            Assert.True(result.Written, result.Diagnostic);
            Assert.Equal(2, result.ReadingCount);
            var point = Assert.Single(points);
            Assert.Equal(42.5, point.Value);
            Assert.Equal(FixedNow, point.CapturedAt);
            Assert.Equal(2, statistics.ReadingCount);
            Assert.True(statistics.FileSizeBytes > 0);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task WriteInterval_SkipsSnapshotsThatArriveTooSoon()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.FromSeconds(10));

            var first = await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 10));
            var second = await store.AppendSnapshotAsync(CreateSnapshot(FixedNow.AddSeconds(1), 20));

            Assert.True(first.Written);
            Assert.False(second.Written);
            Assert.Contains("interval", second.Diagnostic, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task ReadSeries_DownsamplesAcrossEntireRequestedRange()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 10));
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow.AddSeconds(10), 20));
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow.AddSeconds(20), 30));

            var points = await store.ReadSeriesAsync(
                "provider/cpu/load",
                FixedNow,
                FixedNow.AddSeconds(30),
                maximumPoints: 2);

            Assert.Equal(2, points.Count);
            Assert.Equal(FixedNow, points[0].CapturedAt);
            Assert.Equal(15, points[0].Value);
            Assert.Equal(FixedNow.AddSeconds(20), points[1].CapturedAt);
            Assert.Equal(30, points[1].Value);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task Retention_PrunesRowsOlderThanConfiguredWindow()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(
                path,
                retention: TimeSpan.FromDays(1),
                writeInterval: TimeSpan.Zero);
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow.AddDays(-2), 10));
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 20));

            var points = await store.ReadSeriesAsync(
                "provider/cpu/load",
                FixedNow.AddDays(-3),
                FixedNow.AddMinutes(1));

            var point = Assert.Single(points);
            Assert.Equal(20, point.Value);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task LongRange_ReadsHourlyRollupsAfterRawSamplesArePruned()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);
            var older = FixedNow.AddDays(-2);
            await store.AppendSnapshotAsync(CreateSnapshot(older, 10));
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 30));

            var points = await store.ReadSeriesAsync(
                "provider/cpu/load",
                FixedNow.AddDays(-3),
                FixedNow.AddMinutes(1));

            Assert.Equal(2, points.Count);
            Assert.Equal(10, points[0].Value);
            Assert.Equal(30, points[1].Value);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task LongRange_RetainsEnvelopeAndWorstQualityFromHourlyRollup()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);
            var older = FixedNow.AddDays(-2);
            await store.AppendSnapshotAsync(CreateSnapshot(older, 10, SensorQuality.Good));
            await store.AppendSnapshotAsync(CreateSnapshot(older.AddMinutes(10), 90, SensorQuality.Estimated));

            var point = Assert.Single(await store.ReadSeriesAsync(
                "provider/cpu/load",
                FixedNow.AddDays(-3),
                FixedNow.AddMinutes(1)));

            Assert.Equal(50, point.Value);
            Assert.Equal(10, point.DisplayMinimum);
            Assert.Equal(90, point.DisplayMaximum);
            Assert.Equal(SensorQuality.Estimated, point.Quality);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task ListSensors_ReturnsStoredMetadata()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 42));

            var sensors = await store.ListSensorsAsync();

            Assert.Equal(2, sensors.Count);
            var load = Assert.Single(sensors, sensor => sensor.SensorId == "provider/cpu/load");
            Assert.Equal("Total load", load.SensorName);
            Assert.Equal("Processor", load.DeviceName);
            Assert.Equal(SensorUnit.Percent, load.Unit);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task ExportRangeCsv_WritesOnlySelectedRangeWithInvariantValues()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow.AddHours(-2), 10));
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 42.5));
            var exportDirectory = Path.Combine(Path.GetDirectoryName(path)!, "exports");

            var result = await store.ExportRangeCsvAsync(
                FixedNow.AddMinutes(-5),
                FixedNow.AddMinutes(5),
                exportDirectory);
            var csv = await File.ReadAllTextAsync(result.CsvPath);

            Assert.Equal(2, result.ReadingCount);
            Assert.Contains("provider/cpu/load", csv, StringComparison.Ordinal);
            Assert.Contains("42.5", csv, StringComparison.Ordinal);
            Assert.DoesNotContain(",10,", csv, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task AlertEvents_PersistAndReturnNewestFirst()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);
            await store.AppendAlertEventAsync(new TelemetryAlertEvent(
                FixedNow,
                "WARNING",
                "Temperature warning",
                "provider/cpu/load"));
            await store.AppendAlertEventAsync(new TelemetryAlertEvent(
                FixedNow.AddSeconds(1),
                "INFO",
                "Recovered"));

            var events = await store.ReadAlertEventsAsync();

            Assert.Equal(2, events.Count);
            Assert.Equal("Recovered", events[0].Message);
            Assert.Equal("Temperature warning", events[1].Message);
            Assert.Equal("provider/cpu/load", events[1].SensorId);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task CorruptDatabase_IsPreservedAndAutomaticallyRebuilt()
    {
        var path = TemporaryFilePath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var corruptBytes = Enumerable.Range(0, 512).Select(index => (byte)(index % 251)).ToArray();
            await File.WriteAllBytesAsync(path, corruptBytes);
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);

            var write = await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 51));
            var recovery = store.ConsumeLastRecovery();
            var statistics = await store.GetStatisticsAsync();

            Assert.True(write.Written, write.Diagnostic);
            Assert.NotNull(recovery);
            Assert.True(recovery.Rebuilt);
            Assert.NotNull(recovery.PreservedDatabasePath);
            Assert.True(File.Exists(recovery.PreservedDatabasePath));
            Assert.Equal(corruptBytes, await File.ReadAllBytesAsync(recovery.PreservedDatabasePath));
            Assert.Equal(2, statistics.ReadingCount);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task IntegrityCheck_LeavesHealthyDatabaseUntouched()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 42));
            var originalLength = new FileInfo(path).Length;

            var result = await store.CheckAndRepairAsync();

            Assert.True(result.Healthy);
            Assert.False(result.Rebuilt);
            Assert.Null(result.PreservedDatabasePath);
            Assert.Equal(originalLength, new FileInfo(path).Length);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task CreateBackup_ProducesReadableConsistentCopy()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 64));

            var result = await store.CreateBackupAsync();
            Assert.True(result.Created, result.Diagnostic);
            Assert.NotNull(result.BackupPath);
            Assert.True(File.Exists(result.BackupPath));
            var backupStore = new TelemetryHistoryStore(result.BackupPath, writeInterval: TimeSpan.Zero);
            var statistics = await backupStore.GetStatisticsAsync();
            Assert.Equal(2, statistics.ReadingCount);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public async Task UpdateRetentionAndCompact_WorkWithIncrementalAutoVacuum()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new TelemetryHistoryStore(path, writeInterval: TimeSpan.Zero);
            Assert.Equal(TimeSpan.FromDays(30), store.Retention);

            store.UpdateRetention(TimeSpan.FromDays(7));
            Assert.Equal(TimeSpan.FromDays(7), store.Retention);
            Assert.Throws<ArgumentOutOfRangeException>(() => store.UpdateRetention(TimeSpan.Zero));

            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow.AddDays(-20), 42));
            await store.AppendSnapshotAsync(CreateSnapshot(FixedNow, 64));

            var compactResult = await store.CompactAsync();
            Assert.True(compactResult.Healthy, compactResult.Diagnostic);
            Assert.Contains("Compacted:", compactResult.Diagnostic, StringComparison.Ordinal);
            Assert.Contains("MiB", compactResult.Diagnostic, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    private static HardwareSnapshot CreateSnapshot(
        DateTimeOffset capturedAt,
        double value,
        SensorQuality quality = SensorQuality.Good)
    {
        var provider = new ProviderStatus("provider", "Provider", ProviderHealth.Healthy);
        var device = new HardwareDevice(
            "provider/cpu",
            provider.ProviderId,
            "Processor",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Telemetry | HardwareCapability.Utilization | HardwareCapability.Temperature);
        var load = new SensorDescriptor(
            "provider/cpu/load",
            device.Id,
            "Total load",
            SensorKind.Utilization,
            SensorUnit.Percent);
        var temperature = new SensorDescriptor(
            "provider/cpu/temperature",
            device.Id,
            "Package",
            SensorKind.Temperature,
            SensorUnit.Celsius);
        return new HardwareSnapshot(
            capturedAt.ToUnixTimeSeconds(),
            capturedAt,
            [device],
            [load, temperature],
            [
                new SensorReading(load.Id, value, quality, capturedAt),
                new SensorReading(temperature.Id, 55, quality, capturedAt),
            ],
            [provider]);
    }

    private static string TemporaryFilePath() => Path.Combine(
        Path.GetTempPath(),
        "HardwareDashboard.Tests",
        Guid.NewGuid().ToString("N"),
        "history.db");

    private static void DeleteTemporaryDirectory(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (directory is not null && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

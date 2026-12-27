// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using HardwareDashboard.Domain;
using Microsoft.Data.Sqlite;

namespace HardwareDashboard.UI.Services;

public sealed record TelemetryHistoryWriteResult(
    bool Written,
    int ReadingCount,
    string? Diagnostic = null);

public sealed record TelemetryHistoryPoint(
    DateTimeOffset CapturedAt,
    double Value,
    SensorQuality Quality,
    double? MinimumValue = null,
    double? MaximumValue = null)
{
    public double DisplayMinimum => MinimumValue ?? Value;
    public double DisplayMaximum => MaximumValue ?? Value;
}

public sealed record TelemetryHistoryStatistics(
    long ReadingCount,
    DateTimeOffset? OldestSample,
    DateTimeOffset? NewestSample,
    long FileSizeBytes);

public sealed record TelemetryHistorySensorInfo(
    string SensorId,
    string SensorName,
    string DeviceName,
    SensorUnit Unit,
    DateTimeOffset LastSeen);

public sealed record TelemetryHistoryRangeExportResult(
    string CsvPath,
    int ReadingCount,
    DateTimeOffset From,
    DateTimeOffset To);

public sealed record TelemetryAlertEvent(
    DateTimeOffset CapturedAt,
    string Severity,
    string Message,
    string? SensorId = null)
{
    internal const int MaximumMessageLength = 512;

    internal static string TruncateMessage(string message) =>
        message.Length <= MaximumMessageLength ? message : message[..MaximumMessageLength];
}

public sealed record TelemetryHistoryMaintenanceResult(
    bool Healthy,
    bool Rebuilt,
    string? PreservedDatabasePath,
    string Diagnostic);

public sealed record TelemetryHistoryBackupResult(
    bool Created,
    string? BackupPath,
    string? Diagnostic = null);

/// <summary>
/// Bounded, current-user SQLite history. It only stores numeric telemetry and never
/// contains machine identity, credentials, provider diagnostics, or hardware commands.
/// </summary>
public sealed class TelemetryHistoryStore
{
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromDays(30);
    public static readonly TimeSpan RawRetention = TimeSpan.FromHours(24);
    public static readonly TimeSpan DefaultWriteInterval = TimeSpan.FromSeconds(10);
    public const int MaximumReadingsPerSnapshot = 256;
    public const int MaximumRows = 1_000_000;
    public const int MaximumHourlyRollupRows = 1_000_000;
    public const long MaximumDatabaseBytes = 256L * 1024 * 1024;

    private readonly string _filePath;
    private long _retentionTicks;
    private readonly TimeSpan _writeInterval;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset? _lastPersistedAt;
    private bool _initialized;
    private TelemetryHistoryMaintenanceResult? _pendingRecovery;

    public TelemetryHistoryStore(
        string? filePath = null,
        TimeSpan? retention = null,
        TimeSpan? writeInterval = null)
    {
        _filePath = filePath ?? GetDefaultFilePath();
        _retentionTicks = (retention ?? DefaultRetention).Ticks;
        _writeInterval = writeInterval ?? DefaultWriteInterval;
        if (_retentionTicks <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(retention));
        }

        if (_writeInterval < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(writeInterval));
        }
    }

    public string FilePath => _filePath;

    public TimeSpan Retention => TimeSpan.FromTicks(Interlocked.Read(ref _retentionTicks));

    public void UpdateRetention(TimeSpan retention)
    {
        if (retention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retention));
        }

        Interlocked.Exchange(ref _retentionTicks, retention.Ticks);
        _lastPruneAt = DateTimeOffset.MinValue;
    }

    public async Task<TelemetryHistoryMaintenanceResult> CompactAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            var before = File.Exists(_filePath) ? new FileInfo(_filePath).Length : 0L;
            await using (var connection = CreateConnection())
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                await using var pragma = connection.CreateCommand();
                pragma.CommandText = "PRAGMA busy_timeout=3000; PRAGMA wal_checkpoint(TRUNCATE); VACUUM;";
                await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var after = File.Exists(_filePath) ? new FileInfo(_filePath).Length : 0L;
            var savedMb = Math.Max(0d, (before - after) / 1024d / 1024d);
            return new TelemetryHistoryMaintenanceResult(
                true,
                false,
                null,
                $"Compacted: {before / 1024d / 1024d:0.0} -> {after / 1024d / 1024d:0.0} MiB (freed {savedMb:0.0} MiB).");
        }
        catch (Exception exception) when (exception is SqliteException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            return new TelemetryHistoryMaintenanceResult(
                false,
                false,
                null,
                $"Compact failed ({exception.GetType().Name}).");
        }
        finally
        {
            _gate.Release();
        }
    }

    public TelemetryHistoryMaintenanceResult? ConsumeLastRecovery() =>
        Interlocked.Exchange(ref _pendingRecovery, null);

    public async Task<TelemetryHistoryMaintenanceResult> CheckAndRepairAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                await CheckIntegrityCoreAsync(cancellationToken).ConfigureAwait(false);
                await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
                return new TelemetryHistoryMaintenanceResult(
                    true,
                    false,
                    null,
                    "History database integrity check passed.");
            }
            catch (Exception exception) when (IsDatabaseCorruption(exception))
            {
                return await RecoverCorruptDatabaseAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TelemetryHistoryBackupResult> CreateBackupAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            var directory = Path.GetDirectoryName(_filePath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                return new TelemetryHistoryBackupResult(false, null, "The database path has no parent directory.");
            }

            var backupPath = CreateSiblingPath("backup");
            await using (var connection = CreateConnection())
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                await using var checkpoint = connection.CreateCommand();
                checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await checkpoint.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Copy(_filePath, backupPath, overwrite: false);
            await CheckIntegrityAtPathAsync(backupPath, cancellationToken).ConfigureAwait(false);
            return new TelemetryHistoryBackupResult(true, backupPath);
        }
        catch (Exception exception) when (exception is SqliteException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            return new TelemetryHistoryBackupResult(
                false,
                null,
                $"History backup failed ({exception.GetType().Name}).");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TelemetryHistoryWriteResult> AppendSnapshotAsync(
        HardwareSnapshot snapshot,
        IReadOnlySet<string>? preferredSensorIds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            if (_lastPersistedAt is { } last &&
                snapshot.CapturedAt >= last &&
                snapshot.CapturedAt - last < _writeInterval)
            {
                return new TelemetryHistoryWriteResult(false, 0, "Write interval has not elapsed.");
            }

            var readingsById = snapshot.Readings
                .Where(static reading => reading.Value is double v && double.IsFinite(v))
                .ToDictionary(static reading => reading.SensorId, StringComparer.Ordinal);
            var devicesById = snapshot.Devices.ToDictionary(static device => device.Id, StringComparer.Ordinal);
            var rows = snapshot.Sensors
                .Where(sensor => readingsById.ContainsKey(sensor.Id) && devicesById.ContainsKey(sensor.DeviceId))
                .Select(sensor => new HistoryRow(
                    sensor,
                    readingsById[sensor.Id],
                    devicesById[sensor.DeviceId],
                    preferredSensorIds?.Contains(sensor.Id) == true))
                .OrderByDescending(static row => row.IsPreferred)
                .ThenBy(static row => row.Sensor.Id, StringComparer.Ordinal)
                .Take(MaximumReadingsPerSnapshot)
                .ToArray();
            if (rows.Length == 0)
            {
                return new TelemetryHistoryWriteResult(false, 0, "Snapshot has no numeric readings.");
            }

            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA busy_timeout=3000;";
                await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            await using var transaction = (SqliteTransaction)await connection
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);
            var capturedMs = snapshot.CapturedAt.ToUnixTimeMilliseconds();
            var insertedRows = new List<HistoryRow>(rows.Length);
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    """
                    INSERT OR IGNORE INTO sensor_readings
                        (captured_at_ms, sensor_id, value, quality, unit, sensor_name, device_name)
                    VALUES
                        ($captured, $sensor, $value, $quality, $unit, $sensorName, $deviceName);
                    """;
                var pCaptured = command.Parameters.Add("$captured", SqliteType.Integer);
                var pSensor = command.Parameters.Add("$sensor", SqliteType.Text);
                var pValue = command.Parameters.Add("$value", SqliteType.Real);
                var pQuality = command.Parameters.Add("$quality", SqliteType.Integer);
                var pUnit = command.Parameters.Add("$unit", SqliteType.Integer);
                var pSensorName = command.Parameters.Add("$sensorName", SqliteType.Text);
                var pDeviceName = command.Parameters.Add("$deviceName", SqliteType.Text);
                command.Prepare();
                pCaptured.Value = capturedMs;
                foreach (var row in rows)
                {
                    pSensor.Value = row.Sensor.Id;
                    pValue.Value = row.Reading.Value!.Value;
                    pQuality.Value = (int)row.Reading.Quality;
                    pUnit.Value = (int)row.Sensor.Unit;
                    pSensorName.Value = row.Sensor.Name;
                    pDeviceName.Value = row.Device.Name;
                    if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0)
                    {
                        insertedRows.Add(row);
                    }
                }
            }

            if (insertedRows.Count > 0)
            {
                await AppendHourlyRollupsAsync(connection, transaction, insertedRows, snapshot.CapturedAt, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (_lastPruneAt == DateTimeOffset.MinValue ||
                snapshot.CapturedAt - _lastPruneAt >= TimeSpan.FromMinutes(2) ||
                snapshot.CapturedAt < _lastPruneAt)
            {
                await PruneAsync(connection, transaction, snapshot.CapturedAt, cancellationToken)
                    .ConfigureAwait(false);
                _lastPruneAt = snapshot.CapturedAt;
            }
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _lastPersistedAt = snapshot.CapturedAt;
            return new TelemetryHistoryWriteResult(true, rows.Length);
        }
        catch (Exception exception) when (IsDatabaseCorruption(exception))
        {
            var recovery = await RecoverCorruptDatabaseAsync(cancellationToken).ConfigureAwait(false);
            return new TelemetryHistoryWriteResult(
                false,
                0,
                recovery.Rebuilt
                    ? "History database was isolated and rebuilt after corruption."
                    : recovery.Diagnostic);
        }
        catch (Exception exception) when (exception is SqliteException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            return new TelemetryHistoryWriteResult(
                false,
                0,
                $"History database write failed ({exception.GetType().Name}).");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<TelemetryHistoryPoint>> ReadSeriesAsync(
        string sensorId,
        DateTimeOffset from,
        DateTimeOffset to,
        int maximumPoints = 2_000,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sensorId);
        if (to < from)
        {
            throw new ArgumentException("The end of the range cannot precede its start.", nameof(to));
        }

        maximumPoints = Math.Clamp(maximumPoints, 1, 10_000);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            await using var connection = CreateConnection(readOnly: true);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            var rangeMilliseconds = Math.Max(1L, to.ToUnixTimeMilliseconds() - from.ToUnixTimeMilliseconds() + 1L);
            var bucketWidth = Math.Max(1L, (long)Math.Ceiling(rangeMilliseconds / (double)maximumPoints));
            var useHourlyRollups = to - from > RawRetention;
            command.CommandText = useHourlyRollups
                ?
                """
                SELECT MIN(hour_ms), SUM(total_value) / SUM(sample_count), MIN(minimum_value), MAX(maximum_value), MAX(quality)
                FROM sensor_hourly_rollups
                WHERE sensor_id = $sensor AND hour_ms BETWEEN $from AND $to
                GROUP BY ((hour_ms - $from) / $bucketWidth)
                ORDER BY MIN(hour_ms);
                """
                :
                """
                SELECT MIN(captured_at_ms), AVG(value), MIN(value), MAX(value), MAX(quality)
                FROM sensor_readings
                WHERE sensor_id = $sensor AND captured_at_ms BETWEEN $from AND $to
                GROUP BY ((captured_at_ms - $from) / $bucketWidth)
                ORDER BY MIN(captured_at_ms);
                """;
            command.Parameters.AddWithValue("$sensor", sensorId);
            command.Parameters.AddWithValue("$from", from.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$to", to.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$bucketWidth", bucketWidth);
            var points = new List<TelemetryHistoryPoint>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                points.Add(new TelemetryHistoryPoint(
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)),
                    reader.GetDouble(1),
                    (SensorQuality)reader.GetInt32(4),
                    reader.GetDouble(2),
                    reader.GetDouble(3)));
            }

            return points;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TelemetryHistoryStatistics> GetStatisticsAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            await using var connection = CreateConnection(readOnly: true);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            // ReadingCount deliberately reports physical raw rows only. Aggregates are a
            // visualization/export tier and overlap the retained raw window by design; adding
            // them here would double-count data and mislead diagnostics.
            command.CommandText =
                "SELECT COUNT(*), MIN(captured_at_ms), MAX(captured_at_ms) FROM sensor_readings;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            var count = reader.GetInt64(0);
            DateTimeOffset? oldest = reader.IsDBNull(1)
                ? null
                : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1));
            DateTimeOffset? newest = reader.IsDBNull(2)
                ? null
                : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2));
            var size = File.Exists(_filePath) ? new FileInfo(_filePath).Length : 0;
            return new TelemetryHistoryStatistics(count, oldest, newest, size);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AppendAlertEventAsync(
        TelemetryAlertEvent alertEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(alertEvent);
        if (alertEvent.Severity.Length is < 1 or > 16 ||
            alertEvent.Message.Length is < 1 or > TelemetryAlertEvent.MaximumMessageLength ||
            alertEvent.SensorId?.Length > 256)
        {
            throw new ArgumentException("Alert event text exceeds the storage boundary.", nameof(alertEvent));
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO alert_events (captured_at_ms, severity, message, sensor_id)
                VALUES ($captured, $severity, $message, $sensor);
                DELETE FROM alert_events WHERE captured_at_ms < $cutoff;
                DELETE FROM alert_events WHERE id IN (
                    SELECT id FROM alert_events ORDER BY captured_at_ms, id
                    LIMIT MAX((SELECT COUNT(*) FROM alert_events) - 1000, 0)
                );
                """;
            command.Parameters.AddWithValue("$captured", alertEvent.CapturedAt.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$severity", alertEvent.Severity);
            command.Parameters.AddWithValue("$message", alertEvent.Message);
            command.Parameters.AddWithValue("$sensor", (object?)alertEvent.SensorId ?? DBNull.Value);
            command.Parameters.AddWithValue("$cutoff", (alertEvent.CapturedAt - Retention).ToUnixTimeMilliseconds());
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<TelemetryAlertEvent>> ReadAlertEventsAsync(
        int maximumEvents = 100,
        CancellationToken cancellationToken = default,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null)
    {
        maximumEvents = Math.Clamp(maximumEvents, 1, 1000);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            await using var connection = CreateConnection(readOnly: true);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT captured_at_ms, severity, message, sensor_id
                FROM alert_events
                WHERE captured_at_ms BETWEEN $from AND $to
                ORDER BY captured_at_ms DESC, id DESC
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$limit", maximumEvents);
            command.Parameters.AddWithValue("$from", from?.ToUnixTimeMilliseconds() ?? long.MinValue);
            command.Parameters.AddWithValue("$to", to?.ToUnixTimeMilliseconds() ?? long.MaxValue);
            var events = new List<TelemetryAlertEvent>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                events.Add(new TelemetryAlertEvent(
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3)));
            }

            return events;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<TelemetryHistorySensorInfo>> ListSensorsAsync(
        int maximumSensors = 512,
        CancellationToken cancellationToken = default)
    {
        maximumSensors = Math.Clamp(maximumSensors, 1, 2_000);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            await using var connection = CreateConnection(readOnly: true);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT sensor_id, MAX(sensor_name), MAX(device_name), MAX(unit), MAX(sampled_at_ms)
                FROM (
                    SELECT sensor_id, sensor_name, device_name, unit, captured_at_ms AS sampled_at_ms
                    FROM sensor_readings
                    UNION ALL
                    SELECT sensor_id, sensor_name, device_name, unit, hour_ms AS sampled_at_ms
                    FROM sensor_hourly_rollups
                )
                GROUP BY sensor_id
                ORDER BY MAX(sampled_at_ms) DESC, MAX(device_name), MAX(sensor_name)
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$limit", maximumSensors);
            var sensors = new List<TelemetryHistorySensorInfo>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                sensors.Add(new TelemetryHistorySensorInfo(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    (SensorUnit)reader.GetInt32(3),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4))));
            }

            return sensors;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TelemetryHistoryRangeExportResult> ExportRangeCsvAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        if (to < from)
        {
            throw new ArgumentException("The end of the range cannot precede its start.", nameof(to));
        }

        outputDirectory ??= GetDefaultExportDirectory();
        Directory.CreateDirectory(outputDirectory);
        var fileName = $"hardware-history-{from:yyyyMMdd-HHmm}-{to:yyyyMMdd-HHmm}.csv";
        var outputPath = Path.Combine(outputDirectory, fileName);
        var temporaryPath = outputPath + ".tmp";
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            await using var connection = CreateConnection(readOnly: true);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            var useHourlyRollups = to - from > RawRetention;
            var aggregation = useHourlyRollups ? "hourly-average" : "raw-sample";
            command.CommandText = useHourlyRollups
                ?
                """
                SELECT hour_ms, sensor_id, sensor_name, device_name, total_value / sample_count, minimum_value, maximum_value, quality, unit
                FROM sensor_hourly_rollups
                WHERE hour_ms BETWEEN $from AND $to
                ORDER BY hour_ms, sensor_id;
                """
                :
                """
                SELECT captured_at_ms, sensor_id, sensor_name, device_name, value, value, value, quality, unit
                FROM sensor_readings
                WHERE captured_at_ms BETWEEN $from AND $to
                ORDER BY captured_at_ms, sensor_id;
                """;
            command.Parameters.AddWithValue("$from", from.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$to", to.ToUnixTimeMilliseconds());
            var count = 0;
            try
            {
                await using var stream = new FileStream(
                    temporaryPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    65_536,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                await writer.WriteLineAsync(
                    "captured_at,sensor_id,sensor_name,device_name,value,minimum,maximum,quality,unit,aggregation")
                    .ConfigureAwait(false);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var line = string.Join(
                        ',',
                        EscapeCsv(DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)).ToString("O", CultureInfo.InvariantCulture)),
                        EscapeCsv(reader.GetString(1)),
                        EscapeCsv(reader.GetString(2)),
                        EscapeCsv(reader.GetString(3)),
                        reader.GetDouble(4).ToString("R", CultureInfo.InvariantCulture),
                        reader.GetDouble(5).ToString("R", CultureInfo.InvariantCulture),
                        reader.GetDouble(6).ToString("R", CultureInfo.InvariantCulture),
                        EscapeCsv(((SensorQuality)reader.GetInt32(7)).ToString()),
                        EscapeCsv(((SensorUnit)reader.GetInt32(8)).ToString()),
                        aggregation);
                    await writer.WriteLineAsync(line).ConfigureAwait(false);
                    count++;
                }
            }
            catch
            {
                TryDelete(temporaryPath);
                throw;
            }

            File.Move(temporaryPath, outputPath, overwrite: true);
            return new TelemetryHistoryRangeExportResult(outputPath, count, from, to);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        try
        {
            await InitializeCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsDatabaseCorruption(exception))
        {
            await RecoverCorruptDatabaseAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task InitializeCoreAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new IOException("The history database path has no parent directory.");
        }

        Directory.CreateDirectory(directory);
        if (File.Exists(_filePath) && new FileInfo(_filePath).Length > 0)
        {
            await CheckIntegrityCoreAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=NORMAL;
            PRAGMA auto_vacuum=INCREMENTAL;
            PRAGMA busy_timeout=3000;
            PRAGMA max_page_count=65536;
            CREATE TABLE IF NOT EXISTS sensor_readings (
                captured_at_ms INTEGER NOT NULL,
                sensor_id TEXT NOT NULL,
                value REAL NOT NULL,
                quality INTEGER NOT NULL,
                unit INTEGER NOT NULL,
                sensor_name TEXT NOT NULL,
                device_name TEXT NOT NULL,
                PRIMARY KEY (captured_at_ms, sensor_id)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS ix_sensor_readings_sensor_time
                ON sensor_readings(sensor_id, captured_at_ms);
            CREATE TABLE IF NOT EXISTS sensor_hourly_rollups (
                hour_ms INTEGER NOT NULL,
                sensor_id TEXT NOT NULL,
                total_value REAL NOT NULL,
                sample_count INTEGER NOT NULL,
                minimum_value REAL NOT NULL,
                maximum_value REAL NOT NULL,
                last_value REAL NOT NULL,
                quality INTEGER NOT NULL,
                unit INTEGER NOT NULL,
                sensor_name TEXT NOT NULL,
                device_name TEXT NOT NULL,
                PRIMARY KEY (hour_ms, sensor_id)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS ix_sensor_hourly_rollups_sensor_time
                ON sensor_hourly_rollups(sensor_id, hour_ms);
            CREATE TABLE IF NOT EXISTS alert_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                captured_at_ms INTEGER NOT NULL,
                severity TEXT NOT NULL,
                message TEXT NOT NULL,
                sensor_id TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_alert_events_time ON alert_events(captured_at_ms);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await BackfillHourlyRollupsAsync(connection, cancellationToken).ConfigureAwait(false);
        await using var latestCommand = connection.CreateCommand();
        latestCommand.CommandText = "SELECT MAX(captured_at_ms) FROM sensor_readings;";
        var latest = await latestCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (latest is long milliseconds)
        {
            _lastPersistedAt = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        }

        _initialized = true;
    }

    private static async Task BackfillHourlyRollupsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        // Fast path: once hourly rollups exist (maintained incrementally on every write),
        // skip the legacy one-time backfill scan on startup so large databases open instantly.
        await using (var existsCommand = connection.CreateCommand())
        {
            existsCommand.CommandText = "SELECT 1 FROM sensor_hourly_rollups LIMIT 1;";
            if (await existsCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null)
            {
                return;
            }
        }

        // Legacy one-time migration using a PRIMARY KEY join on (max_captured_at_ms, sensor_id)
        // instead of an O(N^2) non-SARGable correlated subquery.
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            WITH buckets AS (
                SELECT
                    (r.captured_at_ms / 3600000) * 3600000 AS hour_ms,
                    r.sensor_id,
                    SUM(r.value) AS total_value,
                    COUNT(*) AS sample_count,
                    MIN(r.value) AS minimum_value,
                    MAX(r.value) AS maximum_value,
                    MAX(r.captured_at_ms) AS max_captured_at_ms,
                    MAX(r.quality) AS quality,
                    MAX(r.unit) AS unit,
                    MAX(r.sensor_name) AS sensor_name,
                    MAX(r.device_name) AS device_name
                FROM sensor_readings AS r
                GROUP BY (r.captured_at_ms / 3600000) * 3600000, r.sensor_id
            )
            INSERT OR IGNORE INTO sensor_hourly_rollups
                (hour_ms, sensor_id, total_value, sample_count, minimum_value, maximum_value, last_value, quality, unit, sensor_name, device_name)
            SELECT
                b.hour_ms,
                b.sensor_id,
                b.total_value,
                b.sample_count,
                b.minimum_value,
                b.maximum_value,
                latest.value,
                b.quality,
                b.unit,
                b.sensor_name,
                b.device_name
            FROM buckets AS b
            JOIN sensor_readings AS latest
              ON latest.captured_at_ms = b.max_captured_at_ms
             AND latest.sensor_id = b.sensor_id;
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task CheckIntegrityCoreAsync(CancellationToken cancellationToken) =>
        CheckIntegrityAtPathAsync(_filePath, cancellationToken);

    private static async Task CheckIntegrityAtPathAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
        {
            return;
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check(1);";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (!string.Equals(result as string, "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new TelemetryHistoryCorruptionException(
                result as string ?? "SQLite quick_check returned no result.");
        }
    }

    private async Task<TelemetryHistoryMaintenanceResult> RecoverCorruptDatabaseAsync(
        CancellationToken cancellationToken)
    {
        _initialized = false;
        _lastPersistedAt = null;
        var preservedPath = PreserveDatabaseFamily("corrupt");
        await InitializeCoreAsync(cancellationToken).ConfigureAwait(false);
        var result = new TelemetryHistoryMaintenanceResult(
            true,
            true,
            preservedPath,
            preservedPath is null
                ? "History database was rebuilt."
                : $"Corrupt history database was preserved at {preservedPath} and rebuilt.");
        Interlocked.Exchange(ref _pendingRecovery, result);
        return result;
    }

    private string? PreserveDatabaseFamily(string reason)
    {
        if (!File.Exists(_filePath))
        {
            if (!File.Exists(_filePath + "-wal") && !File.Exists(_filePath + "-shm"))
            {
                return null;
            }

            var orphanPath = CreateSiblingPath(reason + "-orphan");
            MoveSidecarIfPresent(_filePath + "-wal", orphanPath + "-wal");
            MoveSidecarIfPresent(_filePath + "-shm", orphanPath + "-shm");
            return orphanPath;
        }

        var preservedPath = CreateSiblingPath(reason);
        File.Move(_filePath, preservedPath, overwrite: false);
        MoveSidecarIfPresent(_filePath + "-wal", preservedPath + "-wal");
        MoveSidecarIfPresent(_filePath + "-shm", preservedPath + "-shm");
        return preservedPath;
    }

    private string CreateSiblingPath(string purpose)
    {
        var directory = Path.GetDirectoryName(_filePath) ?? throw new IOException(
            "The history database path has no parent directory.");
        var extension = Path.GetExtension(_filePath);
        var name = Path.GetFileNameWithoutExtension(_filePath);
        var suffix = $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}";
        return Path.Combine(directory, $"{name}.{purpose}-{suffix}{extension}");
    }

    private static void MoveSidecarIfPresent(string source, string destination)
    {
        if (File.Exists(source))
        {
            File.Move(source, destination, overwrite: false);
        }
    }

    private static bool IsDatabaseCorruption(Exception exception) =>
        exception is TelemetryHistoryCorruptionException ||
        exception is SqliteException sqliteException &&
        sqliteException.SqliteErrorCode is 11 or 26;

    private async Task PruneAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DateTimeOffset capturedAt,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            DELETE FROM sensor_readings WHERE captured_at_ms < $rawCutoff;
            DELETE FROM sensor_readings
            WHERE (captured_at_ms, sensor_id) IN (
                SELECT captured_at_ms, sensor_id
                FROM sensor_readings
                ORDER BY captured_at_ms, sensor_id
                LIMIT MAX((SELECT COUNT(*) FROM sensor_readings) - $maximumRows, 0)
            );
            DELETE FROM sensor_hourly_rollups WHERE hour_ms < $cutoff;
            DELETE FROM sensor_hourly_rollups
            WHERE (hour_ms, sensor_id) IN (
                SELECT hour_ms, sensor_id
                FROM sensor_hourly_rollups
                ORDER BY hour_ms, sensor_id
                LIMIT MAX((SELECT COUNT(*) FROM sensor_hourly_rollups) - $maximumHourlyRows, 0)
            );
            PRAGMA incremental_vacuum(256);
            """;
        command.Parameters.AddWithValue("$cutoff", (capturedAt - Retention).ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$rawCutoff", (capturedAt - RawRetention).ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$maximumRows", MaximumRows);
        command.Parameters.AddWithValue("$maximumHourlyRows", MaximumHourlyRollupRows);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task AppendHourlyRollupsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<HistoryRow> rows,
        DateTimeOffset capturedAt,
        CancellationToken cancellationToken)
    {
        var hourMilliseconds = new DateTimeOffset(
            capturedAt.UtcDateTime.Year,
            capturedAt.UtcDateTime.Month,
            capturedAt.UtcDateTime.Day,
            capturedAt.UtcDateTime.Hour,
            0,
            0,
            TimeSpan.Zero).ToUnixTimeMilliseconds();
        foreach (var row in rows)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO sensor_hourly_rollups
                    (hour_ms, sensor_id, total_value, sample_count, minimum_value, maximum_value, last_value, quality, unit, sensor_name, device_name)
                VALUES
                    ($hour, $sensor, $value, 1, $value, $value, $value, $quality, $unit, $sensorName, $deviceName)
                ON CONFLICT(hour_ms, sensor_id) DO UPDATE SET
                    total_value = sensor_hourly_rollups.total_value + excluded.total_value,
                    sample_count = sensor_hourly_rollups.sample_count + 1,
                    minimum_value = MIN(sensor_hourly_rollups.minimum_value, excluded.minimum_value),
                    maximum_value = MAX(sensor_hourly_rollups.maximum_value, excluded.maximum_value),
                    last_value = excluded.last_value,
                    quality = MAX(sensor_hourly_rollups.quality, excluded.quality),
                    unit = excluded.unit,
                    sensor_name = excluded.sensor_name,
                    device_name = excluded.device_name;
                """;
            command.Parameters.AddWithValue("$hour", hourMilliseconds);
            command.Parameters.AddWithValue("$sensor", row.Sensor.Id);
            command.Parameters.AddWithValue("$value", row.Reading.Value!.Value);
            command.Parameters.AddWithValue("$quality", (int)row.Reading.Quality);
            command.Parameters.AddWithValue("$unit", (int)row.Sensor.Unit);
            command.Parameters.AddWithValue("$sensorName", row.Sensor.Name);
            command.Parameters.AddWithValue("$deviceName", row.Device.Name);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private DateTimeOffset _lastPruneAt = DateTimeOffset.MinValue;

    private SqliteConnection CreateConnection(bool readOnly = false)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _filePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 3,
        };
        return new SqliteConnection(builder.ToString());
    }

    private static string GetDefaultFilePath()
    {
        return ProductDataPaths.LocalFile("telemetry-history.db", includeSqliteSidecars: true);
    }

    private static string GetDefaultExportDirectory()
    {
        return ProductDataPaths.DocumentsExportDirectory();
    }

    private static string EscapeCsv(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) < 0
            ? value
            : string.Concat('"', value.Replace("\"", "\"\"", StringComparison.Ordinal), '"');

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preserve the original export error.
        }
    }

    private sealed record HistoryRow(
        SensorDescriptor Sensor,
        SensorReading Reading,
        HardwareDevice Device,
        bool IsPreferred);

    private sealed class TelemetryHistoryCorruptionException(string message) : IOException(message);
}

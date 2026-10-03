// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Applies provider-independent trust checks to a completed acquisition batch.
/// It never clamps, interpolates, or invents a hardware value: an impossible
/// value becomes an explicit error and an old value becomes explicitly stale.
/// </summary>
public static class TelemetrySnapshotNormalizer
{
    private static readonly TimeSpan MinimumStaleThreshold = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan FutureClockTolerance = TimeSpan.FromSeconds(5);

    public static IReadOnlyList<SensorReading> NormalizeReadings(
        IEnumerable<SensorDescriptor> sensors,
        IEnumerable<SensorReading> readings,
        DateTimeOffset capturedAt,
        TimeSpan expectedInterval)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(readings);
        if (capturedAt == DateTimeOffset.MinValue)
        {
            throw new ArgumentOutOfRangeException(nameof(capturedAt));
        }

        if (expectedInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedInterval));
        }

        var sensorMap = sensors.ToDictionary(static sensor => sensor.Id, StringComparer.Ordinal);
        var staleThreshold = TimeSpan.FromTicks(Math.Max(
            MinimumStaleThreshold.Ticks,
            expectedInterval.Ticks * 12));

        return readings
            .Select(reading => NormalizeReading(
                sensorMap.TryGetValue(reading.SensorId, out var sensor) ? sensor : null,
                reading,
                capturedAt,
                staleThreshold))
            .ToArray();
    }

    private static SensorReading NormalizeReading(
        SensorDescriptor? sensor,
        SensorReading reading,
        DateTimeOffset capturedAt,
        TimeSpan staleThreshold)
    {
        if (reading.SampledAt - capturedAt > FutureClockTolerance)
        {
            return Invalid(
                reading,
                "FUTURE_SAMPLE",
                $"Sample time is {(reading.SampledAt - capturedAt).TotalSeconds:0.###} seconds ahead of the aggregate snapshot.");
        }

        if (reading.Value is { } value && sensor is not null &&
            ((sensor.Minimum is { } minimum && value < minimum) ||
             (sensor.Maximum is { } maximum && value > maximum)))
        {
            var minimumText = sensor.Minimum?.ToString("R", CultureInfo.InvariantCulture) ?? "-inf";
            var maximumText = sensor.Maximum?.ToString("R", CultureInfo.InvariantCulture) ?? "+inf";
            return Invalid(
                reading,
                "OUT_OF_RANGE",
                $"Value {value.ToString("R", CultureInfo.InvariantCulture)} is outside [{minimumText}, {maximumText}] {sensor.Unit}.");
        }

        var age = capturedAt - reading.SampledAt;
        if (reading.Value is not null &&
            reading.Quality is SensorQuality.Good or SensorQuality.Estimated &&
            age > staleThreshold)
        {
            return new SensorReading(
                reading.SensorId,
                reading.Value,
                SensorQuality.Stale,
                reading.SampledAt,
                CombineDiagnostic(
                    $"STALE_SAMPLE: source sample is {age.TotalSeconds:0.###} seconds old; threshold is {staleThreshold.TotalSeconds:0.###} seconds.",
                    reading.Diagnostic));
        }

        return reading;
    }

    private static SensorReading Invalid(
        SensorReading reading,
        string code,
        string detail) => new(
            reading.SensorId,
            null,
            SensorQuality.Error,
            reading.SampledAt,
            CombineDiagnostic($"{code}: {detail}", reading.Diagnostic));

    private static string CombineDiagnostic(string first, string? second)
    {
        var combined = string.IsNullOrWhiteSpace(second) ? first : $"{first} Source: {second.Trim()}";
        return combined.Length <= 1_024 ? combined : combined[..1_024];
    }
}

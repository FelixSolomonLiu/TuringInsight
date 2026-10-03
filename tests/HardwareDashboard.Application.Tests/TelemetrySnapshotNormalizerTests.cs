// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class TelemetrySnapshotNormalizerTests
{
    private static readonly DateTimeOffset CapturedAt =
        new(2026, 9, 29, 1, 2, 3, TimeSpan.Zero);

    private static readonly SensorDescriptor PercentSensor = new(
        "runtime/cpu/utilization",
        "runtime/cpu",
        "CPU Total",
        SensorKind.Utilization,
        SensorUnit.Percent,
        0,
        100);

    [Fact]
    public void NormalizeReadings_PreservesValidDirectReading()
    {
        var reading = new SensorReading(
            PercentSensor.Id,
            42.5,
            SensorQuality.Good,
            CapturedAt);

        var normalized = Assert.Single(TelemetrySnapshotNormalizer.NormalizeReadings(
            [PercentSensor],
            [reading],
            CapturedAt,
            TimeSpan.FromSeconds(1)));

        Assert.Same(reading, normalized);
    }

    [Fact]
    public void NormalizeReadings_MarksOldNumericReadingStaleWithoutChangingItsValue()
    {
        var normalized = Assert.Single(TelemetrySnapshotNormalizer.NormalizeReadings(
            [PercentSensor],
            [new SensorReading(
                PercentSensor.Id,
                42.5,
                SensorQuality.Good,
                CapturedAt - TimeSpan.FromSeconds(16))],
            CapturedAt,
            TimeSpan.FromSeconds(1)));

        Assert.Equal(SensorQuality.Stale, normalized.Quality);
        Assert.Equal(42.5, normalized.Value);
        Assert.StartsWith("STALE_SAMPLE:", normalized.Diagnostic, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(100.1)]
    public void NormalizeReadings_RejectsOutOfRangeValueInsteadOfClamping(double value)
    {
        var normalized = Assert.Single(TelemetrySnapshotNormalizer.NormalizeReadings(
            [PercentSensor],
            [new SensorReading(PercentSensor.Id, value, SensorQuality.Good, CapturedAt)],
            CapturedAt,
            TimeSpan.FromSeconds(1)));

        Assert.Equal(SensorQuality.Error, normalized.Quality);
        Assert.Null(normalized.Value);
        Assert.StartsWith("OUT_OF_RANGE:", normalized.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public void NormalizeReadings_RejectsFutureSampleBeyondTolerance()
    {
        var normalized = Assert.Single(TelemetrySnapshotNormalizer.NormalizeReadings(
            [PercentSensor],
            [new SensorReading(
                PercentSensor.Id,
                42.5,
                SensorQuality.Good,
                CapturedAt + TimeSpan.FromSeconds(6))],
            CapturedAt,
            TimeSpan.FromSeconds(1)));

        Assert.Equal(SensorQuality.Error, normalized.Quality);
        Assert.Null(normalized.Value);
        Assert.StartsWith("FUTURE_SAMPLE:", normalized.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public void NormalizeReadings_UsesTwelveIntervalsForSlowSampling()
    {
        var normalized = Assert.Single(TelemetrySnapshotNormalizer.NormalizeReadings(
            [PercentSensor],
            [new SensorReading(
                PercentSensor.Id,
                42.5,
                SensorQuality.Estimated,
                CapturedAt - TimeSpan.FromSeconds(61))],
            CapturedAt,
            TimeSpan.FromSeconds(5)));

        Assert.Equal(SensorQuality.Stale, normalized.Quality);
    }
}

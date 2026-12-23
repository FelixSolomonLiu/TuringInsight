// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia.Media;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class QuickOverviewEnergyAndPreferencesTests
{
    [Fact]
    public void EnergyTracker_IntegratesTrapezoidallyAndSkipsLongGaps()
    {
        var tracker = new QuickOverviewEnergyTracker();
        var t0 = new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.FromHours(8));

        var s0 = tracker.RecordSample(t0, 20d, 10d);
        Assert.Equal(30d, s0.TotalWatts);
        Assert.Equal(0d, s0.SessionWattHours);

        // +3.6 s at avg 40 W => 40 * (3.6 / 3600) = 0.04 Wh
        var s1 = tracker.RecordSample(t0.AddSeconds(3.6), 30d, 20d);
        Assert.Equal(50d, s1.TotalWatts);
        Assert.InRange(s1.SessionWattHours, 0.03999d, 0.04001d);

        // +60 s gap (e.g. sleep/resume) must be skipped completely.
        var s2 = tracker.RecordSample(t0.AddSeconds(63.6), 60d, 40d);
        Assert.Equal(100d, s2.TotalWatts);
        Assert.InRange(s2.SessionWattHours, 0.03999d, 0.04001d);

        // Next valid +3.6 s interval at avg 100 W => +0.10 Wh => total 0.14 Wh.
        var s3 = tracker.RecordSample(t0.AddSeconds(67.2), 60d, 40d);
        Assert.InRange(s3.SessionWattHours, 0.13999d, 0.14001d);
    }

    [Fact]
    public void EnergyTracker_HandlesUnavailableReadingsWithoutFabricatingZero()
    {
        var tracker = new QuickOverviewEnergyTracker();
        var t0 = DateTimeOffset.UtcNow;

        var snap = tracker.RecordSample(t0, null, null);
        Assert.Null(snap.TotalWatts);
        Assert.Equal("-- W", QuickOverviewEnergyTracker.FormatWatts(snap.TotalWatts));

        var partial = tracker.RecordSample(t0.AddSeconds(1), 19d, null);
        Assert.Equal(19d, partial.TotalWatts);
        Assert.Equal("19 W", QuickOverviewEnergyTracker.FormatWatts(partial.TotalWatts));
    }

    [Fact]
    public void EnergyTracker_PersistsAndResetsDailyFileSafely()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"ti-energy-test-{Guid.NewGuid():N}.json");
        try
        {
            var t0 = DateTimeOffset.Now;
            var writer = new QuickOverviewEnergyTracker(tempFile);
            writer.RecordSample(t0, 36d, 0d);
            writer.RecordSample(t0.AddSeconds(1), 36d, 0d);
            writer.FlushDaily();

            var reader = new QuickOverviewEnergyTracker(tempFile);
            var loaded = reader.GetSnapshot();
            Assert.Equal(0d, loaded.SessionWattHours);
            Assert.InRange(loaded.DailyWattHours, 0.0099d, 0.0101d);

            reader.ResetDaily();
            Assert.Equal(0d, reader.GetSnapshot().DailyWattHours);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void QuickOverviewPreferences_NormalizesNewR178FieldsWithExpectedDefaults()
    {
        var defaults = QuickOverviewPreferences.Default.Normalize();
        Assert.True(defaults.TrendExpanded);
        Assert.Equal(186d, defaults.TrendHeight);
        Assert.Equal("UsedShare", defaults.MemoryTopProcessBarScale);
        Assert.Equal("Session", defaults.EnergyTrackingScope);

        var clamped = new QuickOverviewPreferences(
            TrendExpanded: false,
            TrendHeight: 999d,
            MemoryTopProcessBarScale: "Bogus",
            EnergyTrackingScope: "Unknown").Normalize();
        Assert.False(clamped.TrendExpanded);
        Assert.Equal(340d, clamped.TrendHeight);
        Assert.Equal("UsedShare", clamped.MemoryTopProcessBarScale);
        Assert.Equal("Session", clamped.EnergyTrackingScope);

        var tooSmall = new QuickOverviewPreferences(TrendHeight: 10d).Normalize();
        Assert.Equal(120d, tooSmall.TrendHeight);
    }

    [Theory]
    [InlineData("TotalShare", 8.2d)]
    [InlineData("UsedShare", 13.0d)]
    [InlineData("RelativeTop1", 92.0d)]
    public void MemoryTopItem_CalculatesBarPercentAccordingToSelectedScale(string mode, double expected)
    {
        var vm = new QuickOverviewMemoryProcessItemViewModel();
        var ranked = new RankedMemoryProcess(
            Rank: 1,
            DisplayName: "ChatGPT (11)",
            ProcessName: "ChatGPT",
            ProcessCount: 11,
            PrimaryProcessId: 100,
            Bytes: 1_300_000_000UL,
            PercentOfTotal: 8.2d,
            DetailSummary: "1.3 GiB");

        vm.UpdateFrom(ranked, barMaxPercent: 8.2d, usedMemoryBytes: 10_000_000_000d, mode, Brushes.LimeGreen, null);
        Assert.InRange(vm.PercentValue, expected - 0.1d, expected + 0.1d);
        Assert.Equal("8.2%", vm.PercentText);
    }

    [Fact]
    public void EnergyTracker_FormatsWhAndKwhCleanly()
    {
        Assert.Equal("0.018 Wh", QuickOverviewEnergyTracker.FormatEnergy(0.018d));
        Assert.Equal("1.24 Wh", QuickOverviewEnergyTracker.FormatEnergy(1.24d));
        Assert.Equal("12.5 Wh", QuickOverviewEnergyTracker.FormatEnergy(12.5d));
        Assert.Equal("1.24 kWh", QuickOverviewEnergyTracker.FormatEnergy(1240d));
    }
}

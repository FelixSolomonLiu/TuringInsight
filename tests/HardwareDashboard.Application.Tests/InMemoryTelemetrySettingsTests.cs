// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;

namespace HardwareDashboard.Application.Tests;

public sealed class InMemoryTelemetrySettingsTests
{
    [Fact]
    public void Defaults_AreOneSecondAndFiveMinutes()
    {
        var settings = new InMemoryTelemetrySettings();

        Assert.Equal(TimeSpan.FromSeconds(1), settings.SamplingInterval);
        Assert.Equal(TimeSpan.FromMinutes(5), settings.HistoryWindow);
        Assert.Equal(300, settings.HistoryCapacity);
    }

    [Theory]
    [InlineData(0.25, 5, 1_200)]
    [InlineData(0.5, 5, 600)]
    [InlineData(1, 10, 600)]
    [InlineData(2, 30, 900)]
    public void Updates_RecalculateCapacity(
        double samplingSeconds,
        int historyMinutes,
        int expectedCapacity)
    {
        var settings = new InMemoryTelemetrySettings();

        settings.SetSamplingInterval(TimeSpan.FromSeconds(samplingSeconds));
        settings.SetHistoryWindow(TimeSpan.FromMinutes(historyMinutes));

        Assert.Equal(TimeSpan.FromSeconds(samplingSeconds), settings.SamplingInterval);
        Assert.Equal(TimeSpan.FromMinutes(historyMinutes), settings.HistoryWindow);
        Assert.Equal(expectedCapacity, settings.HistoryCapacity);
    }

    [Fact]
    public void ExcessiveCapacity_IsBounded()
    {
        var settings = new InMemoryTelemetrySettings(
            TimeSpan.FromMilliseconds(200),
            TimeSpan.FromDays(1));

        Assert.Equal(10_000, settings.HistoryCapacity);
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(61)]
    public void SamplingInterval_RejectsOutOfRangeValues(double seconds)
    {
        var settings = new InMemoryTelemetrySettings();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            settings.SetSamplingInterval(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1_441)]
    public void HistoryWindow_RejectsOutOfRangeValues(double minutes)
    {
        var settings = new InMemoryTelemetrySettings();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            settings.SetHistoryWindow(TimeSpan.FromMinutes(minutes)));
    }
}

// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class SensorAlertRuleTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Normalize_RejectsInvertedAboveThresholds()
    {
        var rule = Rule(warning: 90, critical: 80);

        Assert.False(SensorAlertRule.TryNormalize(rule, out _));
    }

    [Fact]
    public void Store_SaveThenLoad_RoundTripsSafeRules()
    {
        var path = TemporaryFilePath();
        try
        {
            var store = new SensorAlertRuleStore(path);
            var save = store.Save(new SensorAlertRuleSet(1, [Rule()]));
            var load = store.Load();

            Assert.True(save.Saved, save.Diagnostic);
            Assert.True(load.LoadedFromDisk, load.Diagnostic);
            var rule = Assert.Single(load.RuleSet.Rules);
            Assert.Equal("CPU Package", rule.DisplayName);
            Assert.Equal(5, rule.DurationSeconds);
        }
        finally
        {
            DeleteTemporaryDirectory(path);
        }
    }

    [Fact]
    public void Evaluator_AppliesDurationAndRecoveryHysteresis()
    {
        var evaluator = new SensorAlertEvaluator();
        var rule = Rule(duration: 5, hysteresis: 2);

        Assert.Empty(evaluator.Evaluate(Snapshot(85, FixedNow), [rule], FixedNow).ActiveAlerts);
        var warning = evaluator.Evaluate(
            Snapshot(85, FixedNow.AddSeconds(5)),
            [rule],
            FixedNow.AddSeconds(5));
        Assert.Equal(SensorAlertSeverity.Warning, Assert.Single(warning.ActiveAlerts).Severity);

        var held = evaluator.Evaluate(
            Snapshot(79, FixedNow.AddSeconds(6)),
            [rule],
            FixedNow.AddSeconds(6));
        Assert.Equal(SensorAlertSeverity.Warning, Assert.Single(held.ActiveAlerts).Severity);

        Assert.Single(evaluator.Evaluate(
            Snapshot(77, FixedNow.AddSeconds(7)),
            [rule],
            FixedNow.AddSeconds(7)).ActiveAlerts);
        var recovered = evaluator.Evaluate(
            Snapshot(77, FixedNow.AddSeconds(12)),
            [rule],
            FixedNow.AddSeconds(12));
        Assert.Empty(recovered.ActiveAlerts);
        Assert.Equal(SensorAlertSeverity.None, Assert.Single(recovered.Transitions).CurrentSeverity);
    }

    [Fact]
    public void Evaluator_SupportsBelowDirectionForFanStopRules()
    {
        var evaluator = new SensorAlertEvaluator();
        var rule = Rule(
            direction: SensorAlertDirection.Below,
            warning: 500,
            critical: 100,
            duration: 0,
            hysteresis: 50,
            unit: SensorUnit.RevolutionsPerMinute);

        var result = evaluator.Evaluate(Snapshot(0, FixedNow), [rule], FixedNow);

        Assert.Equal(SensorAlertSeverity.Critical, Assert.Single(result.ActiveAlerts).Severity);
    }

    [Fact]
    public void Evaluator_MuteSuppressesActiveAlertAndAcknowledgeMarksIt()
    {
        var evaluator = new SensorAlertEvaluator();
        var rule = Rule(duration: 0);
        evaluator.Evaluate(Snapshot(95, FixedNow), [rule], FixedNow);
        evaluator.AcknowledgeAll();

        var acknowledged = evaluator.Evaluate(
            Snapshot(95, FixedNow.AddSeconds(1)),
            [rule],
            FixedNow.AddSeconds(1));
        Assert.True(Assert.Single(acknowledged.ActiveAlerts).IsAcknowledged);

        var muted = evaluator.Evaluate(
            Snapshot(95, FixedNow.AddSeconds(2)),
            [rule with { MutedUntil = FixedNow.AddHours(1) }],
            FixedNow.AddSeconds(2));
        Assert.Empty(muted.ActiveAlerts);
    }

    [Fact]
    public void Evaluator_RecoveryTransition_RemembersAcknowledgement()
    {
        var evaluator = new SensorAlertEvaluator();
        var rule = Rule(duration: 0);
        evaluator.Evaluate(Snapshot(95, FixedNow), [rule], FixedNow);
        evaluator.AcknowledgeAll();

        var recovered = evaluator.Evaluate(
            Snapshot(70, FixedNow.AddSeconds(1)),
            [rule],
            FixedNow.AddSeconds(1));

        Assert.True(Assert.Single(recovered.Transitions).PreviousWasAcknowledged);
    }

    private static SensorAlertRule Rule(
        SensorAlertDirection direction = SensorAlertDirection.Above,
        double warning = 80,
        double critical = 90,
        int duration = 5,
        double hysteresis = 2,
        SensorUnit unit = SensorUnit.Celsius) => new(
            "provider/cpu/value",
            "CPU Package",
            unit,
            direction,
            warning,
            critical,
            duration,
            hysteresis,
            true);

    private static HardwareSnapshot Snapshot(double value, DateTimeOffset capturedAt)
    {
        var provider = new ProviderStatus("provider", "Provider", ProviderHealth.Healthy);
        var device = new HardwareDevice(
            "provider/cpu",
            provider.ProviderId,
            "Processor",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Telemetry);
        var sensor = new SensorDescriptor(
            "provider/cpu/value",
            device.Id,
            "Value",
            SensorKind.Temperature,
            SensorUnit.Celsius);
        return new HardwareSnapshot(
            capturedAt.ToUnixTimeSeconds(),
            capturedAt,
            [device],
            [sensor],
            [new SensorReading(sensor.Id, value, SensorQuality.Good, capturedAt)],
            [provider]);
    }

    private static string TemporaryFilePath() => Path.Combine(
        Path.GetTempPath(),
        "HardwareDashboard.Tests",
        Guid.NewGuid().ToString("N"),
        "alert-rules.json");

    private static void DeleteTemporaryDirectory(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (directory is not null && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

using HardwareDashboard.UI.ViewModels;
using Xunit;

namespace HardwareDashboard.Application.Tests;

public sealed class AlertEventItemViewModelTests
{
    [Fact]
    public void MergeRecent_CollapsesStoredCopyAndPreservesNewerLiveEventsAndDistinctSensors()
    {
        var storedAt = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000);
        var message = new string('a', 520);
        var live = new AlertEventItemViewModel("22:13:20", "WARNING", message, storedAt.AddTicks(1), "cpu");
        var stored = new AlertEventItemViewModel("11-14 22:13:20", "WARNING", message[..512], storedAt, "cpu");
        var otherSensor = stored with { SensorId = "gpu" };
        var older = stored with { CapturedAt = storedAt.AddMilliseconds(-1) };
        var newer = live with { CapturedAt = storedAt.AddMilliseconds(1) };

        var merged = AlertEventItemViewModel.MergeRecent([newer, live], [stored, otherSensor, older], 4);

        Assert.Equal(new[] { newer, live, otherSensor, older }, merged);
    }
}

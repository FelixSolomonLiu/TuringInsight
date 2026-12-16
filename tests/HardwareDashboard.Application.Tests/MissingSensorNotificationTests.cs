using HardwareDashboard.TestSupport;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class MissingSensorNotificationTests
{
    [Fact]
    public void MissingReading_DoesNotAnnounceARecoveredHardwareAlert()
    {
        var vm = PresentationViewModelFixture.Create();
        PresentationViewModelFixture.Set(vm, "_desktopNotificationsEnabled", true);
        var notifications = new List<DesktopAlertNotification>();
        vm.AlertNotificationRequested += (_, notification) => notifications.Add(notification);
        var transition = new SensorAlertTransition("test/load", "Load", SensorAlertSeverity.Critical,
            SensorAlertSeverity.None, double.NaN, DateTimeOffset.UtcNow);
        PresentationViewModelFixture.Invoke(vm, "RaiseDesktopAlertNotification", transition);
        Assert.Empty(notifications);
    }

    [Fact]
    public void MissingReading_HistoryExplainsPausedEvaluationInsteadOfRecovery()
    {
        var vm = PresentationViewModelFixture.Create();
        var transition = new SensorAlertTransition("test/load", "Load", SensorAlertSeverity.Critical,
            SensorAlertSeverity.None, double.NaN, DateTimeOffset.UtcNow);
        var message = (string)PresentationViewModelFixture.Invoke(vm, "FormatCustomAlertTransition", transition)!;
        Assert.Contains("已暂停", message);
        Assert.DoesNotContain("已恢复", message);
    }

    [Fact]
    public void FiniteRecovery_StillAnnouncesRecovery()
    {
        var vm = PresentationViewModelFixture.Create();
        PresentationViewModelFixture.Set(vm, "_desktopNotificationsEnabled", true);
        var notifications = new List<DesktopAlertNotification>();
        vm.AlertNotificationRequested += (_, notification) => notifications.Add(notification);
        var transition = new SensorAlertTransition("test/load", "Load", SensorAlertSeverity.Critical,
            SensorAlertSeverity.None, 40, DateTimeOffset.UtcNow);
        PresentationViewModelFixture.Invoke(vm, "RaiseDesktopAlertNotification", transition);
        Assert.True(Assert.Single(notifications).IsRecovery);
    }
}

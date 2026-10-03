// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class DesktopNotificationGateTests
{
    [Fact]
    public void DuplicateWithinCooldown_IsRejected()
    {
        var gate = new DesktopNotificationGate(TimeSpan.FromMinutes(1));
        var now = DateTimeOffset.Parse("2026-09-02T10:00:00Z");
        var notification = CreateNotification(DesktopAlertNotificationSeverity.Warning, false, now);

        Assert.True(gate.TryAccept(notification, now));
        Assert.False(gate.TryAccept(notification, now.AddSeconds(59)));
        Assert.True(gate.TryAccept(notification, now.AddMinutes(1)));
    }

    [Fact]
    public void EscalationAndRecovery_AreDistinctNotifications()
    {
        var gate = new DesktopNotificationGate(TimeSpan.FromMinutes(1));
        var now = DateTimeOffset.Parse("2026-09-02T10:00:00Z");

        Assert.True(gate.TryAccept(
            CreateNotification(DesktopAlertNotificationSeverity.Warning, false, now),
            now));
        Assert.True(gate.TryAccept(
            CreateNotification(DesktopAlertNotificationSeverity.Critical, false, now),
            now.AddSeconds(1)));
        Assert.True(gate.TryAccept(
            CreateNotification(DesktopAlertNotificationSeverity.Information, true, now),
            now.AddSeconds(2)));
    }

    [Fact]
    public void NegativeCooldown_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new DesktopNotificationGate(TimeSpan.FromSeconds(-1)));
    }

    private static DesktopAlertNotification CreateNotification(
        DesktopAlertNotificationSeverity severity,
        bool isRecovery,
        DateTimeOffset capturedAt) => new(
            "sensor/0",
            "Hardware alert",
            "Sensor state changed.",
            severity,
            capturedAt,
            isRecovery);
}

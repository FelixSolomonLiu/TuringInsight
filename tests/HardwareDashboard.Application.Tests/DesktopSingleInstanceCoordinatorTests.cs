// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class DesktopSingleInstanceCoordinatorTests
{
    [Fact]
    public async Task SecondaryLaunch_ActivatesPrimaryAndDoesNotAcquireLease()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var instanceId = $"HardwareDashboard.Test.{Guid.NewGuid():N}";
        using var primary = DesktopSingleInstanceCoordinator.AcquireOrActivateExisting(instanceId);
        Assert.True(primary.IsPrimaryInstance);

        var activationReceived = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        primary.StartActivationListener(() => activationReceived.TrySetResult());

        using var secondary = DesktopSingleInstanceCoordinator.AcquireOrActivateExisting(
            instanceId,
            TimeSpan.FromSeconds(3));

        Assert.False(secondary.IsPrimaryInstance);
        Assert.True(secondary.ExistingInstanceActivationRequested);
        await activationReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad/name")]
    [InlineData("bad\\name")]
    public void InvalidInstanceId_IsRejected(string instanceId)
    {
        Assert.Throws<ArgumentException>(
            () => DesktopSingleInstanceCoordinator.AcquireOrActivateExisting(instanceId));
    }
}

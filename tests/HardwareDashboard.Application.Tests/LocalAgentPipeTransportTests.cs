using System.IO.Pipes;
using HardwareDashboard.Application;

namespace HardwareDashboard.Application.Tests;

public sealed class LocalAgentPipeTransportTests
{
    [Fact]
    public async Task ServerAndClient_ExchangeReadOnlySnapshot()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var pipeName = $"HardwareDashboard.Test.{Guid.NewGuid():N}";
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var coordinator = new SamplingCoordinator([new SimulatedHardwareProvider(seed: 7)]);
        var server = new LocalAgentPipeServer(pipeName);
        var serverTask = server.RunAsync(token => coordinator.StreamAsync(token), cancellation.Token);

        await using var client = new LocalAgentPipeClient(pipeName, "HardwareDashboard.Test");
        var snapshot = await client.ReadSnapshotAsync(cancellation.Token);

        Assert.Equal(0, snapshot.Sequence);
        Assert.NotEmpty(snapshot.Devices);
        Assert.NotEmpty(snapshot.Sensors);
        Assert.Single(snapshot.Providers);
        Assert.DoesNotContain(
            snapshot.Devices,
            static device => device.Capabilities.HasFlag(HardwareDashboard.Domain.HardwareCapability.FanControl));

        cancellation.Cancel();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Client_WhenAgentIsUnavailable_ReportsRecoverableIoFailure()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        await using var client = new LocalAgentPipeClient($"HardwareDashboard.Missing.{Guid.NewGuid():N}");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var exception = await Assert.ThrowsAsync<IOException>(
            async () => await client.ReadSnapshotAsync(cancellation.Token));

        Assert.Contains("local Agent", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Server_WhenClientDoesNotCompleteHello_ContinuesServingNextClient()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var pipeName = $"HardwareDashboard.Timeout.{Guid.NewGuid():N}";
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var coordinator = new SamplingCoordinator([new SimulatedHardwareProvider(seed: 11)]);
        var server = new LocalAgentPipeServer(
            pipeName,
            handshakeTimeout: TimeSpan.FromMilliseconds(150));
        var serverTask = server.RunAsync(token => coordinator.StreamAsync(token), cancellation.Token);

        try
        {
            await using (var incompleteClient = new NamedPipeClientStream(
                             ".",
                             pipeName,
                             PipeDirection.InOut,
                             PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await incompleteClient.ConnectAsync(cancellation.Token);
                await Task.Delay(TimeSpan.FromMilliseconds(400), cancellation.Token);
            }

            Assert.False(serverTask.IsCompleted);
            await using var healthyClient = new LocalAgentPipeClient(pipeName, "HardwareDashboard.Test");
            var snapshot = await healthyClient.ReadSnapshotAsync(cancellation.Token);

            Assert.Equal(0, snapshot.Sequence);
            Assert.NotEmpty(snapshot.Sensors);
        }
        finally
        {
            cancellation.Cancel();
            await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}

using System.IO.Pipes;
using HardwareDashboard.Application;
using HardwareDashboard.Contracts;

namespace HardwareDashboard.Application.Tests;

public sealed class LocalAgentPipeTransportTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Client_RejectsStaleTimestampOrRepeatedSequence(bool repeatSequence)
    {
        var name = $"HardwareDashboard.Freshness.{Guid.NewGuid():N}";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var peer = new NamedPipeServerStream(
            name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client = new LocalAgentPipeClient(name);
        var reading = client.ReadSnapshotAsync(deadline.Token).AsTask();
        await peer.WaitForConnectionAsync(deadline.Token);
        await AgentPipeFrameCodec.ReadAsync<AgentPipeHelloDto>(peer, deadline.Token);
        await AgentPipeFrameCodec.WriteAsync(
            peer, new AgentPipeWelcomeDto(HardwareProtocol.Current, "test", true, DateTimeOffset.UtcNow), deadline.Token);

        var sample = (await new SamplingCoordinator([new SimulatedHardwareProvider()])
            .CaptureOnceAsync(deadline.Token)).ToDto();
        if (repeatSequence)
        {
            await AgentPipeFrameCodec.WriteAsync(peer, sample, deadline.Token);
            await reading;
            reading = client.ReadSnapshotAsync(deadline.Token).AsTask();
        }
        else
        {
            sample = sample with { CapturedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1) };
        }

        await AgentPipeFrameCodec.WriteAsync(peer, sample, deadline.Token);
        var failure = await Assert.ThrowsAsync<IOException>(() => reading);
        Assert.IsType<InvalidDataException>(failure.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Client_WhenPeerStopsSending_ReportsIoFailureBeforeCallerCancellation(bool sendWelcome)
    {
        var pipeName = $"HardwareDashboard.Stalled.{Guid.NewGuid():N}";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(7));
        var coordinator = new SamplingCoordinator([new SimulatedHardwareProvider(seed: 7)]);
        await using var client = new LocalAgentPipeClient(pipeName, snapshotTimeout: TimeSpan.FromMilliseconds(750));

        await using (var stalledPeer = new NamedPipeServerStream(
                         pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            var read = client.ReadSnapshotAsync(deadline.Token).AsTask();
            await stalledPeer.WaitForConnectionAsync(deadline.Token);
            await AgentPipeFrameCodec.ReadAsync<AgentPipeHelloDto>(stalledPeer, deadline.Token);
            if (sendWelcome)
            {
                await AgentPipeFrameCodec.WriteAsync(
                    stalledPeer,
                    new AgentPipeWelcomeDto(HardwareProtocol.Current, "test", true, DateTimeOffset.UtcNow),
                    deadline.Token);
            }

            var error = await Assert.ThrowsAsync<IOException>(() => read);
            Assert.False(deadline.IsCancellationRequested);
            Assert.IsType<TimeoutException>(error.InnerException);
        }

        using var retryDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var healthyPeer = new NamedPipeServerStream(
            pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var retriedRead = client.ReadSnapshotAsync(retryDeadline.Token).AsTask();
        await healthyPeer.WaitForConnectionAsync(retryDeadline.Token);
        await AgentPipeFrameCodec.ReadAsync<AgentPipeHelloDto>(healthyPeer, retryDeadline.Token);
        await AgentPipeFrameCodec.WriteAsync(
            healthyPeer,
            new AgentPipeWelcomeDto(HardwareProtocol.Current, "test", true, DateTimeOffset.UtcNow),
            retryDeadline.Token);
        var expected = await coordinator.CaptureOnceAsync(retryDeadline.Token);
        await AgentPipeFrameCodec.WriteAsync(healthyPeer, expected.ToDto(), retryDeadline.Token);

        Assert.Equal(expected.CapturedAt, (await retriedRead).CapturedAt);
    }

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

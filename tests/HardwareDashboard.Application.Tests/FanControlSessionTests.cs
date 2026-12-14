using System.Text.Json;
using HardwareDashboard.Application.FanControl;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class FanControlSessionTests
{
    [Fact]
    public void PartialSupplementalFailureDoesNotShowAHealthyCollectionLight()
    {
        Assert.Equal("Degraded", CollectionStatus.Evaluate([
            new("runtime-system", "OS", ProviderHealth.Healthy),
            new("lhm-runtime", "LHM", ProviderHealth.Degraded),
        ]));
        Assert.Equal("Healthy", CollectionStatus.Evaluate([
            new("runtime-system", "OS", ProviderHealth.Healthy),
            new(HardwareDashboard.Application.RuntimeLenovoLegionTelemetryProvider.ProviderId, "Lenovo", ProviderHealth.Unavailable, "InvalidClass"),
        ]));
        Assert.Equal("Error", CollectionStatus.Evaluate([new("runtime-system", "OS", ProviderHealth.Unavailable)]));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0)]
    [InlineData(39)]
    [InlineData(101)]
    public void InvalidOutputsAreRejected(double duty) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => FanControlPolicy.ValidateTarget(Channel() with { Verified = true }, duty));

    [Fact]
    public void MissingTemperatureOrUnverifiedChannelCannotWrite()
    {
        Assert.Throws<InvalidOperationException>(() => FanControlPolicy.ValidateTarget(Channel(), 60));
        Assert.Throws<InvalidOperationException>(() => FanControlPolicy.ValidateTarget(Channel() with { Verified = true, Temperature = null }, 60));
        Assert.Throws<InvalidOperationException>(() => FanControlPolicy.ValidateTarget(Channel() with { Verified = true, Rpm = 0 }, 60));
    }

    [Fact]
    public async Task SuccessfulValidationRestoresBeforeEnablingApply()
    {
        var backend = new Backend();
        var guardian = new Guard();
        using var session = new FanControlSession(backend, _ => guardian, (_, _) => Task.CompletedTask);
        Assert.False((await Execute(session, new("apply", "gpu", Duty: 60))).Success);
        var result = await Execute(session, new("validate", "gpu"));
        Assert.True(result.Success, result.Message);
        Assert.True(result.Channels.Single().Verified);
        Assert.Equal("Automatic", backend.State.Mode);
        Assert.True(guardian.Released);
        Assert.True((await Execute(session, new("apply", "gpu", Duty: 65))).Success);
        backend.State = backend.State with { Duty = 90 }; // another writer, or lost control
        session.Tick();
        Assert.Equal("Automatic", backend.State.Mode);
    }

    [Fact]
    public async Task FailedResponseKeepsChannelLockedAndRestoresAutomatic()
    {
        var backend = new Backend { Responds = false };
        using var session = new FanControlSession(backend, _ => new Guard(), (_, _) => Task.CompletedTask);
        var result = await Execute(session, new("validate", "gpu"));
        Assert.False(result.Success);
        Assert.False(result.Channels.Single().Verified);
        Assert.Equal("Automatic", backend.State.Mode);
        Assert.Equal(1, backend.Restores);
    }

    [Fact]
    public async Task GuardianFailurePreventsAnyHardwareWrite()
    {
        var backend = new Backend();
        using var session = new FanControlSession(backend, _ => throw new IOException("guardian unavailable"));
        Assert.False((await Execute(session, new("validate", "gpu"))).Success);
        Assert.Equal(0, backend.Writes);
    }

    [Fact]
    public async Task AllowedMinimumCannotFallBelowTheKnownRunningFirmwareBaseline()
    {
        var backend = new Backend { State = Channel() with { Duty = 55 } };
        using var session = new FanControlSession(backend, _ => new Guard(), (_, _) => Task.CompletedTask);
        var result = await Execute(session, new("validate", "gpu"));
        Assert.True(result.Success, result.Message);
        Assert.Equal(55, result.Channels.Single().Minimum);
        Assert.False((await Execute(session, new("apply", "gpu", Duty: 50))).Success);
        Assert.Equal(2, backend.Writes);
    }

    [Fact]
    public async Task ExpiredAndReplayedWritesAreRejected()
    {
        var backend = new Backend();
        using var session = new FanControlSession(backend, _ => new Guard(), (_, _) => Task.CompletedTask);
        var request = new FanControlRequest("validate", "gpu", RequestId: Guid.NewGuid().ToString(), ExpiresAt: DateTimeOffset.UtcNow.AddSeconds(-1));
        Assert.False((await session.ExecuteAsync(request)).Success);
        Assert.Equal(0, backend.Writes);
        request = request with { ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(20) };
        Assert.True((await session.ExecuteAsync(request)).Success);
        Assert.False((await session.ExecuteAsync(request)).Success);
        Assert.Equal(2, backend.Writes);
    }

    [Fact]
    public void CurveRoundTripPreservesTemperatureAndDutyAndRejectsAnUnsafeEndpoint()
    {
        var request = new FanControlRequest("apply", "gpu", "Curve", Points: [new(35, 40), new(80, 100)]);
        var decoded = JsonSerializer.Deserialize<FanControlRequest>(JsonSerializer.Serialize(request))!;
        Assert.Equal(35, decoded.Points![0].TemperatureCelsius);
        Assert.Equal(40, decoded.Points[0].DutyPercent);
        Assert.Equal(70, FanControlPolicy.ValidateCurve(decoded.Points, 40).Evaluate(57.5));
        Assert.Throws<ArgumentException>(() => FanControlPolicy.ValidateCurve([new(35, 40), new(90, 80)], 40));
    }

    private static Task<FanControlSnapshot> Execute(FanControlSession session, FanControlRequest request) =>
        session.ExecuteAsync(request with { RequestId = Guid.NewGuid().ToString(), ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(20) });
    private static FanChannel Channel() => new("gpu", "GPU FAN", "Test GPU", "fake", 50, 1000, 40, 40, 100, true, false, "test");
    private sealed class Guard : IDisposable
    {
        public bool Released { get; private set; }
        public void Dispose() => Released = true;
    }
    private sealed class Backend : IFanControlBackend
    {
        public FanChannel State { get; set; } = Channel();
        public bool Responds { get; init; } = true;
        public int Writes { get; private set; }
        public int Restores { get; private set; }
        public FanChannel[] Read() => [State];
        public void SetDuty(string id, double duty)
        {
            Writes++;
            State = State with { Duty = duty, Mode = "Manual", Rpm = Responds ? 1600 : 1000 };
        }
        public void Restore(string id)
        {
            Restores++;
            State = State with { Duty = 40, Mode = "Automatic", Rpm = 1000 };
        }
        public void Dispose() { }
    }
}

using System.Text.Json;
using HardwareDashboard.Application;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class HardwareJsonCodecTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Snapshot_RoundTripsThroughCanonicalJsonWireFormat()
    {
        var provider = new SimulatedHardwareProvider(42, new FixedTimeProvider(FixedNow));
        var source = await provider.CaptureAsync();

        var json = HardwareJsonCodec.SerializeSnapshot(source.ToDto());
        var dto = HardwareJsonCodec.DeserializeSnapshot(json);
        var restored = dto.ToDomain();

        Assert.DoesNotContain('\n', json);
        Assert.DoesNotContain('\r', json);
        Assert.Equal(HardwareProtocol.Current, dto.ProtocolVersion);
        Assert.Equal(6, restored.Devices.Count);
        Assert.Equal(13, restored.Sensors.Count);
        Assert.Equal(13, restored.Readings.Count);
        Assert.Equal(source.CapturedAt, restored.CapturedAt);
        Assert.Equal(
            source.Readings.Select(reading =>
                (reading.SensorId, reading.Value, reading.Quality, reading.SampledAt)),
            restored.Readings.Select(reading =>
                (reading.SensorId, reading.Value, reading.Quality, reading.SampledAt)));
    }

    [Fact]
    public async Task WireFormat_UsesCamelCaseStringEnumsIncludingFlags()
    {
        var source = await new SimulatedHardwareProvider(
            timeProvider: new FixedTimeProvider(FixedNow)).CaptureAsync();
        var json = HardwareJsonCodec.SerializeSnapshot(source.ToDto());
        using var document = JsonDocument.Parse(json);

        var root = document.RootElement;
        Assert.True(root.TryGetProperty("protocolVersion", out var protocol));
        Assert.Equal(1, protocol.GetProperty("major").GetInt32());
        Assert.Equal(0, protocol.GetProperty("minor").GetInt32());

        var gpu = root.GetProperty("devices")
            .EnumerateArray()
            .Single(device => device.GetProperty("id").GetString() == "simulated/gpu/0");

        Assert.Equal("gpu", gpu.GetProperty("kind").GetString());
        var capabilities = gpu.GetProperty("capabilities");
        Assert.Equal(JsonValueKind.String, capabilities.ValueKind);
        Assert.Contains("fanSpeed", capabilities.GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("fanControl", capabilities.GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CanonicalOptions_AreFrozenAndRejectNumericEnums()
    {
        Assert.True(HardwareJsonCodec.Options.IsReadOnly);
        Assert.Equal(JsonNamingPolicy.CamelCase, HardwareJsonCodec.Options.PropertyNamingPolicy);

        var dto = (await new SimulatedHardwareProvider(
            timeProvider: new FixedTimeProvider(FixedNow)).CaptureAsync()).ToDto();
        var json = HardwareJsonCodec.SerializeSnapshot(dto);
        json = json.Replace("\"kind\":\"cpu\"", "\"kind\":3", StringComparison.Ordinal);

        Assert.Throws<JsonException>(() => HardwareJsonCodec.DeserializeSnapshot(json));
    }

    [Fact]
    public async Task DeserializeSnapshot_RejectsUnsupportedProtocolVersion()
    {
        var current = (await new SimulatedHardwareProvider(
            timeProvider: new FixedTimeProvider(FixedNow)).CaptureAsync()).ToDto();
        var future = current with { ProtocolVersion = new ProtocolVersion(2, 0) };
        var json = HardwareJsonCodec.SerializeSnapshot(future);

        Assert.Throws<NotSupportedException>(() => HardwareJsonCodec.DeserializeSnapshot(json));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

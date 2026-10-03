using System.Text.Json;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class HardwareControlContractTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 26, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Request_RoundTripsThroughVersionedCanonicalWireFormat()
    {
        var source = new HardwareControlRequest(
            Guid.NewGuid(),
            HardwareControlCommandKind.ApplyProfile,
            "simulated/cooling/0",
            Now,
            "balanced");

        var json = HardwareJsonCodec.SerializeControlRequest(source.ToDto());
        var restored = HardwareJsonCodec.DeserializeControlRequest(json).ToDomain();

        Assert.Equal(source, restored);
        Assert.Contains("\"protocolVersion\"", json, StringComparison.Ordinal);
        Assert.Contains("\"command\":\"applyProfile\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"address\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"register\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"rawValue\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(HardwareControlDecision.ReadOnly, "readOnly")]
    [InlineData(HardwareControlDecision.Unsupported, "unsupported")]
    public void Result_RoundTripsOnlyExplicitNonWritingDecisions(
        HardwareControlDecision decision,
        string expectedWireDecision)
    {
        var source = new HardwareControlResult(
            Guid.NewGuid(),
            decision,
            Now,
            "No hardware command was executed.");

        var json = HardwareJsonCodec.SerializeControlResult(source.ToDto());
        var restored = HardwareJsonCodec.DeserializeControlResult(json).ToDomain();

        Assert.Equal(source, restored);
        Assert.False(restored.HardwareWritePerformed);
        Assert.Contains(
            $"\"decision\":\"{expectedWireDecision}\"",
            json,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TrustBoundary_RejectsFutureProtocolNumericEnumsAndInvalidPayloads()
    {
        var request = new HardwareControlRequest(
            Guid.NewGuid(),
            HardwareControlCommandKind.ApplyProfile,
            "simulated/cooling/0",
            Now,
            "balanced").ToDto();

        var futureJson = JsonSerializer.Serialize(
            request with { ProtocolVersion = new ProtocolVersion(2, 0) },
            HardwareJsonCodec.Options);
        Assert.Throws<NotSupportedException>(() =>
            HardwareJsonCodec.DeserializeControlRequest(futureJson));

        var json = HardwareJsonCodec.SerializeControlRequest(request);
        var numericEnumJson = json.Replace(
            "\"command\":\"applyProfile\"",
            "\"command\":1",
            StringComparison.Ordinal);
        Assert.Throws<JsonException>(() =>
            HardwareJsonCodec.DeserializeControlRequest(numericEnumJson));

        var invalidPayload = request with { ProfileId = null };
        Assert.Throws<ArgumentException>(() =>
            HardwareJsonCodec.SerializeControlRequest(invalidPayload));

        var unknownMemberJson = json[..^1] + ",\"register\":\"0x2e\"}";
        Assert.Throws<JsonException>(() =>
            HardwareJsonCodec.DeserializeControlRequest(unknownMemberJson));
    }

    [Fact]
    public void CanonicalCodec_NormalizesUtcTimestampsAndDiagnosticText()
    {
        var offset = TimeSpan.FromHours(8);
        var request = new HardwareControlRequestDto(
            HardwareProtocol.Current,
            Guid.NewGuid(),
            HardwareControlCommandKindDto.RestoreFirmwareControl,
            "simulated/cooling/0",
            new DateTimeOffset(2026, 8, 26, 16, 0, 0, offset),
            null);
        var result = new HardwareControlResultDto(
            HardwareProtocol.Current,
            request.RequestId,
            HardwareControlDecisionDto.ReadOnly,
            new DateTimeOffset(2026, 8, 26, 16, 0, 1, offset),
            "  No hardware command was executed.  ");

        var canonicalRequest = HardwareJsonCodec.DeserializeControlRequest(
            HardwareJsonCodec.SerializeControlRequest(request));
        var canonicalResult = HardwareJsonCodec.DeserializeControlResult(
            HardwareJsonCodec.SerializeControlResult(result));

        Assert.Equal(TimeSpan.Zero, canonicalRequest.RequestedAtUtc.Offset);
        Assert.Equal(TimeSpan.Zero, canonicalResult.CompletedAtUtc.Offset);
        Assert.Equal("No hardware command was executed.", canonicalResult.Diagnostic);
    }
}

using HardwareDashboard.Application;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class HardwareSnapshotContractTests
{
    [Fact]
    public async Task CurrentContract_RoundTripsSnapshotWithoutLosingSemantics()
    {
        var source = await new SimulatedHardwareProvider(7).CaptureAsync();

        var dto = source.ToDto();
        var restored = dto.ToDomain();

        Assert.Equal(HardwareProtocol.Current, dto.ProtocolVersion);
        Assert.Equal(source.Sequence, restored.Sequence);
        Assert.Equal(source.CapturedAt, restored.CapturedAt);
        Assert.Equal(
            source.Devices.Select(device => (device.Id, device.Kind, device.Capabilities)),
            restored.Devices.Select(device => (device.Id, device.Kind, device.Capabilities)));
        Assert.Equal(
            source.Readings.Select(reading => (reading.SensorId, reading.Value, reading.Quality)),
            restored.Readings.Select(reading => (reading.SensorId, reading.Value, reading.Quality)));
    }

    [Fact]
    public void Protocol_RejectsDifferentMajorOrNewerMinorVersion()
    {
        Assert.True(HardwareProtocol.CanRead(new ProtocolVersion(1, 0)));
        Assert.False(HardwareProtocol.CanRead(new ProtocolVersion(1, 1)));
        Assert.False(HardwareProtocol.CanRead(new ProtocolVersion(2, 0)));

        Assert.Throws<NotSupportedException>(() =>
            HardwareProtocol.EnsureCanRead(new ProtocolVersion(2, 0)));
    }

    [Fact]
    public async Task Mapper_RejectsUnknownEnumValuesAtTrustBoundary()
    {
        var dto = (await new SimulatedHardwareProvider().CaptureAsync()).ToDto();
        dto.Devices[0] = dto.Devices[0] with { Kind = (DeviceKindDto)999 };

        Assert.Throws<ArgumentOutOfRangeException>(() => dto.ToDomain());
    }
}

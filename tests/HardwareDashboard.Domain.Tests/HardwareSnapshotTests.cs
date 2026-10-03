using HardwareDashboard.Domain;

namespace HardwareDashboard.Domain.Tests;

public sealed class HardwareSnapshotTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Constructor_CopiesCollectionsAndNormalizesTimestamp()
    {
        var devices = new List<HardwareDevice> { Device() };
        var sensors = new List<SensorDescriptor> { Sensor() };
        var readings = new List<SensorReading> { Reading() };
        var providers = new List<ProviderStatus> { Provider() };

        var snapshot = new HardwareSnapshot(
            7,
            Now.ToOffset(TimeSpan.FromHours(8)),
            devices,
            sensors,
            readings,
            providers);

        devices.Clear();
        sensors.Clear();
        readings.Clear();
        providers.Clear();

        Assert.Equal(7, snapshot.Sequence);
        Assert.Equal(TimeSpan.Zero, snapshot.CapturedAt.Offset);
        Assert.Single(snapshot.Devices);
        Assert.Single(snapshot.Sensors);
        Assert.Single(snapshot.Readings);
        Assert.Single(snapshot.Providers);
    }

    [Fact]
    public void Constructor_RejectsUnknownDeviceReference()
    {
        var orphan = new SensorDescriptor(
            "provider/sensor/orphan",
            "provider/device/missing",
            "Orphan",
            SensorKind.Temperature,
            SensorUnit.Celsius);

        var exception = Assert.Throws<ArgumentException>(() => new HardwareSnapshot(
            0,
            Now,
            [Device()],
            [orphan],
            [new SensorReading(orphan.Id, null, SensorQuality.Unavailable, Now)],
            [Provider()]));

        Assert.Equal("sensors", exception.ParamName);
    }

    [Fact]
    public void Constructor_RequiresExactlyOneReadingPerSensor()
    {
        var exception = Assert.Throws<ArgumentException>(() => new HardwareSnapshot(
            0,
            Now,
            [Device()],
            [Sensor()],
            [],
            [Provider()]));

        Assert.Equal("readings", exception.ParamName);
    }

    [Fact]
    public void Constructor_RejectsDuplicateStableIds()
    {
        Assert.Throws<ArgumentException>(() => new HardwareSnapshot(
            0,
            Now,
            [Device(), Device()],
            [Sensor()],
            [Reading()],
            [Provider()]));
    }

    [Fact]
    public void SensorReading_EnforcesQualityValueContract()
    {
        Assert.Throws<ArgumentException>(() =>
            new SensorReading(Sensor().Id, null, SensorQuality.Good, Now));
        Assert.Throws<ArgumentException>(() =>
            new SensorReading(Sensor().Id, 42, SensorQuality.Error, Now));

        var unavailable = new SensorReading(
            Sensor().Id,
            null,
            SensorQuality.Unavailable,
            Now,
            "Sensor is offline");

        Assert.Null(unavailable.Value);
        Assert.Equal("Sensor is offline", unavailable.Diagnostic);
    }

    [Fact]
    public void StableIdentifiers_RejectWhitespaceAndUnexpectedCharacters()
    {
        Assert.Throws<ArgumentException>(() => new HardwareDevice(
            " provider/device/0 ",
            "provider",
            "CPU",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Telemetry));

        Assert.Throws<ArgumentException>(() => new HardwareDevice(
            "provider/device#0",
            "provider",
            "CPU",
            HardwareDeviceKind.Cpu,
            HardwareCapability.Telemetry));
    }

    [Fact]
    public void Models_RejectUndefinedEnumValuesAndCapabilityFlags()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HardwareDevice(
            "provider/device/0",
            "provider",
            "CPU",
            (HardwareDeviceKind)999,
            HardwareCapability.Telemetry));

        Assert.Throws<ArgumentOutOfRangeException>(() => new HardwareDevice(
            "provider/device/0",
            "provider",
            "CPU",
            HardwareDeviceKind.Cpu,
            (HardwareCapability)(1 << 20)));

        Assert.Throws<ArgumentOutOfRangeException>(() => new SensorReading(
            "provider/sensor/0",
            null,
            (SensorQuality)999,
            Now));
    }

    private static HardwareDevice Device() => new(
        "provider/device/0",
        "provider",
        "CPU",
        HardwareDeviceKind.Cpu,
        HardwareCapability.Telemetry | HardwareCapability.Temperature);

    private static SensorDescriptor Sensor() => new(
        "provider/sensor/0",
        "provider/device/0",
        "CPU Package",
        SensorKind.Temperature,
        SensorUnit.Celsius,
        -20,
        120);

    private static SensorReading Reading() =>
        new("provider/sensor/0", 52.5, SensorQuality.Good, Now);

    private static ProviderStatus Provider() =>
        new("provider", "Test provider", ProviderHealth.Healthy);
}

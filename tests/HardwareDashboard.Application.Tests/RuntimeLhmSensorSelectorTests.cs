// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class RuntimeLhmSensorSelectorTests
{
    [Theory]
    [InlineData("GpuNvidia", false)]
    [InlineData("GpuAmd", true)]
    [InlineData("Cpu", true)]
    public void DirectProvider_AvoidsKnownCrashingNvidiaUpdateWithoutLosingCpuAndAmdSensors(
        string hardwareTypeName,
        bool shouldCollect)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        AssertLhmShouldCollect(hardwareTypeName, shouldCollect);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void AssertLhmShouldCollect(string hardwareTypeName, bool shouldCollect)
    {
        var hardwareType = Enum.Parse<LibreHardwareMonitor.Hardware.HardwareType>(hardwareTypeName);
        Assert.Equal(shouldCollect, RuntimeLibreHardwareMonitorProvider.ShouldCollectHardware(hardwareType));
    }

    [Fact]
    public void DirectProvider_EnablesGpuSensorEnumerationForPowerAndFanFallback()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        AssertLhmGpuEnabled();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void AssertLhmGpuEnabled()
    {
        using var provider = new RuntimeLibreHardwareMonitorProvider();
        var field = typeof(RuntimeLibreHardwareMonitorProvider).GetField(
            "_computer",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(field);
        var computer = Assert.IsType<LibreHardwareMonitor.Hardware.Computer>(field.GetValue(provider));
        Assert.True(computer.IsGpuEnabled);
    }

    [Fact]
    public void Select_ExposesRealDesktopGpuPowerAndFanReadings()
    {
        var aggregate = RuntimeLhmSensorSelector.Select(
        [
            Sensor("gpu/power/core", "GPU Core Power", "Power", "GpuAmd", 48),
            Sensor("gpu/power/board", "GPU Board Power", "Power", "GpuAmd", 83),
            Sensor("gpu/fan/0", "GPU Fan", "Fan", "GpuAmd", 1_450),
            Sensor("board/fan/0", "Chassis Fan", "Fan", "SuperIO", 900),
        ]);

        Assert.Equal(83, aggregate.GpuPower?.Value);
        Assert.Equal(1_450, aggregate.GpuFan?.Value);
        Assert.Equal(900, aggregate.ChassisFan?.Value);
    }

    [Fact]
    public void DirectSnapshot_ContainsSelectedGpuPowerAndFanReadings()
    {
        RuntimeLhmSensor[] source =
        [
            Sensor("gpu/power/board", "GPU Board Power", "Power", "GpuAmd", 83),
            Sensor("gpu/fan/0", "GPU Fan", "Fan", "GpuAmd", 1_450),
        ];
        var capturedAt = new DateTimeOffset(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);

        var snapshot = RuntimeLibreHardwareMonitorProvider.CreateSnapshot(
            1,
            capturedAt,
            RuntimeLhmSensorSelector.Select(source),
            source);

        var power = Assert.Single(snapshot.Readings, reading => reading.SensorId == RuntimeLibreHardwareMonitorProvider.GpuPowerSensorId);
        var fan = Assert.Single(snapshot.Readings, reading => reading.SensorId == RuntimeLibreHardwareMonitorProvider.GpuFanSensorId);
        Assert.Equal(83, power.Value);
        Assert.Equal(SensorQuality.Good, power.Quality);
        Assert.Equal(1_450, fan.Value);
        Assert.Equal(SensorQuality.Good, fan.Quality);
    }

    [Fact]
    public void Select_PrefersTctlPackagePowerMaximumStorageAndNonGpuFan()
    {
        var aggregate = RuntimeLhmSensorSelector.Select(
        [
            Sensor("cpu/temperature/core-max", "Core Max", "Temperature", "Cpu", 81),
            Sensor("cpu/temperature/tctl", "CPU (Tctl/Tdie)", "Temperature", "Cpu", 74),
            Sensor("cpu/power/cores", "CPU Cores", "Power", "Cpu", 35),
            Sensor("cpu/power/package", "CPU Package Power", "Power", "Cpu", 42),
            Sensor("cpu/clock/effective", "Cores (Average Effective)", "Clock", "Cpu", 750),
            Sensor("cpu/clock/average", "Cores (Average)", "Clock", "Cpu", 3_625),
            Sensor("cpu/load/total", "CPU Total", "Load", "Cpu", 24),
            Sensor("cpu/load/core-max", "CPU Core Max", "Load", "Cpu", 67),
            Sensor("cpu/load/core-1", "CPU Core #1", "Load", "Cpu", 51),
            Sensor("storage/temperature/0", "Drive Temperature", "Temperature", "Storage", 48),
            Sensor("storage/temperature/1", "Drive Temperature", "Temperature", "Storage", 61),
            Sensor("storage/temperature/warning", "Warning Temperature", "Temperature", "Storage", 83),
            Sensor("storage/temperature/critical", "Critical Temperature", "Temperature", "Storage", 94),
            Sensor("gpu/fan/0", "GPU Fan", "Fan", "GpuNvidia", 2_200),
            Sensor("motherboard/fan/0", "Chassis Fan", "Fan", "SuperIO", 1_050),
        ]);

        Assert.Equal("CPU (Tctl/Tdie)", aggregate.CpuTemperature?.SensorName);
        Assert.Equal(42, aggregate.CpuPower?.Value);
        Assert.Equal(3_625, aggregate.CpuClock?.Value);
        Assert.Equal(67, aggregate.CpuMaxCoreUsage?.Value);
        Assert.Equal(61, aggregate.StorageTemperature?.Value);
        Assert.Equal("Chassis Fan", aggregate.ChassisFan?.SensorName);
    }

    [Fact]
    public void Select_DoesNotReportVerifiedCpuFanAsChassisFan()
    {
        var aggregate = RuntimeLhmSensorSelector.Select(
        [
            Sensor("motherboard/fan/cpu", "CPU_FAN", "Fan", "SuperIO", 1_800),
            Sensor("motherboard/fan/chassis", "CHA_FAN1", "Fan", "SuperIO", 1_050),
        ]);

        Assert.Equal("CHA_FAN1", aggregate.ChassisFan?.SensorName);
        Assert.Equal("CPU_FAN", aggregate.CpuFan?.SensorName);
    }

    [Fact]
    public void Select_RejectsOutOfRangeValuesInsteadOfDerivingThem()
    {
        var aggregate = RuntimeLhmSensorSelector.Select(
        [
            Sensor("cpu/temperature/0", "CPU Package", "Temperature", "Cpu", 150),
            Sensor("cpu/power/0", "CPU Package Power", "Power", "Cpu", -1),
            Sensor("cpu/clock/0", "Cores (Average)", "Clock", "Cpu", 25_000),
            Sensor("cpu/load/core-max", "CPU Core Max", "Load", "Cpu", 150),
            Sensor("storage/temperature/0", "Drive Temperature", "Temperature", "Storage", 130),
            Sensor("board/fan/0", "Chassis Fan", "Fan", "SuperIO", 25_000),
        ]);

        Assert.Null(aggregate.CpuTemperature);
        Assert.Null(aggregate.CpuPower);
        Assert.Null(aggregate.CpuClock);
        Assert.Null(aggregate.CpuMaxCoreUsage);
        Assert.Null(aggregate.StorageTemperature);
        Assert.Null(aggregate.ChassisFan);
    }

    [Fact]
    public void Select_RejectsZeroCpuTelemetryAsAnUnreadableSensor()
    {
        var aggregate = RuntimeLhmSensorSelector.Select(
        [
            Sensor("cpu/temperature/0", "CPU Package", "Temperature", "Cpu", 0),
            Sensor("cpu/power/0", "CPU Package Power", "Power", "Cpu", 0),
        ]);

        Assert.Null(aggregate.CpuTemperature);
        Assert.Null(aggregate.CpuPower);
    }

    [Fact]
    public void Catalog_MapsOnlySupportedValidatedRealReadings()
    {
        var capturedAt = new DateTimeOffset(2026, 9, 5, 13, 0, 0, TimeSpan.Zero);
        var catalog = RuntimeLhmCatalog.Create(
        [
            Sensor("/cpu/0/temperature/0", "CPU Package", "Temperature", "Cpu", 72),
            Sensor("/cpu/0/temperature/1", "Invalid CPU Temperature", "Temperature", "Cpu", 0),
            Sensor("/board/0/fan/0", "Chassis Fan", "Fan", "SuperIO", 1_100),
            Sensor("/board/0/control/0", "Fan Control", "Control", "SuperIO", 50),
        ],
        capturedAt);

        Assert.Equal(2, catalog.Sensors.Count);
        Assert.Equal(2, catalog.Readings.Count);
        Assert.All(catalog.Readings, reading => Assert.Equal(SensorQuality.Good, reading.Quality));
        Assert.Contains(catalog.Sensors, static sensor => sensor.Name == "CPU Package" && sensor.Unit == SensorUnit.Celsius);
        Assert.Contains(catalog.Sensors, static sensor => sensor.Name == "Chassis Fan" && sensor.Unit == SensorUnit.RevolutionsPerMinute);
        Assert.DoesNotContain(catalog.Sensors, static sensor => sensor.Name == "Fan Control");
    }

    [Fact]
    public void Catalog_MapsStorageSmartLifeDataThroughputAndRejectsOverflowedData()
    {
        var capturedAt = new DateTimeOffset(2026, 9, 5, 13, 0, 0, TimeSpan.Zero);
        var catalog = RuntimeLhmCatalog.Create(
        [
            Sensor("/nvme/0/level/0", "Available Spare", "Level", "Storage", 79),
            Sensor("/nvme/0/data/1", "Data Written", "Data", "Storage", 85_827),
            Sensor("/hdd/0/data/0", "Free Space", "Data", "Storage", 1.8446744E+10),
            Sensor("/nvme/0/throughput/0", "Read Rate", "Throughput", "Storage", 12_500_000),
            Sensor("/nvme/0/factor/0", "Power On Hours", "Factor", "Storage", 18_940),
            Sensor("/ram/0/smalldata/0", "Memory Used", "SmallData", "Memory", 8_192),
        ],
        capturedAt);

        Assert.Equal(5, catalog.Sensors.Count);
        double? ReadingFor(string name)
        {
            var id = catalog.Sensors.Single(s => s.Name == name).Id;
            return catalog.Readings.Single(r => r.SensorId == id).Value;
        }

        Assert.Equal(79d, ReadingFor("Available Spare"));
        Assert.Equal(85_827_000_000_000d, ReadingFor("Data Written"));
        Assert.Equal(12_500_000d, ReadingFor("Read Rate"));
        Assert.Equal(18_940d, ReadingFor("Power On Hours"));
        Assert.Equal(8_192_000_000d, ReadingFor("Memory Used"));
        Assert.DoesNotContain(catalog.Sensors, static s => s.Name == "Free Space");
    }

    private static RuntimeLhmSensor Sensor(
        string id,
        string name,
        string type,
        string hardwareType,
        double value) => new(id, name, type, hardwareType, hardwareType, hardwareType, value);
}

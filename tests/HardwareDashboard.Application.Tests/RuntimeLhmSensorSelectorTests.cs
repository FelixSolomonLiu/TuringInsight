// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class RuntimeLhmSensorSelectorTests
{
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
        Assert.Equal(61, aggregate.StorageTemperature?.Value);
        Assert.Equal("Chassis Fan", aggregate.ChassisFan?.SensorName);
    }

    [Fact]
    public void Select_RejectsOutOfRangeValuesInsteadOfDerivingThem()
    {
        var aggregate = RuntimeLhmSensorSelector.Select(
        [
            Sensor("cpu/temperature/0", "CPU Package", "Temperature", "Cpu", 150),
            Sensor("cpu/power/0", "CPU Package Power", "Power", "Cpu", -1),
            Sensor("cpu/clock/0", "Cores (Average)", "Clock", "Cpu", 25_000),
            Sensor("storage/temperature/0", "Drive Temperature", "Temperature", "Storage", 130),
            Sensor("board/fan/0", "Chassis Fan", "Fan", "SuperIO", 25_000),
        ]);

        Assert.Null(aggregate.CpuTemperature);
        Assert.Null(aggregate.CpuPower);
        Assert.Null(aggregate.CpuClock);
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

    private static RuntimeLhmSensor Sensor(
        string id,
        string name,
        string type,
        string hardwareType,
        double value) => new(id, name, type, hardwareType, hardwareType, hardwareType, value);
}

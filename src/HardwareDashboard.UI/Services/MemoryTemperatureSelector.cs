// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

internal sealed record MemoryTemperatureSelection(
    string SensorId,
    string SourceText,
    double Value);

internal static class MemoryTemperatureSelector
{
    private static readonly string[] MemoryNameTokens =
    [
        "DIMM",
        "DRAM",
        "MEMORY",
        "RAM",
        "SPD",
        "PMIC",
    ];

    public static MemoryTemperatureSelection? Select(HardwareSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var devices = snapshot.Devices.ToDictionary(static device => device.Id, StringComparer.Ordinal);
        var sensors = snapshot.Sensors.ToDictionary(static sensor => sensor.Id, StringComparer.Ordinal);

        return snapshot.Readings
            .Where(static reading =>
                reading.Value is >= -20d and <= 130d &&
                reading.Quality is SensorQuality.Good or SensorQuality.Estimated)
            .Select(reading => CreateCandidate(reading, sensors, devices))
            .Where(static candidate => candidate is not null)
            .Select(static candidate => candidate!)
            .OrderByDescending(static candidate => candidate.Priority)
            .ThenByDescending(static candidate => candidate.Value)
            .ThenBy(static candidate => candidate.SensorId, StringComparer.Ordinal)
            .Select(static candidate => new MemoryTemperatureSelection(
                candidate.SensorId,
                $"{candidate.DeviceName} / {candidate.SensorName}",
                candidate.Value))
            .FirstOrDefault();
    }

    private static Candidate? CreateCandidate(
        SensorReading reading,
        IReadOnlyDictionary<string, SensorDescriptor> sensors,
        IReadOnlyDictionary<string, HardwareDevice> devices)
    {
        if (!sensors.TryGetValue(reading.SensorId, out var sensor) ||
            sensor.Kind != SensorKind.Temperature ||
            sensor.Unit != SensorUnit.Celsius ||
            !devices.TryGetValue(sensor.DeviceId, out var device))
        {
            return null;
        }

        if (device.Kind is HardwareDeviceKind.Cpu or HardwareDeviceKind.Gpu or HardwareDeviceKind.Storage)
        {
            return null;
        }

        var combinedName = $"{device.Name} {device.Manufacturer} {device.Model} {sensor.Name}";
        var looksLikeMemory = MemoryNameTokens.Any(token =>
            combinedName.Contains(token, StringComparison.OrdinalIgnoreCase));

        var priority = device.Kind switch
        {
            HardwareDeviceKind.Memory => 2,
            HardwareDeviceKind.Motherboard or HardwareDeviceKind.Unknown when looksLikeMemory => 1,
            _ => 0,
        };

        return priority == 0
            ? null
            : new Candidate(reading.SensorId, device.Name, sensor.Name, reading.Value!.Value, priority);
    }

    private sealed record Candidate(
        string SensorId,
        string DeviceName,
        string SensorName,
        double Value,
        int Priority);
}

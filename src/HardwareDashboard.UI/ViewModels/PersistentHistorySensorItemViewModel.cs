// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed record PersistentHistorySensorItemViewModel(
    string Id,
    string DisplayName,
    string OriginalName,
    string DeviceName,
    SensorUnit Unit,
    string UnitText,
    DateTimeOffset LastSeen)
{
    public string SelectorText => $"{DeviceName} / {DisplayName} [{UnitText}]";

    public static PersistentHistorySensorItemViewModel From(
        TelemetryHistorySensorInfo sensor,
        IReadOnlyDictionary<string, string>? aliases = null)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        var displayName = aliases?.GetValueOrDefault(sensor.SensorId);
        return new PersistentHistorySensorItemViewModel(
            sensor.SensorId,
            string.IsNullOrWhiteSpace(displayName) ? sensor.SensorName : displayName,
            sensor.SensorName,
            sensor.DeviceName,
            sensor.Unit,
            UnitTextFor(sensor.Unit),
            sensor.LastSeen);
    }

    private static string UnitTextFor(SensorUnit unit) => unit switch
    {
        SensorUnit.Celsius => "°C",
        SensorUnit.Percent => "%",
        SensorUnit.Hertz => "Hz",
        SensorUnit.Megahertz => "MHz",
        SensorUnit.Watt => "W",
        SensorUnit.Volt => "V",
        SensorUnit.Ampere => "A",
        SensorUnit.RevolutionsPerMinute => "RPM",
        SensorUnit.Byte => "B",
        SensorUnit.BytePerSecond => "B/s",
        SensorUnit.MegaTransfersPerSecond => "MT/s",
        _ => "VALUE",
    };
}

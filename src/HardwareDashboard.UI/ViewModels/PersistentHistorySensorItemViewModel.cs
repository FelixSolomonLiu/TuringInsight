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
        IReadOnlyDictionary<string, string>? aliases = null,
        bool isEnglish = true)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        var alias = aliases?.GetValueOrDefault(sensor.SensorId);
        var displayName = !string.IsNullOrWhiteSpace(alias)
            ? alias
            : (isEnglish ? sensor.SensorName : SensorReadingItemViewModel.LocalizeCommonSensorName(sensor.SensorName));
        var deviceName = isEnglish
            ? sensor.DeviceName
            : LocalizeCommonDeviceName(sensor.DeviceName);
        return new PersistentHistorySensorItemViewModel(
            sensor.SensorId,
            displayName,
            sensor.SensorName,
            deviceName,
            sensor.Unit,
            UnitTextFor(sensor.Unit, isEnglish),
            sensor.LastSeen);
    }

    private static string LocalizeCommonDeviceName(string raw) => raw switch
    {
        "System CPU" => "系统处理器",
        "System Memory" => "系统内存",
        "System Storage" => "系统磁盘",
        "System Network" => "系统网络",
        "Local cooling sensors" => "本机散热传感器",
        _ => raw,
    };

    private static string UnitTextFor(SensorUnit unit, bool isEnglish = true) => unit switch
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
        _ => isEnglish ? "VALUE" : "数值",
    };
}

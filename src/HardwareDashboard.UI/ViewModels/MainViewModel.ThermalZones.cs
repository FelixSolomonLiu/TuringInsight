// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Input.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Application;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class MainViewModel
{
    private void UpdateStorageDriveTelemetry(HardwareSnapshot snapshot)
    {
        var readingsById = snapshot.Readings.ToDictionary(static r => r.SensorId, StringComparer.Ordinal);
        var storageDevices = snapshot.Devices
            .Where(static d => d.Kind == HardwareDeviceKind.Storage)
            .Where(d => IsSimulationFallbackEnabled || !d.Id.StartsWith("simulated/", StringComparison.Ordinal))
            .ToArray();

        double? maxWear = null;
        double? minLife = null;
        double? maxHours = null;
        double totalWrittenBytes = 0d;
        var hasWritten = false;

        var items = new List<DriveTelemetryItemViewModel>();
        var smartSnapshots = new List<PerDriveSmartSnapshot>();
        foreach (var device in storageDevices)
        {
            var sensors = snapshot.Sensors.Where(s => string.Equals(s.DeviceId, device.Id, StringComparison.Ordinal)).ToArray();
            double? totalAct = null;
            double? readAct = null;
            double? writeAct = null;
            double? readRateBps = null;
            double? writeRateBps = null;
            double? temp = null;
            double? warnTemp = null;
            double? lifePct = null;
            double? usedPct = null;
            double? writtenBytes = null;
            double? hours = null;
            double? powerCycles = null;

            foreach (var s in sensors)
            {
                if (!readingsById.TryGetValue(s.Id, out var r) ||
                    r.Quality is not (SensorQuality.Good or SensorQuality.Estimated) ||
                    r.Value is not double val)
                {
                    continue;
                }

                if (s.Name.Contains("Total Activity", StringComparison.OrdinalIgnoreCase)) totalAct = val;
                else if (s.Name.Contains("Read Activity", StringComparison.OrdinalIgnoreCase)) readAct = val;
                else if (s.Name.Contains("Write Activity", StringComparison.OrdinalIgnoreCase)) writeAct = val;
                else if (s.Name.Equals("Read Rate", StringComparison.OrdinalIgnoreCase)) readRateBps = val;
                else if (s.Name.Equals("Write Rate", StringComparison.OrdinalIgnoreCase)) writeRateBps = val;
                else if (s.Name.Equals("Life", StringComparison.OrdinalIgnoreCase)) lifePct = val;
                else if (s.Name.Equals("Percentage Used", StringComparison.OrdinalIgnoreCase)) usedPct = val;
                else if (s.Name.Equals("Data Written", StringComparison.OrdinalIgnoreCase)) writtenBytes = val;
                else if (s.Name.Equals("Power On Hours", StringComparison.OrdinalIgnoreCase)) hours = val;
                else if (s.Name.Equals("Power On Count", StringComparison.OrdinalIgnoreCase)) powerCycles = val;
                else if (s.Name.Contains("Warning Temperature", StringComparison.OrdinalIgnoreCase)) warnTemp = val;
                else if (s.Kind == SensorKind.Temperature &&
                         !s.Name.Contains("Critical", StringComparison.OrdinalIgnoreCase) &&
                         !s.Name.Contains("Warning", StringComparison.OrdinalIgnoreCase) &&
                         !s.Id.Equals(RuntimeLibreHardwareMonitorProvider.StorageTemperatureSensorId, StringComparison.Ordinal) &&
                         !s.Id.Equals(RuntimeStorageHealthTelemetryProvider.TemperatureSensorId, StringComparison.Ordinal))
                {
                    temp ??= val;
                }
            }

            if (lifePct.HasValue)
            {
                minLife = minLife.HasValue ? Math.Min(minLife.Value, lifePct.Value) : lifePct.Value;
                var derivedWear = Math.Clamp(100d - lifePct.Value, 0d, 100d);
                maxWear = maxWear.HasValue ? Math.Max(maxWear.Value, derivedWear) : derivedWear;
            }

            if (usedPct.HasValue)
            {
                maxWear = maxWear.HasValue ? Math.Max(maxWear.Value, usedPct.Value) : usedPct.Value;
                var derivedLife = Math.Clamp(100d - usedPct.Value, 0d, 100d);
                minLife = minLife.HasValue ? Math.Min(minLife.Value, derivedLife) : derivedLife;
            }

            if (hours.HasValue)
            {
                maxHours = maxHours.HasValue ? Math.Max(maxHours.Value, hours.Value) : hours.Value;
            }

            if (writtenBytes is > 0)
            {
                totalWrittenBytes += writtenBytes.Value;
                hasWritten = true;
            }

            if (totalAct is null && readAct is null && writeAct is null && temp is null && readRateBps is null)
            {
                continue;
            }

            var actPct = Math.Clamp(totalAct ?? Math.Max(readAct ?? 0d, writeAct ?? 0d), 0d, 100d);
            var rwText = (readAct.HasValue || writeAct.HasValue)
                ? (IsEnglishLanguage
                    ? $"R {readAct ?? 0:0.0}% · W {writeAct ?? 0:0.0}%"
                    : $"读 {readAct ?? 0:0.0}% · 写 {writeAct ?? 0:0.0}%")
                : "--";
            var throughputText = (readRateBps.HasValue || writeRateBps.HasValue)
                ? $"↓ {FormatDataRate(readRateBps ?? 0d)} · ↑ {FormatDataRate(writeRateBps ?? 0d)}"
                : string.Empty;
            var tempText = temp.HasValue ? $"{temp.Value:0}°C" : "--";
            var isSolidState = lifePct.HasValue || usedPct.HasValue || writtenBytes is > 0 ||
                device.Name.Contains("NVMe", StringComparison.OrdinalIgnoreCase) ||
                device.Name.Contains("SSD", StringComparison.OrdinalIgnoreCase);
            var refLimit = isSolidState ? 70d : 55d;
            var headroom = temp.HasValue && warnTemp.HasValue
                ? (IsEnglishLanguage
                    ? $"Limit {warnTemp.Value:0}°C ({Math.Max(0, warnTemp.Value - temp.Value):0}°C left)"
                    : $"告警 {warnTemp.Value:0}°C · 余量 {Math.Max(0, warnTemp.Value - temp.Value):0}°C")
                : (temp.HasValue
                    ? (IsEnglishLanguage
                        ? $"Ref {refLimit:0}°C ({Math.Max(0, refLimit - temp.Value):0}°C left)"
                        : $"参考上限 {refLimit:0}°C · 余量 {Math.Max(0, refLimit - temp.Value):0}°C")
                    : string.Empty);

            var smartParts = new List<string>(3);
            if (lifePct.HasValue || usedPct.HasValue)
            {
                var l = lifePct ?? Math.Clamp(100d - (usedPct ?? 0d), 0d, 100d);
                smartParts.Add(IsEnglishLanguage ? $"Life {l:0}%" : $"寿命 {l:0}%");
            }

            if (writtenBytes is > 0)
            {
                smartParts.Add($"TBW {FormatBytes(ToByteCount(writtenBytes.Value))}");
            }

            if (hours is > 0)
            {
                smartParts.Add(IsEnglishLanguage
                    ? (powerCycles is > 0 ? $"{hours.Value:N0} h ({powerCycles.Value:N0}x)" : $"{hours.Value:N0} h")
                    : (powerCycles is > 0 ? $"通电 {hours.Value:N0} 小时 ({powerCycles.Value:N0} 次)" : $"通电 {hours.Value:N0} 小时"));
            }

            var smartLifeText = (lifePct.HasValue || usedPct.HasValue)
                ? $"{(lifePct ?? Math.Clamp(100d - (usedPct ?? 0d), 0d, 100d)):0}%"
                : (isSolidState ? "--" : (IsEnglishLanguage ? "HDD (mechanical)" : "机械硬盘"));
            var smartWearText = (usedPct.HasValue || lifePct.HasValue)
                ? $"{(usedPct ?? Math.Clamp(100d - (lifePct ?? 100d), 0d, 100d)):0}%"
                : "--";
            var smartTbwText = writtenBytes is > 0
                ? FormatBytes(ToByteCount(writtenBytes.Value))
                : (throughputText.Length > 0 ? throughputText : "--");
            var smartHoursText = hours is > 0
                ? (IsEnglishLanguage ? $"{hours.Value:N0} h" : $"{hours.Value:N0} 小时")
                : "--";
            var smartCyclesText = powerCycles is > 0
                ? (IsEnglishLanguage ? $"{powerCycles.Value:N0} power cycles" : $"通电 {powerCycles.Value:N0} 次")
                : (IsEnglishLanguage ? "S.M.A.R.T. read-only" : "S.M.A.R.T. 只读");
            smartSnapshots.Add(new PerDriveSmartSnapshot(
                device.Name,
                tempText,
                smartLifeText,
                smartWearText,
                smartTbwText,
                smartHoursText,
                smartCyclesText,
                throughputText,
                isSolidState));

            items.Add(new DriveTelemetryItemViewModel(
                device.Name,
                $"{actPct:0.0}%",
                actPct,
                rwText,
                tempText,
                headroom,
                throughputText,
                string.Join(" · ", smartParts)));
        }

        _perDriveSmartSnapshots = smartSnapshots;
        if (SelectedHardwareStorageDriveIndex >= smartSnapshots.Count)
        {
            SelectedHardwareStorageDriveIndex = 0;
        }
        RebuildHardwareStorageDriveOptions();
        _lhmStorageMaxWearPercent = maxWear;
        _lhmStorageMinLifePercent = minLife;
        _lhmStorageMaxPowerOnHours = maxHours;
        _lhmStorageTotalWrittenBytes = hasWritten ? totalWrittenBytes : null;
        StorageDriveTelemetryItems = items;
    }

    private void UpdateLiveThermalZones(HardwareSnapshot snapshot)
    {
        var devicesById = snapshot.Devices.ToDictionary(static d => d.Id, StringComparer.Ordinal);
        var readingsById = snapshot.Readings.ToDictionary(static r => r.SensorId, StringComparer.Ordinal);

        // Pre-index NVMe hardware Warning / Critical thresholds per device
        var warningThresholds = new Dictionary<string, double>(StringComparer.Ordinal);
        var criticalThresholds = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var s in snapshot.Sensors)
        {
            if (s.Kind != SensorKind.Temperature ||
                !readingsById.TryGetValue(s.Id, out var r) ||
                r.Quality != SensorQuality.Good ||
                r.Value is not double val)
            {
                continue;
            }

            if (s.Name.Contains("Warning Temperature", StringComparison.OrdinalIgnoreCase))
            {
                warningThresholds[s.DeviceId] = val;
            }
            else if (s.Name.Contains("Critical Temperature", StringComparison.OrdinalIgnoreCase))
            {
                criticalThresholds[s.DeviceId] = val;
            }
        }

        var zones = new List<ThermalZoneItemViewModel>();
        var cpuDeviceName = snapshot.Devices.FirstOrDefault(static d => d.Kind == HardwareDeviceKind.Cpu)?.Name;
        var gpuDeviceName = snapshot.Devices.FirstOrDefault(static d => d.Kind == HardwareDeviceKind.Gpu)?.Name;

        if (IsCpuTemperatureAvailable)
        {
            zones.Add(BuildThermalZone(
                _activeCpuTemperatureSensorId,
                Text.Get("CpuPackage"),
                !string.IsNullOrWhiteSpace(cpuDeviceName) ? cpuDeviceName : CpuTemperatureAvailabilityText,
                ReadoutCpuTemperature,
                90d,
                100d,
                isHardwareLimit: false,
                accentKey: "cpu"));
        }

        if (IsGpuTemperatureAvailable)
        {
            zones.Add(BuildThermalZone(
                GpuTemperatureSensorId,
                Text.Get("GpuCore"),
                !string.IsNullOrWhiteSpace(gpuDeviceName) ? $"{gpuDeviceName} · {GpuPowerLimitText}" : GpuPowerLimitText,
                ReadoutGpuTemperature,
                83d,
                93d,
                isHardwareLimit: false,
                accentKey: "gpu"));
        }

        if (IsCurrentReading(GpuHotSpotSensorId) && GpuHotSpotTemperature > 0)
        {
            var hsSource = !string.IsNullOrWhiteSpace(gpuDeviceName)
                ? (GpuCoreVoltageText != "--" ? $"{gpuDeviceName} · {GpuCoreVoltageText}" : gpuDeviceName)
                : (GpuCoreVoltageText != "--" ? $"NvAPI · {GpuCoreVoltageText}" : "NVIDIA NvAPI");
            zones.Add(BuildThermalZone(
                GpuHotSpotSensorId,
                Text.Get("PerformanceGpuHotSpot"),
                hsSource,
                GpuHotSpotTemperature,
                95d,
                105d,
                isHardwareLimit: false,
                accentKey: "gpu"));
        }

        if (IsMemoryTemperatureAvailable)
        {
            zones.Add(BuildThermalZone(
                "memory/temperature",
                Text.Get("MemoryTemperature"),
                MemoryTemperatureSourceText,
                ReadoutMemoryTemperature,
                70d,
                85d,
                isHardwareLimit: false,
                accentKey: "memory"));
        }

        // Pre-detect rotational HDDs (expose Power On Count/Hours without SSD Life/Wear/TBW sensors)
        var sensorsByDevice = snapshot.Sensors
            .GroupBy(static s => s.DeviceId, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);

        // Catalog temperatures retain their device semantics; a distance to a limit is not an absolute temperature.
        var driveZonesAdded = 0;
        foreach (var sensor in snapshot.Sensors)
        {
            if (sensor.Kind != SensorKind.Temperature ||
                sensor.Unit != SensorUnit.Celsius ||
                !sensor.Id.Contains("/catalog/", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("TjMax", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Tjunction", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Thermal Margin", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Warning", StringComparison.OrdinalIgnoreCase) ||
                sensor.Name.Contains("Critical", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!readingsById.TryGetValue(sensor.Id, out var reading) ||
                reading.Quality != SensorQuality.Good ||
                reading.Value is not double temp ||
                temp is <= -20 or > 130)
            {
                continue;
            }

            if (!devicesById.TryGetValue(sensor.DeviceId, out var dev) || zones.Any(zone => zone.SensorId == sensor.Id)) continue;

            // Avoid duplicate cards when primary CPU Package / GPU Core / GPU Hot Spot cards are already present
            if (dev.Kind == HardwareDeviceKind.Cpu && IsCpuTemperatureAvailable &&
                sensor.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (dev.Kind == HardwareDeviceKind.Gpu && IsGpuTemperatureAvailable &&
                (sensor.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                 sensor.Name.Equals("GPU Temperature", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (dev.Kind == HardwareDeviceKind.Gpu && IsCurrentReading(GpuHotSpotSensorId) && GpuHotSpotTemperature > 0 &&
                sensor.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var deviceName = dev.Name;
            var devSensors = sensorsByDevice.GetValueOrDefault(dev.Id) ?? Array.Empty<SensorDescriptor>();
            var isRotationalHdd = dev.Kind == HardwareDeviceKind.Storage &&
                !deviceName.Contains("SSD", StringComparison.OrdinalIgnoreCase) &&
                !deviceName.Contains("NVMe", StringComparison.OrdinalIgnoreCase) &&
                devSensors.Any(static s => s.Name.Equals("Power On Count", StringComparison.OrdinalIgnoreCase)) &&
                !devSensors.Any(static s =>
                    s.Name.Equals("Life", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Equals("Percentage Used", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Equals("Data Written", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("Warning Temperature", StringComparison.OrdinalIgnoreCase));

            var (accent, fallbackWarning, fallbackCritical) = dev.Kind switch
            {
                HardwareDeviceKind.Cpu => ("cpu", 90d, 100d),
                HardwareDeviceKind.Gpu => ("gpu", 83d, 93d),
                HardwareDeviceKind.Memory => ("memory", 70d, 85d),
                HardwareDeviceKind.Storage => ("storage", isRotationalHdd ? 55d : 70d, isRotationalHdd ? 60d : 80d),
                _ => ("other", 70d, 80d),
            };
            var hasWarning = warningThresholds.TryGetValue(sensor.DeviceId, out var w);
            var hasCritical = criticalThresholds.TryGetValue(sensor.DeviceId, out var c);
            var hasHwLimit = hasWarning && hasCritical && w > 0 && c > w;
            var warn = hasHwLimit ? w : fallbackWarning;
            var crit = hasHwLimit ? c : fallbackCritical;

            // Show the specific zone measurement point as the bold primary Title, and hardware chip/model as SourceText!
            string zoneTitle;
            string zoneSource;
            if (dev.Kind == HardwareDeviceKind.Storage &&
                (sensor.Name.Equals("Temperature", StringComparison.OrdinalIgnoreCase) ||
                 sensor.Name.Equals("Composite Temperature", StringComparison.OrdinalIgnoreCase)))
            {
                zoneTitle = deviceName;
                zoneSource = IsEnglishLanguage
                    ? sensor.Name
                    : (isRotationalHdd ? "机械硬盘盘体温度 · S.M.A.R.T." : SensorReadingItemViewModel.LocalizeCommonSensorName(sensor.Name));
            }
            else
            {
                zoneTitle = IsEnglishLanguage
                    ? sensor.Name
                    : SensorReadingItemViewModel.LocalizeCommonSensorName(sensor.Name);
                zoneSource = deviceName;
            }

            zones.Add(BuildThermalZone(
                sensor.Id,
                zoneTitle,
                zoneSource,
                temp,
                warn,
                crit,
                isHardwareLimit: hasHwLimit,
                accentKey: accent));
            if (dev.Kind == HardwareDeviceKind.Storage) driveZonesAdded++;
        }

        if (driveZonesAdded == 0 && IsStorageTemperatureAvailable)
        {
            zones.Add(BuildThermalZone(
                "storage/temperature",
                Text.Get("SensorStorage"),
                StorageSensorSourceText,
                ReadoutStorageTemperature,
                70d,
                80d,
                isHardwareLimit: false,
                accentKey: "storage"));
        }

        var orderedZones = zones
            .OrderBy(static z => ThermalSubsystemSortOrder(z.AccentKey))
            .ThenBy(static z => ThermalZoneNaturalOrderKey(z.Title))
            .ThenBy(static z => z.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (LiveThermalZones is null || !LiveThermalZones.SequenceEqual(orderedZones))
        {
            LiveThermalZones = orderedZones;
        }

        // Compact honest note for unavailable zones
        var missing = new List<string>();
        if (!IsCpuTemperatureAvailable) missing.Add(IsEnglishLanguage ? "CPU Package" : "CPU 封装");
        if (!IsGpuTemperatureAvailable) missing.Add(IsEnglishLanguage ? "GPU Core" : "GPU 核心");
        if (!IsMemoryTemperatureAvailable) missing.Add(IsEnglishLanguage ? "Memory DIMM" : "内存 DIMM");
        if (driveZonesAdded == 0 && !IsStorageTemperatureAvailable) missing.Add(IsEnglishLanguage ? "Storage" : "磁盘");

        ThermalUnavailableZonesText = missing.Count == 0
            ? string.Empty
            : IsEnglishLanguage
                ? $"{Text.Get("ThermalUnavailableNote")}: {string.Join(", ", missing)} (not exposed by firmware or optional driver)"
                : $"{Text.Get("ThermalUnavailableNote")}：{string.Join("、", missing)}（当前固件或未安装可选驱动未暴露）";
    }

    private ThermalZoneItemViewModel BuildThermalZone(
        string sensorId,
        string title,
        string sourceText,
        double temp,
        double warnLimit,
        double critLimit,
        bool isHardwareLimit,
        string accentKey)
    {
        var margin = Math.Max(0d, warnLimit - temp);
        var limitTag = isHardwareLimit
            ? (IsEnglishLanguage ? $"HW Warn {warnLimit:0}°C / Crit {critLimit:0}°C" : $"硬件告警 {warnLimit:0}°C · 临界 {critLimit:0}°C")
            : (IsEnglishLanguage ? $"Ref warn {warnLimit:0}°C / crit {critLimit:0}°C" : $"参考预警 {warnLimit:0}°C · 临界 {critLimit:0}°C");
        var headroom = IsEnglishLanguage
            ? $"{margin:0}°C headroom"
            : $"余量 {margin:0}°C";

        return new ThermalZoneItemViewModel(
            sensorId,
            title,
            sourceText,
            Math.Clamp(temp, 0d, TelemetryVisualScales.TemperatureCelsiusMaximum),
            $"{temp:0}°C",
            headroom,
            limitTag,
            temp >= warnLimit && temp < critLimit,
            temp >= critLimit,
            accentKey);
    }

    private static int ThermalSubsystemSortOrder(string accentKey) => accentKey switch
    {
        "cpu" => 0,
        "gpu" => 1,
        "storage" => 2,
        "memory" => 3,
        _ => 4,
    };

    private static int ThermalZoneNaturalOrderKey(string title)
    {
        if (title.Contains("封装", StringComparison.OrdinalIgnoreCase) || title.Contains("Package", StringComparison.OrdinalIgnoreCase)) return 0;
        if (title.Contains("最高", StringComparison.OrdinalIgnoreCase) || title.Contains("Max", StringComparison.OrdinalIgnoreCase)) return 1;
        if (title.Contains("平均", StringComparison.OrdinalIgnoreCase) || title.Contains("Average", StringComparison.OrdinalIgnoreCase)) return 2;
        if (title.Contains("热点", StringComparison.OrdinalIgnoreCase) || title.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase)) return 4;
        var hashIdx = title.LastIndexOf('#');
        if (hashIdx >= 0 && int.TryParse(title[(hashIdx + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
        {
            return 10 + num;
        }

        return 100;
    }

    private void UpdateThermalFanChannels(HardwareSnapshot snapshot)
    {
        var devicesById = snapshot.Devices.ToDictionary(static d => d.Id, StringComparer.Ordinal);
        var readingsById = snapshot.Readings.ToDictionary(static r => r.SensorId, StringComparer.Ordinal);
        var channels = new List<FanChannelItemViewModel>();
        var coveredDevices = new HashSet<string>(StringComparer.Ordinal);

        // If real individual motherboard/catalog non-GPU fan channels exist, hide the cloned aggregate "Fastest Non-GPU Fan"
        var hasCatalogNonGpuFan = snapshot.Sensors.Any(s =>
            s.Kind == SensorKind.FanSpeed &&
            s.Unit == SensorUnit.RevolutionsPerMinute &&
            s.Id.Contains("/catalog/", StringComparison.OrdinalIgnoreCase) &&
            devicesById.TryGetValue(s.DeviceId, out var d) &&
            d.Kind != HardwareDeviceKind.Gpu &&
            readingsById.TryGetValue(s.Id, out var r) &&
            r.Quality == SensorQuality.Good);

        // 1. All live RPM fan channels
        foreach (var sensor in snapshot.Sensors)
        {
            if (sensor.Kind != SensorKind.FanSpeed || sensor.Unit != SensorUnit.RevolutionsPerMinute)
            {
                continue;
            }

            if (hasCatalogNonGpuFan &&
                (string.Equals(sensor.Id, RuntimeLibreHardwareMonitorProvider.ChassisFanSensorId, StringComparison.Ordinal) ||
                 string.Equals(sensor.Id, LibreHardwareMonitorLoopbackProvider.ChassisFanSensorId, StringComparison.Ordinal)))
            {
                continue;
            }

            if (!readingsById.TryGetValue(sensor.Id, out var reading) ||
                reading.Quality != SensorQuality.Good ||
                reading.Value is not double rpm)
            {
                continue;
            }

            if (!IsSimulationFallbackEnabled && sensor.Id.StartsWith("simulated/", StringComparison.Ordinal))
            {
                continue;
            }

            coveredDevices.Add(sensor.DeviceId);
            var rawDeviceName = devicesById.TryGetValue(sensor.DeviceId, out var dev) ? dev.Name : sensor.DeviceId;
            var deviceName = !IsEnglishLanguage && rawDeviceName.Equals("Local cooling sensors", StringComparison.OrdinalIgnoreCase)
                ? "本机散热传感器"
                : rawDeviceName;
            var peakRpmVal = _sensorSessionStats.TryGetValue(sensor.Id, out var stat) && stat.Count > 0 ? Math.Round(stat.Max) : Math.Round(rpm);
            var peak = stat is { Count: > 0 } ? $"{peakRpmVal:0} RPM" : "--";
            var isZeroIdle = Math.Round(rpm) <= 0 && peakRpmVal <= 0;
            var dutyText = isZeroIdle
                ? (IsEnglishLanguage ? "0 RPM (unpopulated or zero-RPM stop)" : "停转或针脚未接风扇")
                : string.Equals(sensor.Id, GpuFanRpmSensorId, StringComparison.Ordinal)
                    ? GpuFanDutyText
                    : (IsEnglishLanguage ? "RPM ONLY" : "仅转速监测");
            var displayName = IsEnglishLanguage
                ? sensor.Name
                : SensorReadingItemViewModel.LocalizeCommonSensorName(sensor.Name);

            channels.Add(new FanChannelItemViewModel(
                sensor.Id,
                displayName,
                deviceName,
                $"{Math.Round(rpm):0} RPM",
                IsEnglishLanguage ? $"Peak {peak}" : $"峰值 {peak}",
                dutyText,
                IsZeroRpm: isZeroIdle));
        }

        // 2. Live Fan Duty % channels (e.g., NVIDIA NVML GPU Fan Duty 35% when driver does not expose RPM)
        foreach (var sensor in snapshot.Sensors)
        {
            if (sensor.Kind != SensorKind.FanSpeed || sensor.Unit != SensorUnit.Percent)
            {
                continue;
            }

            if (coveredDevices.Contains(sensor.DeviceId))
            {
                continue;
            }

            if (!readingsById.TryGetValue(sensor.Id, out var reading) ||
                reading.Quality != SensorQuality.Good ||
                reading.Value is not double duty)
            {
                continue;
            }

            if (!IsSimulationFallbackEnabled && sensor.Id.StartsWith("simulated/", StringComparison.Ordinal))
            {
                continue;
            }

            var deviceName = devicesById.TryGetValue(sensor.DeviceId, out var dev) ? dev.Name : sensor.DeviceId;
            var peak = _sensorSessionStats.TryGetValue(sensor.Id, out var stat) && stat.Count > 0
                ? $"{Math.Round(stat.Max):0}%"
                : "--";
            var displayName = IsEnglishLanguage
                ? sensor.Name
                : SensorReadingItemViewModel.LocalizeCommonSensorName(sensor.Name);

            channels.Add(new FanChannelItemViewModel(
                sensor.Id,
                displayName,
                deviceName,
                $"{Math.Round(duty):0}%",
                IsEnglishLanguage ? $"Peak {peak}" : $"峰值 {peak}",
                IsEnglishLanguage ? "DRIVER DUTY % (RPM N/A)" : "驱动占空比（RPM 未导出）"));
        }

        var orderedChannels = channels
            .OrderBy(static c => c.IsZeroRpm ? 1 : 0)
            .ThenByDescending(static c => c.SensorId.Contains("cpu", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(static c => c.SensorId.Contains("gpu", StringComparison.OrdinalIgnoreCase))
            .ThenBy(static c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToArray();
        if (ThermalFanChannels is null || !ThermalFanChannels.SequenceEqual(orderedChannels))
        {
            ThermalFanChannels = orderedChannels;
        }
    }
}

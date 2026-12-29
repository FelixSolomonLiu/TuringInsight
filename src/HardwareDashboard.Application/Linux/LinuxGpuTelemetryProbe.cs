// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.RegularExpressions;

namespace HardwareDashboard.Application.Linux;

/// <summary>
/// Read-only Linux GPU telemetry probe supporting NVIDIA (via cross-platform libnvidia-ml.so.1),
/// AMD (via /sys/class/drm/card*/device amdgpu sysfs + hwmon), and Intel (i915/xe DRM + hwmon).
/// </summary>
internal sealed class LinuxGpuTelemetryProbe : IGpuTelemetryProbe, IDisposable
{
    private readonly string _sysRoot;
    private readonly NvmlGpuTelemetryProbe? _nvmlProbe;
    private int _disposeState;

    public LinuxGpuTelemetryProbe(string sysRoot = "/sys", bool enableNvml = true)
    {
        _sysRoot = string.IsNullOrWhiteSpace(sysRoot) ? "/sys" : sysRoot;
        if (enableNvml && OperatingSystem.IsLinux())
        {
            _nvmlProbe = new NvmlGpuTelemetryProbe();
        }
    }

    public GpuTelemetryProbeResult Capture()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        var adapters = new List<GpuAdapterTelemetry>();
        GpuSupplementalTelemetry? supplemental = null;
        var drmBase = Path.Combine(_sysRoot, "class", "drm");

        foreach (var cardDir in LinuxTelemetryFiles.EnumerateDirectoriesSafe(drmBase))
        {
            var cardName = Path.GetFileName(cardDir);
            if (!Regex.IsMatch(cardName, @"^card\d+$", RegexOptions.CultureInvariant))
            {
                continue;
            }

            var devDir = Path.Combine(cardDir, "device");
            if (!Directory.Exists(devDir))
            {
                continue;
            }

            var vendorHex = (LinuxTelemetryFiles.ReadTrimmed(Path.Combine(devDir, "vendor")) ?? string.Empty).ToLowerInvariant();
            var deviceHex = (LinuxTelemetryFiles.ReadTrimmed(Path.Combine(devDir, "device")) ?? string.Empty).ToLowerInvariant();
            var driver = ReadDriverName(devDir);
            var manufacturer = vendorHex switch
            {
                "0x10de" => "NVIDIA",
                "0x1002" => "AMD",
                "0x8086" => "Intel",
                _ => null,
            };
            var displayName = ResolveDisplayName(manufacturer, driver, deviceHex, cardName);

            ulong totalVram = LinuxTelemetryFiles.ReadUInt64(Path.Combine(devDir, "mem_info_vram_total")) ?? 0UL;
            ulong? usedVram = LinuxTelemetryFiles.ReadUInt64(Path.Combine(devDir, "mem_info_vram_used"));
            ulong? sharedMem = LinuxTelemetryFiles.ReadUInt64(Path.Combine(devDir, "mem_info_gtt_used"));
            double? busyPercent = LinuxTelemetryFiles.ReadInt64(Path.Combine(devDir, "gpu_busy_percent")) is { } busy
                ? Math.Clamp(busy, 0d, 100d)
                : null;
            double? memBusyPercent = LinuxTelemetryFiles.ReadInt64(Path.Combine(devDir, "mem_busy_percent")) is { } memBusy
                ? Math.Clamp(memBusy, 0d, 100d)
                : null;

            var cardSupp = ReadCardHwmonSupplemental(devDir, driver, memBusyPercent);
            if (vendorHex == "0x10de" && _nvmlProbe is not null)
            {
                // Only apply the aggregated NVML capture to the first NVIDIA card so multi-GPU rigs do not inflate VRAM N×.
                var nvidiaAlreadyApplied = adapters.Any(static a => string.Equals(a.Manufacturer, "NVIDIA", StringComparison.OrdinalIgnoreCase));
                if (!nvidiaAlreadyApplied)
                {
                    var nvml = _nvmlProbe.Capture();
                    if (nvml.NvmlTotalMemoryBytes is > 0) totalVram = nvml.NvmlTotalMemoryBytes.Value;
                    if (nvml.NvmlUsedMemoryBytes is not null) usedVram = nvml.NvmlUsedMemoryBytes;
                    if (nvml.NvmlGpuUtilizationPercent is not null && busyPercent is null) busyPercent = nvml.NvmlGpuUtilizationPercent;
                    if (!string.IsNullOrWhiteSpace(nvml.AdapterName)) displayName = nvml.AdapterName;
                    if (nvml.TemperatureCelsius.HasValue || nvml.PowerWatts.HasValue || nvml.GraphicsClockMegahertz.HasValue || nvml.FanPercent.HasValue || nvml.NvmlGpuUtilizationPercent.HasValue)
                    {
                        supplemental = nvml;
                    }
                }
            }
            else if (vendorHex == "0x8086")
            {
                var gtFreq = LinuxTelemetryFiles.ReadInt64(Path.Combine(cardDir, "gt_act_freq_mhz"))
                    ?? LinuxTelemetryFiles.ReadInt64(Path.Combine(cardDir, "gt_cur_freq_mhz"));
                if (gtFreq is > 0 && cardSupp is not null && !cardSupp.GraphicsClockMegahertz.HasValue)
                {
                    cardSupp = cardSupp with { GraphicsClockMegahertz = gtFreq.Value, Source = "Intel DRM + hwmon" };
                }
                supplemental ??= cardSupp;
            }
            else
            {
                supplemental ??= cardSupp;
            }

            adapters.Add(new GpuAdapterTelemetry(
                StableId: $"linux-drm/{cardName}",
                Name: displayName,
                Manufacturer: manufacturer,
                DedicatedMemoryCapacityBytes: totalVram,
                UtilizationPercent: busyPercent,
                DedicatedMemoryUsageBytes: usedVram,
                UtilizationDiagnostic: busyPercent.HasValue ? "Linux DRM sysfs" : "GPU engine busy counter not exposed by this driver.",
                MemoryDiagnostic: usedVram.HasValue ? "Linux DRM sysfs" : null,
                SharedMemoryUsageBytes: sharedMem));
        }

        var diagnostic = adapters.Count > 0
            ? $"Linux DRM sysfs ({adapters.Count} adapter(s))"
            : "No Linux DRM GPU adapters discovered under /sys/class/drm.";
        return new GpuTelemetryProbeResult(adapters, diagnostic, supplemental);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        _nvmlProbe?.Dispose();
    }

    private static GpuSupplementalTelemetry? ReadCardHwmonSupplemental(string devDir, string? driver, double? memBusyPercent)
    {
        var hwmonRoot = Path.Combine(devDir, "hwmon");
        var hwmonDir = LinuxTelemetryFiles.EnumerateDirectoriesSafe(hwmonRoot).FirstOrDefault();
        if (hwmonDir is null)
        {
            return memBusyPercent.HasValue
                ? new GpuSupplementalTelemetry(null, null, null, null, null, Source: $"Linux DRM ({driver ?? "unknown"})", MemoryControllerLoadPercent: memBusyPercent)
                : null;
        }

        double? edgeTemp = ReadMilliCelsius(Path.Combine(hwmonDir, "temp1_input"));
        double? hotSpotTemp = ReadMilliCelsius(Path.Combine(hwmonDir, "temp2_input"));
        double? powerWatts = (LinuxTelemetryFiles.ReadInt64(Path.Combine(hwmonDir, "power1_average"))
            ?? LinuxTelemetryFiles.ReadInt64(Path.Combine(hwmonDir, "power1_input"))) is { } pw && pw >= 0
            ? pw / 1_000_000d
            : null;
        double? powerLimitWatts = LinuxTelemetryFiles.ReadInt64(Path.Combine(hwmonDir, "power1_cap")) is { } cap && cap > 0
            ? cap / 1_000_000d
            : null;
        double? coreClockMhz = LinuxTelemetryFiles.ReadInt64(Path.Combine(hwmonDir, "freq1_input")) is { } f1 && f1 > 0
            ? f1 / 1_000_000d
            : null;
        double? memClockMhz = LinuxTelemetryFiles.ReadInt64(Path.Combine(hwmonDir, "freq2_input")) is { } f2 && f2 > 0
            ? f2 / 1_000_000d
            : null;
        double? voltageVolts = LinuxTelemetryFiles.ReadInt64(Path.Combine(hwmonDir, "in0_input")) is { } mv && mv > 0
            ? mv / 1_000d
            : null;
        double? fanRpm = LinuxTelemetryFiles.ReadInt64(Path.Combine(hwmonDir, "fan1_input")) is { } rpm && rpm >= 0
            ? rpm
            : null;
        double? fanPct = null;
        var pwm = LinuxTelemetryFiles.ReadInt64(Path.Combine(hwmonDir, "pwm1"));
        var pwmMax = LinuxTelemetryFiles.ReadInt64(Path.Combine(hwmonDir, "pwm1_max")) ?? 255L;
        if (pwm is >= 0 && pwmMax > 0)
        {
            fanPct = Math.Clamp(pwm.Value / (double)pwmMax * 100d, 0d, 100d);
        }

        return new GpuSupplementalTelemetry(
            TemperatureCelsius: edgeTemp,
            PowerWatts: powerWatts,
            GraphicsClockMegahertz: coreClockMhz,
            FanPercent: fanPct,
            FanRpm: fanRpm,
            Source: $"Linux {driver ?? "DRM"} hwmon",
            MemoryClockMegahertz: memClockMhz,
            PowerLimitWatts: powerLimitWatts,
            HotSpotTemperatureCelsius: hotSpotTemp,
            CoreVoltageVolts: voltageVolts,
            MemoryControllerLoadPercent: memBusyPercent);
    }

    private static double? ReadMilliCelsius(string path) =>
        LinuxTelemetryFiles.ReadInt64(path) is { } raw && raw is >= -40_000 and <= 150_000
            ? raw / 1_000d
            : null;

    private static string? ReadDriverName(string devDir)
    {
        foreach (var line in LinuxTelemetryFiles.ReadAllLinesSafe(Path.Combine(devDir, "uevent")))
        {
            if (line.StartsWith("DRIVER=", StringComparison.Ordinal))
            {
                return line["DRIVER=".Length..].Trim();
            }
        }

        return null;
    }

    private static string ResolveDisplayName(string? manufacturer, string? driver, string deviceHex, string cardName)
    {
        var label = manufacturer is not null ? $"{manufacturer} GPU" : $"DRM GPU ({cardName})";
        var suffix = string.IsNullOrWhiteSpace(driver) ? deviceHex : driver;
        return string.IsNullOrWhiteSpace(suffix) ? label : $"{label} ({suffix})";
    }
}

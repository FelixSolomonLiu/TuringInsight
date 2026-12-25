// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Management;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Exposes the configured DRAM transfer rate reported by Windows SMBIOS/WMI.
/// The probe is intentionally cached because module configuration is static
/// during a boot and must not be queried at the live sampling frequency.
/// </summary>
public sealed class RuntimeMemoryModuleTelemetryProvider : IHardwareProvider
{
    public const string ProviderId = "runtime-memory-modules";
    public const string MemoryDeviceId = "runtime-memory-modules/physical-memory";
    public const string ConfiguredDataRateSensorId =
        "runtime-memory-modules/physical-memory/data-rate/configured";

    private static readonly HardwareDevice Device = new(
        MemoryDeviceId,
        ProviderId,
        "Physical Memory Modules",
        HardwareDeviceKind.Memory,
        HardwareCapability.Inventory | HardwareCapability.Telemetry | HardwareCapability.Clock,
        properties: new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["source"] = "Win32_PhysicalMemory / SMBIOS read-only",
            ["measurement"] = "Configured DRAM transfer rate",
        });

    private static readonly SensorDescriptor Sensor = new(
        ConfiguredDataRateSensorId,
        MemoryDeviceId,
        "DRAM Configured Data Rate",
        SensorKind.Frequency,
        SensorUnit.MegaTransfersPerSecond,
        1,
        100_000);

    private readonly IMemoryModuleTelemetryProbe _probe;
    private readonly TimeProvider _timeProvider;
    private readonly Lazy<MemoryModuleProbeResult> _cachedResult;
    private long _sequence = -1;

    public RuntimeMemoryModuleTelemetryProvider(TimeProvider? timeProvider = null)
        : this(new WindowsMemoryModuleTelemetryProbe(), timeProvider)
    {
    }

    internal RuntimeMemoryModuleTelemetryProvider(
        IMemoryModuleTelemetryProbe probe,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        _probe = probe;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _cachedResult = new Lazy<MemoryModuleProbeResult>(
            CaptureSafe,
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public string Id => ProviderId;

    public string DisplayName => "Windows memory module telemetry";

    public ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var capturedAt = _timeProvider.GetUtcNow();
        var result = _cachedResult.Value;
        var hasValue = result.MegaTransfersPerSecond is > 0 and <= 100_000;
        var reading = hasValue
            ? new SensorReading(
                ConfiguredDataRateSensorId,
                result.MegaTransfersPerSecond,
                result.IsEstimated ? SensorQuality.Estimated : SensorQuality.Good,
                capturedAt,
                result.Diagnostic)
            : new SensorReading(
                ConfiguredDataRateSensorId,
                null,
                SensorQuality.Unavailable,
                capturedAt,
                result.Diagnostic ?? "Windows did not expose a configured DRAM transfer rate.");

        var status = new ProviderStatus(
            ProviderId,
            DisplayName,
            hasValue ? ProviderHealth.Healthy : ProviderHealth.Unavailable,
            result.Diagnostic);
        return ValueTask.FromResult(new HardwareSnapshot(
            Interlocked.Increment(ref _sequence),
            capturedAt,
            [Device],
            [Sensor],
            [reading],
            [status]));
    }

    private MemoryModuleProbeResult CaptureSafe()
    {
        try
        {
            return _probe.Capture();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new MemoryModuleProbeResult(
                null,
                0,
                false,
                $"Memory-module query failed ({exception.GetType().Name}).");
        }
    }
}

internal interface IMemoryModuleTelemetryProbe
{
    MemoryModuleProbeResult Capture();
}

internal sealed record MemoryModuleProbeResult(
    double? MegaTransfersPerSecond,
    int ModuleCount,
    bool IsEstimated,
    string? Diagnostic = null);

internal sealed class WindowsMemoryModuleTelemetryProbe : IMemoryModuleTelemetryProbe
{
    public MemoryModuleProbeResult Capture()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new MemoryModuleProbeResult(
                null,
                0,
                false,
                "Win32_PhysicalMemory is available only on Windows.");
        }

        // Prefer zero-WMI native SMBIOS Type 17 read via C++20 turing_native.dll when available.
        if (Native.TuringNativeInterop.TryReadSmbios(out _, out var dimms) && dimms.Length > 0)
        {
            var nativeRates = new List<double>(dimms.Length);
            foreach (var dimm in dimms)
            {
                var rate = dimm.ConfiguredSpeedMts > 0 ? dimm.ConfiguredSpeedMts : dimm.SpeedMts;
                if (rate is > 0 and <= 100_000)
                {
                    nativeRates.Add(rate);
                }
            }

            if (nativeRates.Count > 0)
            {
                var distinctNative = nativeRates.Distinct().Order().ToArray();
                var estimatedNative = distinctNative.Length > 1;
                var diagNative = estimatedNative
                    ? $"Memory modules report mixed configured rates ({string.Join(", ", distinctNative.Select(static v => v.ToString("0", CultureInfo.InvariantCulture)))} MT/s); the lowest common rate is shown."
                    : $"{nativeRates.Count.ToString(CultureInfo.InvariantCulture)} module(s), native SMBIOS RSMB configured rate.";
                return new MemoryModuleProbeResult(distinctNative.Min(), nativeRates.Count, estimatedNative, diagNative);
            }
        }

        using var searcher = new ManagementObjectSearcher(
            "root\\CIMV2",
            "SELECT ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory");
        using var modules = searcher.Get();
        var rates = new List<double>();
        foreach (ManagementObject module in modules)
        {
            using (module)
            {
                var raw = module["ConfiguredClockSpeed"] ?? module["Speed"];
                if (raw is null || !double.TryParse(
                        Convert.ToString(raw, CultureInfo.InvariantCulture),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var rate) ||
                    !double.IsFinite(rate) || rate is <= 0 or > 100_000)
                {
                    continue;
                }

                rates.Add(rate);
            }
        }

        if (rates.Count == 0)
        {
            return new MemoryModuleProbeResult(
                null,
                0,
                false,
                "Win32_PhysicalMemory returned no valid ConfiguredClockSpeed or Speed value.");
        }

        var distinct = rates.Distinct().Order().ToArray();
        var selected = distinct.Min();
        var estimated = distinct.Length > 1;
        var diagnostic = estimated
            ? $"Memory modules report mixed configured rates ({string.Join(", ", distinct.Select(static value => value.ToString("0", CultureInfo.InvariantCulture)))} MT/s); the lowest common rate is shown."
            : $"{rates.Count.ToString(CultureInfo.InvariantCulture)} module(s), Win32_PhysicalMemory configured rate.";
        return new MemoryModuleProbeResult(selected, rates.Count, estimated, diagnostic);
    }
}

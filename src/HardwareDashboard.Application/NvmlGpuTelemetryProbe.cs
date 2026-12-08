// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;

namespace HardwareDashboard.Application;

/// <summary>
/// Uses only NVML query functions supplied by an installed NVIDIA display driver.
/// No NVML command/set function is imported by this type.
/// </summary>
internal sealed class NvmlGpuTelemetryProbe : IDisposable
{
    private const int NvmlSuccess = 0;
    private const uint GpuTemperatureSensor = 0;
    private const uint GraphicsClock = 0;
    private const uint MemoryClock = 2;
    private bool _initialized;
    private string? _initializationDiagnostic;
    private int _disposeState;

    public NvmlGpuTelemetryProbe()
    {
        try
        {
            var status = NativeMethods.NvmlInitV2();
            _initialized = status == NvmlSuccess;
            if (!_initialized)
            {
                _initializationDiagnostic = Diagnostic("nvmlInit_v2", status);
            }
        }
        catch (Exception exception) when (IsInteropFailure(exception))
        {
            _initializationDiagnostic = $"NVML is unavailable ({exception.GetType().Name}).";
        }
    }

    public GpuSupplementalTelemetry Capture()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        if (!_initialized)
        {
            return Unavailable(_initializationDiagnostic ?? "NVML is not initialized.");
        }

        try
        {
            var countStatus = NativeMethods.NvmlDeviceGetCountV2(out var deviceCount);
            if (countStatus != NvmlSuccess || deviceCount == 0)
            {
                return Unavailable(countStatus == NvmlSuccess
                    ? "NVML returned no accessible NVIDIA devices."
                    : Diagnostic("nvmlDeviceGetCount_v2", countStatus));
            }

            var temperatures = new List<double>();
            var powers = new List<double>();
            var fanPercents = new List<double>();
            var fanRpms = new List<double>();
            var graphicsClocks = new List<double>();
            var memoryClocks = new List<double>();
            var powerLimits = new List<double>();
            var temperatureDiagnostics = new List<string>();
            var powerDiagnostics = new List<string>();
            var fanDiagnostics = new List<string>();
            var fanRpmDiagnostics = new List<string>();
            var graphicsClockDiagnostics = new List<string>();
            var memoryClockDiagnostics = new List<string>();
            var powerLimitDiagnostics = new List<string>();

            for (uint index = 0; index < deviceCount; index++)
            {
                var handleStatus = NativeMethods.NvmlDeviceGetHandleByIndexV2(index, out var device);
                if (handleStatus != NvmlSuccess)
                {
                    var diagnostic = Diagnostic("nvmlDeviceGetHandleByIndex_v2", handleStatus);
                    temperatureDiagnostics.Add(diagnostic);
                    powerDiagnostics.Add(diagnostic);
                    fanDiagnostics.Add(diagnostic);
                    fanRpmDiagnostics.Add(diagnostic);
                    graphicsClockDiagnostics.Add(diagnostic);
                    memoryClockDiagnostics.Add(diagnostic);
                    powerLimitDiagnostics.Add(diagnostic);
                    continue;
                }

                AddReading(
                    NativeMethods.NvmlDeviceGetTemperature(device, GpuTemperatureSensor, out var temperature),
                    temperature,
                    temperatures,
                    temperatureDiagnostics,
                    "nvmlDeviceGetTemperature");
                var powerStatus = NativeMethods.NvmlDeviceGetPowerUsage(device, out var powerMilliwatts);
                if (powerStatus == NvmlSuccess)
                {
                    powers.Add(powerMilliwatts / 1_000d);
                }
                else
                {
                    powerDiagnostics.Add(Diagnostic("nvmlDeviceGetPowerUsage", powerStatus));
                }

                AddReading(
                    NativeMethods.NvmlDeviceGetClockInfo(device, GraphicsClock, out var graphicsClockMegahertz),
                    graphicsClockMegahertz,
                    graphicsClocks,
                    graphicsClockDiagnostics,
                    "nvmlDeviceGetClockInfo");

                AddReading(
                    NativeMethods.NvmlDeviceGetClockInfo(device, MemoryClock, out var memoryClockMegahertz),
                    memoryClockMegahertz,
                    memoryClocks,
                    memoryClockDiagnostics,
                    "nvmlDeviceGetClockInfo(mem)");

                TryReadPowerLimit(device, powerLimits, powerLimitDiagnostics);

                AddReading(
                    NativeMethods.NvmlDeviceGetFanSpeed(device, out var fanPercent),
                    fanPercent,
                    fanPercents,
                    fanDiagnostics,
                    "nvmlDeviceGetFanSpeed");

                TryReadFanRpm(device, fanRpms, fanRpmDiagnostics);
            }

            return new GpuSupplementalTelemetry(
                temperatures.Count == 0 ? null : temperatures.Max(),
                powers.Count == 0 ? null : powers.Sum(),
                graphicsClocks.Count == 0 ? null : graphicsClocks.Max(),
                fanPercents.Count == 0 ? null : Math.Clamp(fanPercents.Max(), 0, 100),
                fanRpms.Count == 0 ? null : fanRpms.Max(),
                Join(temperatureDiagnostics),
                Join(powerDiagnostics),
                Join(graphicsClockDiagnostics),
                Join(fanDiagnostics),
                Join(fanRpmDiagnostics),
                "NVIDIA NVML / installed display driver",
                memoryClocks.Count == 0 ? null : memoryClocks.Max(),
                powerLimits.Count == 0 ? null : powerLimits.Sum(),
                Join(memoryClockDiagnostics),
                Join(powerLimitDiagnostics));
        }
        catch (Exception exception) when (IsInteropFailure(exception))
        {
            return Unavailable($"NVML query failed ({exception.GetType().Name}).");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        if (_initialized)
        {
            try
            {
                _ = NativeMethods.NvmlShutdown();
            }
            catch (Exception exception) when (IsInteropFailure(exception))
            {
                // The display driver may disappear during shutdown. There is no write state to restore.
            }

            _initialized = false;
        }

        GC.SuppressFinalize(this);
    }

    private static void TryReadFanRpm(
        nint device,
        ICollection<double> values,
        ICollection<string> diagnostics)
    {
        try
        {
            var info = new NativeMethods.NvmlFanSpeedInfo
            {
                Version = (uint)(Marshal.SizeOf<NativeMethods.NvmlFanSpeedInfo>() | (1 << 24)),
                Fan = 0,
            };
            var status = NativeMethods.NvmlDeviceGetFanSpeedRpm(device, ref info);
            if (status == NvmlSuccess)
            {
                values.Add(info.Speed);
            }
            else
            {
                diagnostics.Add(Diagnostic("nvmlDeviceGetFanSpeedRPM", status));
            }
        }
        catch (EntryPointNotFoundException)
        {
            diagnostics.Add("nvmlDeviceGetFanSpeedRPM is not exported by the installed driver.");
        }
    }

    private static void TryReadPowerLimit(
        nint device,
        ICollection<double> values,
        ICollection<string> diagnostics)
    {
        try
        {
            var status = NativeMethods.NvmlDeviceGetPowerManagementLimit(device, out var limitMilliwatts);
            if (status == NvmlSuccess && limitMilliwatts > 0)
            {
                values.Add(limitMilliwatts / 1_000d);
            }
            else if (status != NvmlSuccess)
            {
                diagnostics.Add(Diagnostic("nvmlDeviceGetPowerManagementLimit", status));
            }
        }
        catch (EntryPointNotFoundException)
        {
            diagnostics.Add("nvmlDeviceGetPowerManagementLimit is not exported by the installed driver.");
        }
    }

    private static void AddReading(
        int status,
        uint value,
        ICollection<double> values,
        ICollection<string> diagnostics,
        string api)
    {
        if (status == NvmlSuccess)
        {
            values.Add(value);
        }
        else
        {
            diagnostics.Add(Diagnostic(api, status));
        }
    }

    private static GpuSupplementalTelemetry Unavailable(string diagnostic) =>
        new(null, null, null, null, null, diagnostic, diagnostic, diagnostic, diagnostic, diagnostic, "NVIDIA NVML");

    private static string? Join(IEnumerable<string> diagnostics)
    {
        var values = diagnostics.Distinct(StringComparer.Ordinal).ToArray();
        return values.Length == 0 ? null : string.Join("; ", values);
    }

    private static bool IsInteropFailure(Exception exception) => exception is DllNotFoundException
        or EntryPointNotFoundException
        or BadImageFormatException
        or MarshalDirectiveException;

    private static string Diagnostic(string api, int status) =>
        $"{api} returned NVML status {status.ToString(CultureInfo.InvariantCulture)}.";

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct NvmlFanSpeedInfo
        {
            public uint Version;
            public uint Fan;
            public uint Speed;
        }

        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlInitV2();

        [DllImport("nvml.dll", EntryPoint = "nvmlShutdown", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlShutdown();

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetCountV2(out uint deviceCount);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetHandleByIndexV2(uint index, out nint device);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetTemperature(nint device, uint sensorType, out uint temperature);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetPowerUsage(nint device, out uint powerMilliwatts);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetClockInfo", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetClockInfo(nint device, uint clockType, out uint clockMegahertz);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeed", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetFanSpeed(nint device, out uint speedPercent);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeedRPM", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetFanSpeedRpm(nint device, ref NvmlFanSpeedInfo fanSpeed);

        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerManagementLimit", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int NvmlDeviceGetPowerManagementLimit(nint device, out uint limitMilliwatts);
    }
}

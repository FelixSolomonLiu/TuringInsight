// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

public sealed record CpuTemperatureDiagnosisResult(string State, string Detail);

/// <summary>
/// Explains a missing CPU temperature using the applicable direct sensor first. An unsupported
/// Lenovo WMI getter is still included as context, but must not mask the direct LHM failure on
/// a non-Lenovo computer.
/// </summary>
public static class CpuTemperatureDiagnosis
{
    private const string SimulationSensorId = "simulated/cpu/0/temperature/package";

    public static CpuTemperatureDiagnosisResult Diagnose(
        HardwareSnapshot snapshot,
        LocalSensorAccessReadiness readiness,
        bool agentEnabled,
        string agentState)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(readiness);

        var lenovo = Find(snapshot, RuntimeLenovoLegionTelemetryProvider.CpuTemperatureSensorId);
        var direct = Find(snapshot, RuntimeLibreHardwareMonitorProvider.CpuTemperatureSensorId);
        var loopback = Find(snapshot, LibreHardwareMonitorLoopbackProvider.CpuTemperatureSensorId);
        var simulation = Find(snapshot, SimulationSensorId);
        if (IsCurrent(lenovo))
        {
            return new("DIRECT", lenovo!.Diagnostic ?? "Lenovo firmware CPU temperature is current.");
        }

        if (IsCurrent(direct))
        {
            return new("DIRECT", direct!.Diagnostic ?? "Direct LibreHardwareMonitor CPU temperature is current.");
        }

        if (IsCurrent(loopback))
        {
            return new("LOOPBACK", loopback!.Diagnostic ?? "LibreHardwareMonitor loopback CPU temperature is current.");
        }

        if (IsCurrent(simulation))
        {
            return new("SIMULATED", "Simulation mode is enabled; this is not a local CPU temperature.");
        }

        if (lenovo?.Diagnostic == RuntimeLenovoLegionTelemetryProvider.FirmwareAccessDeniedDiagnostic)
        {
            return new("PERMISSION_REQUIRED", Describe("Lenovo WMI", lenovo)!);
        }

        var details = new[]
        {
            Describe("LibreHardwareMonitor", direct),
            Describe("LHM loopback", loopback),
            Describe("Lenovo WMI", lenovo),
        }.Where(static text => text is not null).ToArray();
        var detail = details.Length == 0
            ? readiness.Diagnostic
            : string.Join(" | ", details);
        var state = !readiness.IsHardwareAccessDriverDetected
            ? "DRIVER_MISSING"
            : !agentEnabled
                ? "AGENT_DISABLED"
                : agentState is "FALLBACK" or "START FAILED" or "RESTART REQUIRED"
                    ? "AGENT_UNAVAILABLE"
                    : "FIRMWARE_UNAVAILABLE";
        return new(state, detail);
    }

    private static SensorReading? Find(HardwareSnapshot snapshot, string sensorId) =>
        snapshot.Readings.FirstOrDefault(reading => string.Equals(reading.SensorId, sensorId, StringComparison.Ordinal));

    private static bool IsCurrent(SensorReading? reading) =>
        reading?.Quality is SensorQuality.Good or SensorQuality.Estimated;

    private static string? Describe(string source, SensorReading? reading) =>
        string.IsNullOrWhiteSpace(reading?.Diagnostic) ? null : $"{source}: {reading.Diagnostic}";
}

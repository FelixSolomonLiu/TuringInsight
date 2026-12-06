// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Application;
using HardwareDashboard.Domain;
using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class CpuTemperatureDiagnosisTests
{
    [Fact]
    public void Diagnose_OnNonLenovoComputer_LeadsWithApplicableDirectSensorFailure()
    {
        var now = new DateTimeOffset(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);
        var snapshot = new HardwareSnapshot(
            1, now,
            [
                new HardwareDevice("lenovo-cpu", "lenovo", "CPU", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry),
                new HardwareDevice("lhm-cpu", "lhm", "CPU", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry),
            ],
            [
                new SensorDescriptor(RuntimeLenovoLegionTelemetryProvider.CpuTemperatureSensorId, "lenovo-cpu", "CPU temp", SensorKind.Temperature, SensorUnit.Celsius, -20, 130),
                new SensorDescriptor(RuntimeLibreHardwareMonitorProvider.CpuTemperatureSensorId, "lhm-cpu", "CPU temp", SensorKind.Temperature, SensorUnit.Celsius, -20, 125),
            ],
            [
                new SensorReading(
                    RuntimeLenovoLegionTelemetryProvider.CpuTemperatureSensorId,
                    null, SensorQuality.Unavailable, now,
                    "LENOVO_FAN_METHOD is not present on this firmware."),
                new SensorReading(
                    RuntimeLibreHardwareMonitorProvider.CpuTemperatureSensorId,
                    null, SensorQuality.Unavailable, now,
                    "The optional PawnIO hardware-access driver is not detected."),
            ],
            [
                new ProviderStatus("lenovo", "Lenovo", ProviderHealth.Unavailable),
                new ProviderStatus("lhm", "LHM", ProviderHealth.Unavailable),
            ]);
        var readiness = new LocalSensorAccessReadiness(true, false, "DRIVER NOT DETECTED", "PawnIO missing");

        var diagnosis = CpuTemperatureDiagnosis.Diagnose(snapshot, readiness, agentEnabled: false, agentState: "LOCAL");

        Assert.Equal("DRIVER_MISSING", diagnosis.State);
        Assert.StartsWith("LibreHardwareMonitor:", diagnosis.Detail, StringComparison.Ordinal);
        Assert.Contains("PawnIO", diagnosis.Detail, StringComparison.Ordinal);
        Assert.Contains("LENOVO_FAN_METHOD", diagnosis.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Diagnose_WhenLenovoWmiIsDenied_IdentifiesPermissionBeforeOptionalDriver()
    {
        var now = DateTimeOffset.UtcNow;
        var sensor = RuntimeLenovoLegionTelemetryProvider.CpuTemperatureSensorId;
        var snapshot = new HardwareSnapshot(
            1, now,
            [new HardwareDevice("lenovo-cpu", "lenovo", "CPU", HardwareDeviceKind.Cpu, HardwareCapability.Telemetry)],
            [new SensorDescriptor(sensor, "lenovo-cpu", "CPU temp", SensorKind.Temperature, SensorUnit.Celsius)],
            [new SensorReading(sensor, null, SensorQuality.Unavailable, now,
                "Lenovo firmware WMI access was denied; enable and approve the read-only elevated Agent.")],
            [new ProviderStatus("lenovo", "Lenovo", ProviderHealth.Unavailable)]);
        var readiness = new LocalSensorAccessReadiness(true, false, "DRIVER NOT DETECTED", "PawnIO missing");

        var diagnosis = CpuTemperatureDiagnosis.Diagnose(snapshot, readiness, agentEnabled: false, agentState: "LOCAL");

        Assert.Equal("PERMISSION_REQUIRED", diagnosis.State);
        Assert.StartsWith("Lenovo WMI:", diagnosis.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Diagnose_AgentFallbackIsNotMisreportedAsFirmwareUnavailable()
    {
        var now = DateTimeOffset.UtcNow;
        var snapshot = new HardwareSnapshot(1, now, [], [], [], []);
        var readiness = new LocalSensorAccessReadiness(true, true, "READY", "PawnIO detected");

        var diagnosis = CpuTemperatureDiagnosis.Diagnose(snapshot, readiness, agentEnabled: true, agentState: "FALLBACK");

        Assert.Equal("AGENT_UNAVAILABLE", diagnosis.State);
    }
}

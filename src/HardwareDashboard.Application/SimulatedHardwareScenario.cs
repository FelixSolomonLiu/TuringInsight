namespace HardwareDashboard.Application;

/// <summary>
/// Deterministic, read-only fixtures used to exercise degraded telemetry paths.
/// </summary>
public enum SimulatedHardwareScenario
{
    Normal = 0,
    SensorStale = 1,
    FanDisconnected = 2,
    InvalidReading = 3,
    Hotplug = 4,
}

using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

public static class CollectionStatus
{
    public static bool IsNotApplicable(ProviderStatus provider) =>
        provider.ProviderId == RuntimeLenovoLegionTelemetryProvider.ProviderId &&
        (provider.Diagnostic?.Contains("InvalidClass", StringComparison.OrdinalIgnoreCase) == true ||
         provider.Diagnostic?.Contains("not a Lenovo", StringComparison.OrdinalIgnoreCase) == true);

    public static string Evaluate(IEnumerable<ProviderStatus> providers)
    {
        var applicable = providers.Where(p => p.ProviderId != SimulatedHardwareProvider.ProviderId &&
            !IsNotApplicable(p) && p.ProviderId != LibreHardwareMonitorLoopbackProvider.ProviderId).ToArray();
        if (applicable.Length == 0) return "Waiting";
        if (applicable.Any(p => p.ProviderId == RuntimeSystemTelemetryProvider.ProviderId && p.Health == ProviderHealth.Unavailable)) return "Error";
        if (applicable.All(p => p.Health == ProviderHealth.Unavailable)) return "Error";
        return applicable.All(p => p.Health == ProviderHealth.Healthy) ? "Healthy" : "Degraded";
    }
}

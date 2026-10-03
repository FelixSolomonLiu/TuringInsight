using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.ViewModels;

public sealed record HardwareDeviceItemViewModel(
    string Kind,
    string Name,
    string ManufacturerAndModel,
    string Capabilities,
    string Id)
{
    public static HardwareDeviceItemViewModel From(HardwareDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        var manufacturerAndModel = string.Join(
            " · ",
            new[] { device.Manufacturer, device.Model }
                .Where(static value => !string.IsNullOrWhiteSpace(value)));

        return new HardwareDeviceItemViewModel(
            device.Kind.ToString().ToUpperInvariant(),
            device.Name,
            string.IsNullOrWhiteSpace(manufacturerAndModel) ? "UNSPECIFIED" : manufacturerAndModel,
            FormatCapabilities(device.Capabilities),
            device.Id);
    }

    private static string FormatCapabilities(HardwareCapability capabilities)
    {
        if (capabilities == HardwareCapability.None)
        {
            return "NONE";
        }

        return string.Join(
            " · ",
            Enum.GetValues<HardwareCapability>()
                .Where(capability => capability != HardwareCapability.None && capabilities.HasFlag(capability))
                .Select(static capability => capability.ToString().ToUpperInvariant()));
    }
}

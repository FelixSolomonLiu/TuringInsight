// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.Application.FanControl;

/// <summary>
/// Cross-hardware auto-discovery router combining GPU (NVAPI/ADL2), motherboard (LHM SuperIO /
/// Linux hwmon), SMBIOS-whitelisted OEM WMI adapters (Lenovo/ASUS/Dell/HP), and universal OS
/// thermal-profile fallback (ACPI platform_profile / Windows powercfg).
/// </summary>
public sealed class CombinedFanControlBackend : IFanControlBackend
{
    private readonly object _diagSync = new();
    private readonly List<IFanControlBackend> _backends = [];
    private Dictionary<string, IFanControlBackend> _routes = [];
    private readonly List<string> _diagnostics = [];
    private readonly MachineFingerprint _machine;

    public CombinedFanControlBackend()
    {
        _machine = MachineFingerprintProvider.Read();

        if (OperatingSystem.IsLinux())
        {
            TryAdd("Linux hwmon", () => new Linux.LinuxHwmonFanControlBackend());
            foreach (var adapter in OemThermalAdapterCatalog.CreateMatching(_machine))
            {
                _backends.Add(adapter);
            }
            TryAdd("ACPI platform_profile", () => new SystemThermalProfileBackend());
            return;
        }

        TryAdd("NVAPI", () => new NvidiaFanControlBackend());
        TryAdd("AMD ADLX/ADL2", () => new AmdAdlFanControlBackend());
        TryAdd("Intel IGCL", () => new IntelIgclFanControlBackend());
        TryAdd("Motherboard SuperIO", () => new MotherboardFanControlBackend());

        foreach (var adapter in OemThermalAdapterCatalog.CreateMatching(_machine))
        {
            _backends.Add(adapter);
        }

        TryAdd("Windows powercfg", () => new SystemThermalProfileBackend());
    }

    public MachineFingerprint Machine => _machine;
    public string[] BackendDiagnostics => CollectDiagnostics();
    public string Diagnostic => string.Join(" ", CollectDiagnostics());

    public FanChannel[] Read()
    {
        var channels = new List<FanChannel>();
        var nextRoutes = new Dictionary<string, IFanControlBackend>(StringComparer.Ordinal);
        foreach (var backend in _backends)
        {
            try
            {
                foreach (var channel in backend.Read())
                {
                    channels.Add(channel);
                    nextRoutes[channel.Id] = backend;
                }
            }
            catch (Exception error)
            {
                lock (_diagSync)
                {
                    if (_diagnostics.Count < 16)
                        _diagnostics.Add($"{backend.GetType().Name}: {error.Message}");
                }
            }
        }
        Volatile.Write(ref _routes, nextRoutes);
        return channels.ToArray();
    }

    public void SetDuty(string id, double duty) => Route(id).SetDuty(id, duty);
    public void SetThermalMode(string id, string mode) => Route(id).SetThermalMode(id, mode);
    public void Restore(string id) => Route(id).Restore(id);
    public string? GetGuardianRestoreArgument(string id) =>
        Volatile.Read(ref _routes).TryGetValue(id, out var backend) ? backend.GetGuardianRestoreArgument(id) : null;

    private IFanControlBackend Route(string id) =>
        Volatile.Read(ref _routes).TryGetValue(id, out var backend) ? backend : throw new IOException("控制通道不可用。");

    private void TryAdd(string label, Func<IFanControlBackend> factory)
    {
        try
        {
            _backends.Add(factory());
        }
        catch (Exception error)
        {
            lock (_diagSync)
            {
                _diagnostics.Add($"{label}: {error.Message}");
            }
        }
    }

    private string[] CollectDiagnostics()
    {
        List<string> list;
        lock (_diagSync)
        {
            list = new List<string>(_diagnostics);
        }
        foreach (var backend in _backends)
        {
            var note = backend switch
            {
                Linux.LinuxHwmonFanControlBackend hw => hw.Diagnostic,
                SystemThermalProfileBackend sp => sp.Diagnostic,
                IOemThermalAdapter oem => $"{oem.VendorName}: {oem.Diagnostic}",
                _ => string.Empty,
            };
            if (!string.IsNullOrWhiteSpace(note)) list.Add(note);
        }
        return list.Distinct(StringComparer.Ordinal).Take(20).ToArray();
    }

    public void Dispose()
    {
        foreach (var backend in _backends)
        {
            try { backend.Dispose(); } catch { }
        }
    }
}

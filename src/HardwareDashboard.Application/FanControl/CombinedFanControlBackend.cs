namespace HardwareDashboard.Application.FanControl;

public sealed class CombinedFanControlBackend : IFanControlBackend
{
    private readonly List<IFanControlBackend> _backends = [];
    private readonly Dictionary<string, IFanControlBackend> _routes = [];
    private readonly List<string> _errors = [];
    public CombinedFanControlBackend()
    {
        if (OperatingSystem.IsLinux())
        {
            _backends.Add(new Linux.LinuxHwmonFanControlBackend());
            return;
        }

        try { _backends.Add(new NvidiaFanControlBackend()); }
        catch (Exception error) { _errors.Add("NVAPI: " + error.Message); }
        _backends.Add(new MotherboardFanControlBackend());
    }
    public string Diagnostic => string.Join(" ", _errors.Distinct());
    public FanChannel[] Read()
    {
        var channels = new List<FanChannel>();
        _routes.Clear();
        foreach (var backend in _backends)
        {
            try
            {
                foreach (var channel in backend.Read()) { channels.Add(channel); _routes[channel.Id] = backend; }
            }
            catch (Exception error) { if (_errors.Count < 10) _errors.Add(error.Message); }
        }
        return channels.ToArray();
    }
    public void SetDuty(string id, double duty) => Route(id).SetDuty(id, duty);
    public void Restore(string id) => Route(id).Restore(id);
    private IFanControlBackend Route(string id) => _routes.TryGetValue(id, out var backend) ? backend : throw new IOException("控制通道不可用。");
    public void Dispose() { foreach (var backend in _backends) backend.Dispose(); }
}

using LibreHardwareMonitor.Hardware;

namespace HardwareDashboard.Application.FanControl;

/// <summary>LHM channel identifiers remain unchanged. Fan #N is not relabelled CPU_FAN without wiring proof.</summary>
public sealed class MotherboardFanControlBackend : IFanControlBackend
{
    private readonly object _sync = new();
    private readonly Computer _computer = new() { IsMotherboardEnabled = true, IsControllerEnabled = true, IsCpuEnabled = true };
    private readonly Dictionary<string, (ISensor Control, ISensor Fan)> _mapped = [];
    private readonly Dictionary<string, double> _baseline = [];
    private readonly HashSet<string> _manual = [];
    private bool _opened;
    public FanChannel[] Read()
    {
        lock (_sync)
        {
            if (!_opened) { _computer.Open(); _opened = true; }
            var hardware = new List<IHardware>();
            void Visit(IHardware item)
            {
                item.Update(); hardware.Add(item);
                foreach (var child in item.SubHardware) Visit(child);
            }
            foreach (var item in _computer.Hardware) Visit(item);
            var package = hardware.Where(h => h.HardwareType is HardwareType.Cpu).SelectMany(h => h.Sensors)
                .Where(s => s.SensorType == SensorType.Temperature && s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                .Select(s => s.Value).FirstOrDefault(v => v is > 0 and < 110);
            _mapped.Clear();
            var result = new List<FanChannel>();
            foreach (var item in hardware.Where(h => h.HardwareType is HardwareType.SuperIO or HardwareType.Motherboard))
            foreach (var fan in item.Sensors.Where(s => s.SensorType == SensorType.Fan))
            {
                var matches = item.Sensors.Where(s => s.SensorType == SensorType.Control && s.Index == fan.Index && s.Control is not null).ToArray();
                var control = matches.Length == 1 ? matches[0] : null;
                var id = fan.Identifier.ToString();
                var temperature = package ?? item.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature &&
                    s.Name.Equals("CPU", StringComparison.OrdinalIgnoreCase))?.Value;
                var pump = fan.Name.Contains("pump", StringComparison.OrdinalIgnoreCase);
                var writable = !pump && control?.Value is >= 0 and <= 100 && temperature is > 0 and < 85 && fan.Value is > 0;
                if (control is not null)
                {
                    _mapped[id] = (control, fan);
                }
                var controlMode = control?.Control?.ControlMode;
                var mode = controlMode == ControlMode.Software ? "Manual" : "Automatic";
                result.Add(new(id, fan.Name, item.Name, "LHM / CPU 温度源", temperature, fan.Value, control?.Value,
                    Math.Max(40, control?.Control?.MinSoftwareValue ?? 40), Math.Min(100, control?.Control?.MaxSoftwareValue ?? 100),
                    writable, false, pump ? "水泵通道保持只读，不使用风扇控制策略。" : control is null ? "库未导出唯一可用的 PWM 控制映射，保持只读。" :
                        writable ? "控制器同索引通道已映射；仍需实测升速与恢复。接口保留硬件原名。" : "控制接口存在，但缺少有效温度、输出或转速反馈。",
                    mode,
                    _manual.Contains(id),
                    writable ? FanControlTier.PwmControl : FanControlTier.ReadOnly,
                    BlockedReasonCode: pump ? "PUMP_PROTECTED" : control is null ? "READ_ONLY_FIRMWARE" : writable ? "UNVERIFIED" : "DRIVER_MISSING",
                    ValidationProfile: "SlowRamp"));
            }
            return result.ToArray();
        }
    }
    public void SetDuty(string id, double duty)
    {
        lock (_sync)
        {
            if (!_mapped.TryGetValue(id, out var channel) || !double.IsFinite(duty) || duty is < 40 or > 100)
                throw new ArgumentException("主板通道或输出无效。");
            // Capture pre-takeover baseline on transition from Automatic -> Manual (not cold app start).
            if (!_manual.Contains(id) && channel.Control.Value is { } currentDuty)
            {
                _baseline[id] = currentDuty;
            }
            channel.Control.Control!.SetSoftware((float)duty);
            _manual.Add(id);
        }
    }
    public void Restore(string id)
    {
        lock (_sync)
        {
            if (!_mapped.TryGetValue(id, out var channel)) throw new IOException("主板控制通道已丢失。");
            channel.Control.Control!.SetDefault();
            _manual.Remove(id);
            _baseline.Remove(id);
            if (channel.Control.Control.ControlMode != ControlMode.Default)
            {
                throw new IOException("已请求恢复固件，但控制器尚未回到 Default 自动模式。");
            }
        }
    }

    private int _disposed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        string[] active;
        lock (_sync)
        {
            active = _manual.ToArray();
        }
        foreach (var id in active)
        {
            try { Restore(id); } catch { }
        }
        lock (_sync)
        {
            if (_opened) _computer.Close();
        }
    }
}

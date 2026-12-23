// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using HardwareDashboard.Application.Linux;
using HardwareDashboard.Domain;
using Xunit;

namespace HardwareDashboard.Application.Tests;

public sealed class LinuxCrossPlatformTests : IDisposable
{
    private readonly string _root;

    public LinuxCrossPlatformTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "TuringInsight.LinuxTests." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    private void Write(string relativePath, string content)
    {
        var full = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    [Theory]
    [InlineData("wayland", "wayland-0", ":0", "GNOME", LinuxDisplayServer.Wayland, false)]
    [InlineData("x11", "", ":0", "XFCE", LinuxDisplayServer.X11, true)]
    [InlineData("", "wayland-1", "", "KDE", LinuxDisplayServer.Wayland, false)]
    [InlineData("", "", "", "tty", LinuxDisplayServer.Headless, false)]
    public void WindowingInfo_DetectsX11AndWaylandAccurately(
        string session,
        string waylandDisplay,
        string x11Display,
        string desktop,
        LinuxDisplayServer expected,
        bool expectedEdgeSupport)
    {
        var info = LinuxWindowingInfo.DetectFromEnvironment(session, waylandDisplay, x11Display, desktop);
        Assert.Equal(expected, info.DisplayServer);
        Assert.Equal(expectedEdgeSupport, info.SupportsGlobalEdgePlacement);
    }

    [Fact]
    public void HwmonProvider_ReadsCpuTempFanStorageAndRaplDelta()
    {
        var sys = Path.Combine(_root, "sys");
        Write("sys/class/hwmon/hwmon0/name", "coretemp\n");
        Write("sys/class/hwmon/hwmon0/temp1_label", "Package id 0\n");
        Write("sys/class/hwmon/hwmon0/temp1_input", "57000\n");
        Write("sys/class/hwmon/hwmon1/name", "nct6775\n");
        Write("sys/class/hwmon/hwmon1/fan1_label", "CPU Fan\n");
        Write("sys/class/hwmon/hwmon1/fan1_input", "1450\n");
        Write("sys/class/hwmon/hwmon1/fan2_label", "Chassis Fan\n");
        Write("sys/class/hwmon/hwmon1/fan2_input", "920\n");
        Write("sys/class/hwmon/hwmon2/name", "nvme\n");
        Write("sys/class/hwmon/hwmon2/temp1_label", "Composite\n");
        Write("sys/class/hwmon/hwmon2/temp1_input", "42000\n");
        // Windows NTFS disallows ':' in directory names, so use '-' in the virtual fixture.
        Write("sys/class/powercap/intel-rapl-0/energy_uj", "10000000\n");
        Write("sys/class/powercap/intel-rapl-0/max_energy_range_uj", "262143328850\n");

        var provider = new LinuxHwmonTelemetryProvider(sys);
        var t0 = Stopwatch.GetTimestamp();
        _ = provider.CaptureFromSysRoot(0, DateTimeOffset.UtcNow, t0);

        // Advance energy by 25 Joules over 1.0 second => 25 W package power.
        Write("sys/class/powercap/intel-rapl-0/energy_uj", "35000000\n");
        var snap = provider.CaptureFromSysRoot(1, DateTimeOffset.UtcNow.AddSeconds(1), t0 + Stopwatch.Frequency);

        Assert.Equal(57d, snap.Readings.Single(r => r.SensorId == RuntimeLibreHardwareMonitorProvider.CpuTemperatureSensorId).Value);
        Assert.Equal(1450d, snap.Readings.Single(r => r.SensorId == RuntimeLibreHardwareMonitorProvider.CpuFanSensorId).Value);
        Assert.Equal(920d, snap.Readings.Single(r => r.SensorId == RuntimeLibreHardwareMonitorProvider.ChassisFanSensorId).Value);
        Assert.Equal(42d, snap.Readings.Single(r => r.SensorId == RuntimeLibreHardwareMonitorProvider.StorageTemperatureSensorId).Value);
        var watts = snap.Readings.Single(r => r.SensorId == RuntimeLibreHardwareMonitorProvider.CpuPowerSensorId).Value;
        Assert.NotNull(watts);
        Assert.InRange(watts!.Value, 24.9d, 25.1d);
    }

    [Fact]
    public void ProcessorClockProbe_ReadsCpufreqAndPerCoreProcStatDelta()
    {
        var proc = Path.Combine(_root, "proc");
        var sys = Path.Combine(_root, "sys");
        Write("sys/devices/system/cpu/cpu0/cpufreq/scaling_cur_freq", "4200000\n");
        Write("sys/devices/system/cpu/cpu1/cpufreq/scaling_cur_freq", "3800000\n");
        Write("proc/stat", "cpu  100 0 100 800 0 0 0 0\ncpu0 50 0 50 400 0 0 0 0\ncpu1 20 0 0 480 0 0 0 0\n");

        var probe = new LinuxProcessorClockTelemetryProbe(proc, sys);
        _ = probe.Capture();

        // cpu0: +50 busy / +100 total => 50%; cpu1: +10 busy / +100 total => 10%
        Write("proc/stat", "cpu  150 0 110 940 0 0 0 0\ncpu0 100 0 50 450 0 0 0 0\ncpu1 30 0 0 570 0 0 0 0\n");
        var res = probe.Capture();

        Assert.Equal(4000d, res.Megahertz);
        Assert.NotNull(res.PerLogicalClocks);
        Assert.Equal(2, res.PerLogicalClocks!.Count);
        Assert.InRange(res.PerLogicalClocks[0].PerformancePercent, 49.9d, 50.1d);
        Assert.InRange(res.PerLogicalClocks[1].PerformancePercent, 9.9d, 10.1d);
    }

    [Fact]
    public void GpuProbe_ReadsAmdGpuDrmAndHwmon()
    {
        var sys = Path.Combine(_root, "sys");
        Write("sys/class/drm/card0/device/vendor", "0x1002\n");
        Write("sys/class/drm/card0/device/device", "0x744c\n");
        Write("sys/class/drm/card0/device/uevent", "DRIVER=amdgpu\n");
        Write("sys/class/drm/card0/device/gpu_busy_percent", "63\n");
        Write("sys/class/drm/card0/device/mem_busy_percent", "41\n");
        Write("sys/class/drm/card0/device/mem_info_vram_total", "17179869184\n");
        Write("sys/class/drm/card0/device/mem_info_vram_used", "4294967296\n");
        Write("sys/class/drm/card0/device/hwmon/hwmon3/temp1_input", "55000\n");
        Write("sys/class/drm/card0/device/hwmon/hwmon3/temp2_input", "68000\n");
        Write("sys/class/drm/card0/device/hwmon/hwmon3/power1_average", "145000000\n");
        Write("sys/class/drm/card0/device/hwmon/hwmon3/fan1_input", "1620\n");
        Write("sys/class/drm/card0/device/hwmon/hwmon3/pwm1", "128\n");

        using var probe = new LinuxGpuTelemetryProbe(sys, enableNvml: false);
        var result = probe.Capture();

        var adapter = Assert.Single(result.Adapters);
        Assert.Equal("AMD", adapter.Manufacturer);
        Assert.Equal(63d, adapter.UtilizationPercent);
        Assert.Equal(17179869184UL, adapter.DedicatedMemoryCapacityBytes);
        Assert.Equal(4294967296UL, adapter.DedicatedMemoryUsageBytes);
        Assert.NotNull(result.Supplemental);
        Assert.Equal(55d, result.Supplemental!.TemperatureCelsius);
        Assert.Equal(68d, result.Supplemental.HotSpotTemperatureCelsius);
        Assert.Equal(145d, result.Supplemental.PowerWatts);
        Assert.Equal(1620d, result.Supplemental.FanRpm);
    }

    [Fact]
    public void StorageProbe_FiltersPartitionsAndComputesThroughputDelta()
    {
        var proc = Path.Combine(_root, "proc");
        Assert.True(LinuxStorageTelemetryProbe.IsPhysicalDiskName("nvme0n1"));
        Assert.True(LinuxStorageTelemetryProbe.IsPhysicalDiskName("sda"));
        Assert.False(LinuxStorageTelemetryProbe.IsPhysicalDiskName("nvme0n1p1"));
        Assert.False(LinuxStorageTelemetryProbe.IsPhysicalDiskName("sda1"));
        Assert.False(LinuxStorageTelemetryProbe.IsPhysicalDiskName("loop0"));
        Assert.False(LinuxStorageTelemetryProbe.IsPhysicalDiskName("zram0"));

        Write("proc/diskstats",
            " 259 0 nvme0n1 10 0 1000 100 5 0 200 50 0 100 150\n" +
            " 259 1 nvme0n1p1 10 0 1000 100 5 0 200 50 0 100 150\n" +
            "   7 0 loop0 50 0 5000 10 0 0 0 0 0 10 10\n");

        var probe = new LinuxStorageTelemetryProbe(proc);
        var t0 = Stopwatch.GetTimestamp();
        _ = probe.CaptureAtTimestamp(t0);

        // +2048 read sectors (1 MiB), +1024 write sectors (512 KiB), +250 ms io_ticks over 1.0 s
        Write("proc/diskstats",
            " 259 0 nvme0n1 20 0 3048 140 15 0 1224 110 2 350 250\n" +
            " 259 1 nvme0n1p1 20 0 3048 140 15 0 1224 110 2 350 250\n");

        var result = probe.CaptureAtTimestamp(t0 + Stopwatch.Frequency);
        Assert.NotNull(result.ReadBytesPerSecond);
        Assert.InRange(result.ReadBytesPerSecond!.Value, 1024 * 1024 - 10, 1024 * 1024 + 10);
        Assert.InRange(result.WriteBytesPerSecond!.Value, 512 * 1024 - 10, 512 * 1024 + 10);
        Assert.InRange(result.ActivityPercent!.Value, 24.9d, 25.1d);
        Assert.Equal(2d, result.CurrentQueueLength);
    }

    [Fact]
    public void SystemInventoryReader_ReadsOsCpuMemoryGpuAndStorage()
    {
        var proc = Path.Combine(_root, "proc");
        var sys = Path.Combine(_root, "sys");
        var etc = Path.Combine(_root, "etc");
        Write("etc/os-release", "PRETTY_NAME=\"Ubuntu 24.04.2 LTS\"\n");
        Write("proc/cpuinfo", "vendor_id\t: AuthenticAMD\nmodel name\t: AMD Ryzen 9 7950X\n");
        Write("proc/meminfo", "MemTotal:       32768000 kB\n");
        Write("sys/devices/virtual/dmi/id/board_vendor", "ASUSTeK\n");
        Write("sys/devices/virtual/dmi/id/board_name", "ROG X670E\n");
        Write("sys/class/drm/card0/device/vendor", "0x10de\n");
        Write("sys/class/drm/card0/device/uevent", "DRIVER=nvidia\n");
        Write("sys/block/nvme0n1/size", "1953525168\n");
        Write("sys/block/nvme0n1/device/model", "Samsung SSD 990 PRO\n");

        var os = LinuxSystemInventoryReader.ReadOperatingSystemDescription(etc);
        Assert.Contains("Ubuntu 24.04.2 LTS", os);

        var items = LinuxSystemInventoryReader.ReadDetailedHardware(proc, sys, etc);
        Assert.Contains(items, i => i.Category == HardwareInventoryCategory.Processor && i.Name.Contains("7950X"));
        Assert.Contains(items, i => i.Category == HardwareInventoryCategory.Memory);
        Assert.Contains(items, i => i.Category == HardwareInventoryCategory.Motherboard && i.Name == "ROG X670E");
        Assert.Contains(items, i => i.Category == HardwareInventoryCategory.Graphics && i.Name.Contains("NVIDIA"));
        Assert.Contains(items, i => i.Category == HardwareInventoryCategory.Storage && i.Name.Contains("990 PRO"));
    }

    [Fact]
    public void HwmonFanControlBackend_SavesAndRestoresOriginalEnableMode()
    {
        var sys = Path.Combine(_root, "sys");
        Write("sys/class/hwmon/hwmon1/name", "nct6775\n");
        Write("sys/class/hwmon/hwmon1/temp1_input", "48000\n");
        Write("sys/class/hwmon/hwmon1/fan1_label", "CPU Fan\n");
        Write("sys/class/hwmon/hwmon1/fan1_input", "1200\n");
        Write("sys/class/hwmon/hwmon1/pwm1", "127\n");
        Write("sys/class/hwmon/hwmon1/pwm1_enable", "5\n");

        using var backend = new LinuxHwmonFanControlBackend(sys);
        var channels = backend.Read();
        var ch = Assert.Single(channels);
        Assert.True(ch.HasWriteInterface);
        Assert.Equal("Automatic", ch.Mode);

        backend.SetDuty(ch.Id, 80);
        Assert.Equal("1", File.ReadAllText(Path.Combine(sys, "class/hwmon/hwmon1/pwm1_enable")));
        Assert.Equal("204", File.ReadAllText(Path.Combine(sys, "class/hwmon/hwmon1/pwm1")));

        backend.Restore(ch.Id);
        // Must restore original firmware mode (5), not blindly overwrite with 2!
        Assert.Equal("5", File.ReadAllText(Path.Combine(sys, "class/hwmon/hwmon1/pwm1_enable")));
    }
}

// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Overlay.Animation;

namespace HardwareDashboard.UI.ViewModels;

public partial class MainViewModel
{
    private readonly MetricMotionController _metricMotion = new();
    private readonly MetricReadoutController _metricReadouts = new();
    private double _displayCpuUsage;
    private double _displayCpuTemperature;
    private double _displayCpuPower;
    private double _displayCpuClockMegahertz;
    private double _displayCpuMaxCoreUsage;
    private double _displayCpuFanRpm;
    private double _displayGpuUsage;
    private double _displayGpuTemperature;
    private double _displayGpuPower;
    private double _displayGpuClockMegahertz;
    private double _displayGpuFanRpm;
    private double _displayGpuDedicatedMemoryUsageBytes;
    private double _displayMemoryUsage;
    private double _displayMemoryTemperature;
    private double _displayMemoryUsedBytes;
    private double _displayMemoryAvailableBytes;
    private double _displayMemoryCommittedBytes;
    private double _displayMemoryCachedBytes;
    private double _displayStorageTemperature;
    private double _displayStorageActive;
    private double _displayStorageReadBytesPerSecond;
    private double _displayStorageWriteBytesPerSecond;
    private double _displayStorageResponseMilliseconds;
    private double _displayStorageQueueLength;
    private double _displayNetworkReceiveBytesPerSecond;
    private double _displayNetworkTransmitBytesPerSecond;
    private double _displaySystemDriveFreeSpacePercent;
    private double _displayFrontIntakeFanRpm;
    private double _readoutCpuUsage;
    private double _readoutCpuTemperature;
    private double _readoutCpuPower;
    private double _readoutCpuClockMegahertz;
    private double _readoutCpuMaxCoreUsage;
    private double _readoutCpuFanRpm;
    private double _readoutGpuUsage;
    private double _readoutGpuTemperature;
    private double _readoutGpuPower;
    private double _readoutGpuClockMegahertz;
    private double _readoutGpuFanRpm;
    private double _readoutGpuDedicatedMemoryUsageBytes;
    private double _readoutMemoryUsage;
    private double _readoutMemoryTemperature;
    private double _readoutMemoryUsedBytes;
    private double _readoutMemoryAvailableBytes;
    private double _readoutMemoryCommittedBytes;
    private double _readoutMemoryCachedBytes;
    private double _readoutStorageTemperature;
    private double _readoutStorageActive;
    private double _readoutStorageReadBytesPerSecond;
    private double _readoutStorageWriteBytesPerSecond;
    private double _readoutStorageResponseMilliseconds;
    private double _readoutStorageQueueLength;
    private double _readoutNetworkReceiveBytesPerSecond;
    private double _readoutNetworkTransmitBytesPerSecond;
    private double _readoutSystemDriveFreeSpacePercent;
    private double _readoutFrontIntakeFanRpm;

    public double DisplayCpuUsage { get => _displayCpuUsage; private set => SetProperty(ref _displayCpuUsage, value); }
    public double DisplayCpuTemperature { get => _displayCpuTemperature; private set => SetProperty(ref _displayCpuTemperature, value); }
    public double DisplayCpuPower { get => _displayCpuPower; private set => SetProperty(ref _displayCpuPower, value); }
    public double DisplayCpuClockMegahertz { get => _displayCpuClockMegahertz; private set => SetProperty(ref _displayCpuClockMegahertz, value); }
    public double DisplayCpuMaxCoreUsage { get => _displayCpuMaxCoreUsage; private set => SetProperty(ref _displayCpuMaxCoreUsage, value); }
    public double DisplayCpuFanRpm { get => _displayCpuFanRpm; private set => SetProperty(ref _displayCpuFanRpm, value); }
    public double DisplayGpuUsage { get => _displayGpuUsage; private set => SetProperty(ref _displayGpuUsage, value); }
    public double DisplayGpuTemperature { get => _displayGpuTemperature; private set => SetProperty(ref _displayGpuTemperature, value); }
    public double DisplayGpuPower { get => _displayGpuPower; private set => SetProperty(ref _displayGpuPower, value); }
    public double DisplayGpuClockMegahertz { get => _displayGpuClockMegahertz; private set => SetProperty(ref _displayGpuClockMegahertz, value); }
    public double DisplayGpuFanRpm { get => _displayGpuFanRpm; private set => SetProperty(ref _displayGpuFanRpm, value); }
    public double DisplayGpuDedicatedMemoryUsageBytes { get => _displayGpuDedicatedMemoryUsageBytes; private set => SetProperty(ref _displayGpuDedicatedMemoryUsageBytes, value); }
    public double DisplayMemoryUsage { get => _displayMemoryUsage; private set => SetProperty(ref _displayMemoryUsage, value); }
    public double DisplayMemoryTemperature { get => _displayMemoryTemperature; private set => SetProperty(ref _displayMemoryTemperature, value); }
    public double DisplayMemoryUsedBytes { get => _displayMemoryUsedBytes; private set => SetProperty(ref _displayMemoryUsedBytes, value); }
    public double DisplayMemoryAvailableBytes { get => _displayMemoryAvailableBytes; private set => SetProperty(ref _displayMemoryAvailableBytes, value); }
    public double DisplayMemoryCommittedBytes { get => _displayMemoryCommittedBytes; private set => SetProperty(ref _displayMemoryCommittedBytes, value); }
    public double DisplayMemoryCachedBytes { get => _displayMemoryCachedBytes; private set => SetProperty(ref _displayMemoryCachedBytes, value); }
    public double DisplayStorageTemperature { get => _displayStorageTemperature; private set => SetProperty(ref _displayStorageTemperature, value); }
    public double DisplayStorageActive { get => _displayStorageActive; private set => SetProperty(ref _displayStorageActive, value); }
    public double DisplayStorageReadBytesPerSecond { get => _displayStorageReadBytesPerSecond; private set => SetProperty(ref _displayStorageReadBytesPerSecond, value); }
    public double DisplayStorageWriteBytesPerSecond { get => _displayStorageWriteBytesPerSecond; private set => SetProperty(ref _displayStorageWriteBytesPerSecond, value); }
    public double DisplayStorageResponseMilliseconds { get => _displayStorageResponseMilliseconds; private set => SetProperty(ref _displayStorageResponseMilliseconds, value); }
    public double DisplayStorageQueueLength { get => _displayStorageQueueLength; private set => SetProperty(ref _displayStorageQueueLength, value); }
    public double DisplayNetworkReceiveBytesPerSecond { get => _displayNetworkReceiveBytesPerSecond; private set => SetProperty(ref _displayNetworkReceiveBytesPerSecond, value); }
    public double DisplayNetworkTransmitBytesPerSecond { get => _displayNetworkTransmitBytesPerSecond; private set => SetProperty(ref _displayNetworkTransmitBytesPerSecond, value); }
    public double DisplaySystemDriveFreeSpacePercent { get => _displaySystemDriveFreeSpacePercent; private set => SetProperty(ref _displaySystemDriveFreeSpacePercent, value); }
    public double DisplayFrontIntakeFanRpm { get => _displayFrontIntakeFanRpm; private set => SetProperty(ref _displayFrontIntakeFanRpm, value); }

    public double ReadoutCpuUsage => _readoutCpuUsage;
    public double ReadoutCpuTemperature => _readoutCpuTemperature;
    public double ReadoutCpuPower => _readoutCpuPower;
    public double ReadoutCpuClockMegahertz => _readoutCpuClockMegahertz;
    public double ReadoutCpuMaxCoreUsage => _readoutCpuMaxCoreUsage;
    public double ReadoutCpuFanRpm => _readoutCpuFanRpm;
    public double ReadoutGpuUsage => _readoutGpuUsage;
    public double ReadoutGpuTemperature => _readoutGpuTemperature;
    public double ReadoutGpuPower => _readoutGpuPower;
    public double ReadoutGpuClockMegahertz => _readoutGpuClockMegahertz;
    public double ReadoutGpuFanRpm => _readoutGpuFanRpm;
    public double ReadoutGpuDedicatedMemoryUsageBytes => _readoutGpuDedicatedMemoryUsageBytes;
    public double ReadoutMemoryUsage => _readoutMemoryUsage;
    public double ReadoutMemoryTemperature => _readoutMemoryTemperature;
    public double ReadoutMemoryUsedBytes => _readoutMemoryUsedBytes;
    public double ReadoutMemoryAvailableBytes => _readoutMemoryAvailableBytes;
    public double ReadoutMemoryCommittedBytes => _readoutMemoryCommittedBytes;
    public double ReadoutMemoryCachedBytes => _readoutMemoryCachedBytes;
    public double ReadoutStorageTemperature => _readoutStorageTemperature;
    public double ReadoutStorageActive => _readoutStorageActive;
    public double ReadoutStorageReadBytesPerSecond => _readoutStorageReadBytesPerSecond;
    public double ReadoutStorageWriteBytesPerSecond => _readoutStorageWriteBytesPerSecond;
    public double ReadoutStorageResponseMilliseconds => _readoutStorageResponseMilliseconds;
    public double ReadoutStorageQueueLength => _readoutStorageQueueLength;
    public double ReadoutNetworkReceiveBytesPerSecond => _readoutNetworkReceiveBytesPerSecond;
    public double ReadoutNetworkTransmitBytesPerSecond => _readoutNetworkTransmitBytesPerSecond;
    public double ReadoutSystemDriveFreeSpacePercent => _readoutSystemDriveFreeSpacePercent;
    public double ReadoutFrontIntakeFanRpm => _readoutFrontIntakeFanRpm;

    private void InitializeMetricMotion()
    {
        _metricReadouts.ReadoutsAdvanced += OnMetricReadoutsAdvanced;
    }

    private void RetargetMetricMotion()
    {
        _metricMotion.Retarget(nameof(DisplayCpuUsage), CpuUsage, value => DisplayCpuUsage = value);
        _metricMotion.Retarget(nameof(DisplayCpuTemperature), CpuTemperature, value => DisplayCpuTemperature = value);
        _metricMotion.Retarget(nameof(DisplayCpuPower), CpuPower, value => DisplayCpuPower = value);
        _metricMotion.Retarget(nameof(DisplayCpuClockMegahertz), CpuClockMegahertz, value => DisplayCpuClockMegahertz = value);
        _metricMotion.Retarget(nameof(DisplayCpuMaxCoreUsage), CpuMaxCoreUsage, value => DisplayCpuMaxCoreUsage = value);
        _metricMotion.Retarget(nameof(DisplayCpuFanRpm), CpuFanRpm, value => DisplayCpuFanRpm = value);
        _metricMotion.Retarget(nameof(DisplayGpuUsage), GpuUsage, value => DisplayGpuUsage = value);
        _metricMotion.Retarget(nameof(DisplayGpuTemperature), GpuTemperature, value => DisplayGpuTemperature = value);
        _metricMotion.Retarget(nameof(DisplayGpuPower), GpuPower, value => DisplayGpuPower = value);
        _metricMotion.Retarget(nameof(DisplayGpuClockMegahertz), GpuClockMegahertz, value => DisplayGpuClockMegahertz = value);
        _metricMotion.Retarget(nameof(DisplayGpuFanRpm), GpuFanRpm, value => DisplayGpuFanRpm = value);
        _metricMotion.Retarget(nameof(DisplayGpuDedicatedMemoryUsageBytes), GpuDedicatedMemoryUsageBytes, value => DisplayGpuDedicatedMemoryUsageBytes = value);
        _metricMotion.Retarget(nameof(DisplayMemoryUsage), MemoryUsage, value => DisplayMemoryUsage = value);
        _metricMotion.Retarget(nameof(DisplayMemoryTemperature), MemoryTemperature, value => DisplayMemoryTemperature = value);
        _metricMotion.Retarget(nameof(DisplayMemoryUsedBytes), MemoryUsedBytes, value => DisplayMemoryUsedBytes = value);
        _metricMotion.Retarget(nameof(DisplayMemoryAvailableBytes), MemoryAvailableBytes, value => DisplayMemoryAvailableBytes = value);
        _metricMotion.Retarget(nameof(DisplayMemoryCommittedBytes), MemoryCommittedBytes, value => DisplayMemoryCommittedBytes = value);
        _metricMotion.Retarget(nameof(DisplayMemoryCachedBytes), MemoryCachedBytes, value => DisplayMemoryCachedBytes = value);
        _metricMotion.Retarget(nameof(DisplayStorageTemperature), StorageTemperature, value => DisplayStorageTemperature = value);
        _metricMotion.Retarget(nameof(DisplayStorageActive), StorageActive, value => DisplayStorageActive = value);
        _metricMotion.Retarget(nameof(DisplayStorageReadBytesPerSecond), StorageReadBytesPerSecond, value => DisplayStorageReadBytesPerSecond = value, _metricMotion.DefaultThroughputDuration);
        _metricMotion.Retarget(nameof(DisplayStorageWriteBytesPerSecond), StorageWriteBytesPerSecond, value => DisplayStorageWriteBytesPerSecond = value, _metricMotion.DefaultThroughputDuration);
        _metricMotion.Retarget(nameof(DisplayStorageResponseMilliseconds), StorageResponseMilliseconds, value => DisplayStorageResponseMilliseconds = value);
        _metricMotion.Retarget(nameof(DisplayStorageQueueLength), StorageQueueLength, value => DisplayStorageQueueLength = value);
        _metricMotion.Retarget(nameof(DisplayNetworkReceiveBytesPerSecond), NetworkReceiveBytesPerSecond, value => DisplayNetworkReceiveBytesPerSecond = value, _metricMotion.DefaultThroughputDuration);
        _metricMotion.Retarget(nameof(DisplayNetworkTransmitBytesPerSecond), NetworkTransmitBytesPerSecond, value => DisplayNetworkTransmitBytesPerSecond = value, _metricMotion.DefaultThroughputDuration);
        _metricMotion.Retarget(nameof(DisplaySystemDriveFreeSpacePercent), SystemDriveFreeSpacePercent, value => DisplaySystemDriveFreeSpacePercent = value);
        _metricMotion.Retarget(nameof(DisplayFrontIntakeFanRpm), FrontIntakeFanRpm, value => DisplayFrontIntakeFanRpm = value);

        _metricReadouts.Retarget(nameof(ReadoutCpuUsage), CpuUsage, value => _readoutCpuUsage = value, MetricReadoutCadence.Fast);
        _metricReadouts.Retarget(nameof(ReadoutCpuTemperature), CpuTemperature, value => _readoutCpuTemperature = value, MetricReadoutCadence.Slow, TemperatureRequiresImmediatePresentation);
        _metricReadouts.Retarget(nameof(ReadoutCpuPower), CpuPower, value => _readoutCpuPower = value, MetricReadoutCadence.Medium);
        _metricReadouts.Retarget(nameof(ReadoutCpuClockMegahertz), CpuClockMegahertz, value => _readoutCpuClockMegahertz = value, MetricReadoutCadence.Medium);
        _metricReadouts.Retarget(nameof(ReadoutCpuMaxCoreUsage), CpuMaxCoreUsage, value => _readoutCpuMaxCoreUsage = value, MetricReadoutCadence.Fast);
        _metricReadouts.Retarget(nameof(ReadoutCpuFanRpm), CpuFanRpm, value => _readoutCpuFanRpm = value, MetricReadoutCadence.Slow, FanStopRequiresImmediatePresentation);
        _metricReadouts.Retarget(nameof(ReadoutGpuUsage), GpuUsage, value => _readoutGpuUsage = value, MetricReadoutCadence.Fast);
        _metricReadouts.Retarget(nameof(ReadoutGpuTemperature), GpuTemperature, value => _readoutGpuTemperature = value, MetricReadoutCadence.Slow, TemperatureRequiresImmediatePresentation);
        _metricReadouts.Retarget(nameof(ReadoutGpuPower), GpuPower, value => _readoutGpuPower = value, MetricReadoutCadence.Medium);
        _metricReadouts.Retarget(nameof(ReadoutGpuClockMegahertz), GpuClockMegahertz, value => _readoutGpuClockMegahertz = value, MetricReadoutCadence.Medium);
        _metricReadouts.Retarget(nameof(ReadoutGpuFanRpm), GpuFanRpm, value => _readoutGpuFanRpm = value, MetricReadoutCadence.Slow, FanStopRequiresImmediatePresentation);
        _metricReadouts.Retarget(nameof(ReadoutGpuDedicatedMemoryUsageBytes), GpuDedicatedMemoryUsageBytes, value => _readoutGpuDedicatedMemoryUsageBytes = value, MetricReadoutCadence.Slow);
        _metricReadouts.Retarget(nameof(ReadoutMemoryUsage), MemoryUsage, value => _readoutMemoryUsage = value, MetricReadoutCadence.Slow);
        _metricReadouts.Retarget(nameof(ReadoutMemoryTemperature), MemoryTemperature, value => _readoutMemoryTemperature = value, MetricReadoutCadence.Slow, TemperatureRequiresImmediatePresentation);
        _metricReadouts.Retarget(nameof(ReadoutMemoryUsedBytes), MemoryUsedBytes, value => _readoutMemoryUsedBytes = value, MetricReadoutCadence.Slow);
        _metricReadouts.Retarget(nameof(ReadoutMemoryAvailableBytes), MemoryAvailableBytes, value => _readoutMemoryAvailableBytes = value, MetricReadoutCadence.Slow);
        _metricReadouts.Retarget(nameof(ReadoutMemoryCommittedBytes), MemoryCommittedBytes, value => _readoutMemoryCommittedBytes = value, MetricReadoutCadence.Slow);
        _metricReadouts.Retarget(nameof(ReadoutMemoryCachedBytes), MemoryCachedBytes, value => _readoutMemoryCachedBytes = value, MetricReadoutCadence.Slow);
        _metricReadouts.Retarget(nameof(ReadoutStorageTemperature), StorageTemperature, value => _readoutStorageTemperature = value, MetricReadoutCadence.Slow, TemperatureRequiresImmediatePresentation);
        _metricReadouts.Retarget(nameof(ReadoutStorageActive), StorageActive, value => _readoutStorageActive = value, MetricReadoutCadence.Fast);
        _metricReadouts.Retarget(nameof(ReadoutStorageReadBytesPerSecond), StorageReadBytesPerSecond, value => _readoutStorageReadBytesPerSecond = value, MetricReadoutCadence.Fast);
        _metricReadouts.Retarget(nameof(ReadoutStorageWriteBytesPerSecond), StorageWriteBytesPerSecond, value => _readoutStorageWriteBytesPerSecond = value, MetricReadoutCadence.Fast);
        _metricReadouts.Retarget(nameof(ReadoutStorageResponseMilliseconds), StorageResponseMilliseconds, value => _readoutStorageResponseMilliseconds = value, MetricReadoutCadence.Medium);
        _metricReadouts.Retarget(nameof(ReadoutStorageQueueLength), StorageQueueLength, value => _readoutStorageQueueLength = value, MetricReadoutCadence.Medium);
        _metricReadouts.Retarget(nameof(ReadoutNetworkReceiveBytesPerSecond), NetworkReceiveBytesPerSecond, value => _readoutNetworkReceiveBytesPerSecond = value, MetricReadoutCadence.Fast);
        _metricReadouts.Retarget(nameof(ReadoutNetworkTransmitBytesPerSecond), NetworkTransmitBytesPerSecond, value => _readoutNetworkTransmitBytesPerSecond = value, MetricReadoutCadence.Fast);
        _metricReadouts.Retarget(nameof(ReadoutSystemDriveFreeSpacePercent), SystemDriveFreeSpacePercent, value => _readoutSystemDriveFreeSpacePercent = value, MetricReadoutCadence.Slow);
        _metricReadouts.Retarget(nameof(ReadoutFrontIntakeFanRpm), FrontIntakeFanRpm, value => _readoutFrontIntakeFanRpm = value, MetricReadoutCadence.Slow, FanStopRequiresImmediatePresentation);
    }

    private void OnMetricReadoutsAdvanced(object? sender, EventArgs args)
    {
        NotifyReadingDisplayProperties();
        UpdatePerformanceWindowStats();
        NotifyInsightsProperties();
        NotifyGameHudHardwareValues();
    }

    private static bool TemperatureRequiresImmediatePresentation(double current, double target) =>
        (current < 85d && target >= 85d) || (current < 95d && target >= 95d);

    private static bool FanStopRequiresImmediatePresentation(double current, double target) =>
        current > 0d && target <= 0d;

    private void DisposeMetricMotion()
    {
        _metricMotion.Dispose();
        _metricReadouts.ReadoutsAdvanced -= OnMetricReadoutsAdvanced;
        _metricReadouts.Dispose();
    }

    private void ApplyMetricMotionProfile(string profile)
    {
        _metricMotion.Configure(
            enabled: true,
            MetricMotionController.StandardDuration,
            MetricMotionController.ThroughputDuration);
        _metricReadouts.Configure(profile);
    }
}

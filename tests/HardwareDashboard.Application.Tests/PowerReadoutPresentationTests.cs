using System.Reflection;
using System.Runtime.CompilerServices;
using HardwareDashboard.Application;
using HardwareDashboard.Domain;
using HardwareDashboard.Overlay.ViewModels;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class PowerReadoutPresentationTests
{
    [Fact]
    public void PositiveFractionalGpuPower_IsNotDisplayedAsZeroWatts()
    {
        // Isolate the actual overview getter without starting the sampling thread or hardware.
        var viewModel = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        SetField(viewModel, "_readingQualities", new Dictionary<string, SensorQuality>
        {
            [RuntimeLibreHardwareMonitorProvider.GpuPowerSensorId] = SensorQuality.Good,
        });
        SetField(viewModel, "_activeGpuPowerSensorId", RuntimeLibreHardwareMonitorProvider.GpuPowerSensorId);
        SetField(viewModel, "_readoutGpuPower", 0.4d);

        Assert.Equal("0.4 W", viewModel.GpuPowerText);
    }

    [Fact]
    public void GameOverlay_PreservesPositiveFractionalWatts()
    {
        var method = typeof(OverlayViewModel).GetMethod(
            "FormatPowerUnit",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        Assert.Equal("0.4W", method.Invoke(null, [0.4d]));
        Assert.Equal("--W", method.Invoke(null, [null]));
    }

    private static void SetField(MainViewModel viewModel, string name, object value)
    {
        var field = typeof(MainViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(viewModel, value);
    }
}

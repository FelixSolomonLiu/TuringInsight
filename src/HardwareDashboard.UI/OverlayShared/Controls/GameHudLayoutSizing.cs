// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Layout;
using HardwareDashboard.Contracts;

namespace HardwareDashboard.Overlay.Controls;

/// <summary>
/// Keeps the horizontal HUD compact based on selected fields, while reserving
/// stable space for the largest value in each enabled field. Live digit changes
/// therefore do not resize the bar, but disabling a metric immediately removes
/// its slot.
/// </summary>
public static class GameHudLayoutSizing
{
    /// <summary>
    /// Aligns the visible HUD content inside its intentionally stable, reserved
    /// layout width. This prevents a compact HUD from looking left-shifted when
    /// the user selects screen center or right.
    /// </summary>
    public static HorizontalAlignment ResolveContentAlignment(string position) => position switch
    {
        "TopCenter" => HorizontalAlignment.Center,
        "TopRight" => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Left,
    };

    public static Size ResolveDesignSize(GameOverlaySnapshot snapshot) => snapshot.Layout switch
    {
        "Vertical" => new Size(430, 132),
        "Diagnostic" => new Size(470, 174),
        _ => new Size(CalculateHorizontalWidth(
            snapshot.ShowClock,
            snapshot.ShowFps,
            snapshot.ShowOnePercentLow,
            snapshot.ShowFrameTime,
            snapshot.ShowCpu,
            snapshot.ShowGpu,
            snapshot.ShowMemory,
            snapshot.ShowUtilization,
            snapshot.ShowTemperature,
            snapshot.ShowFrequency,
            snapshot.ShowPower,
            snapshot.ShowFans,
            snapshot.ShowMemoryDetails,
            snapshot.ShowMemoryDataRate,
            snapshot.ShowVram,
            snapshot.ShowFrameTimeGraph), 40),
    };

    public static double CalculateHorizontalWidth(
        bool showClock,
        bool showFps,
        bool showOnePercentLow,
        bool showFrameTime,
        bool showCpu,
        bool showGpu,
        bool showMemory,
        bool showUtilization,
        bool showTemperature,
        bool showFrequency,
        bool showPower,
        bool showFans,
        bool showMemoryDetails,
        bool showMemoryDataRate,
        bool showVram = false,
        bool showFrameTimeGraph = false)
    {
        const double outerPadding = 20d;
        const double segmentGap = 18d;
        var width = outerPadding;
        var segments = 0;
        AddSegment(showClock, 46d, ref width, ref segments);
        AddSegment(showFps, 58d, ref width, ref segments);
        AddSegment(showOnePercentLow, 58d, ref width, ref segments);
        AddSegment(showFrameTime, 74d, ref width, ref segments);
        AddSegment(showFrameTimeGraph, 96d, ref width, ref segments);
        AddSegment(showCpu, CalculateProcessorSegmentWidth(
            showUtilization,
            showTemperature,
            showFrequency,
            showPower,
            showFans,
            vram: false), ref width, ref segments);
        AddSegment(showGpu, CalculateProcessorSegmentWidth(
            showUtilization,
            showTemperature,
            showFrequency,
            showPower,
            showFans,
            showVram), ref width, ref segments);
        AddSegment(showMemory, CalculateMemorySegmentWidth(
            showUtilization,
            showMemoryDetails,
            showMemoryDataRate), ref width, ref segments);
        width += Math.Max(0, segments - 1) * segmentGap;
        return Math.Clamp(Math.Ceiling(width), 320, 1560);
    }

    private static double CalculateProcessorSegmentWidth(
        bool utilization,
        bool temperature,
        bool frequency,
        bool power,
        bool fans,
        bool vram = false)
    {
        var characters = 0;
        var fields = 0;
        AddField(utilization, 4, ref characters, ref fields); // 100%
        AddField(temperature, 5, ref characters, ref fields); // 100°C
        AddField(frequency, 7, ref characters, ref fields); // 4.00GHz
        AddField(power, 5, ref characters, ref fields); // 150W
        AddField(fans, 7, ref characters, ref fields); // 9999RPM
        AddField(vram, 15, ref characters, ref fields); // 11.9GB/16.0GB
        characters += Math.Max(0, fields - 1); // "/"
        return 31 + (characters * 8.7);
    }

    private static double CalculateMemorySegmentWidth(
        bool utilization,
        bool details,
        bool dataRate)
    {
        var characters = 0;
        var fields = 0;
        AddField(utilization, 4, ref characters, ref fields);
        AddField(details, 15, ref characters, ref fields); // 13.9GB/15.9GB
        AddField(dataRate, 7, ref characters, ref fields); // 3.2GT/s
        characters += Math.Max(0, fields - 1);
        return 32 + (characters * 8.7);
    }

    private static void AddSegment(bool enabled, double segmentWidth, ref double width, ref int segments)
    {
        if (!enabled)
        {
            return;
        }

        width += segmentWidth;
        segments++;
    }

    private static void AddField(bool enabled, int width, ref int characters, ref int fields)
    {
        if (!enabled)
        {
            return;
        }

        characters += width;
        fields++;
    }
}

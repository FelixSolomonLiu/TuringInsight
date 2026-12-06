// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.ViewModels;

public sealed partial class FanCurvePreviewPoint : ObservableObject
{
    [ObservableProperty] private decimal? _temperature;
    [ObservableProperty] private decimal? _duty;
}

public sealed partial class FanCurvePreviewModel : ObservableObject
{
    private static readonly (decimal Temperature, decimal Duty)[] DefaultPoints =
        [(35, 25), (55, 40), (70, 65), (85, 100)];

    [ObservableProperty] private decimal? _simulatedTemperature = 65;
    [ObservableProperty] private bool _hasInvalidCurve;
    [ObservableProperty] private string _previewDutyText = "--";
    [ObservableProperty] private IList<Point> _plot = Array.Empty<Point>();

    public IReadOnlyList<FanCurvePreviewPoint> Points { get; }

    public FanCurvePreviewModel()
    {
        Points = DefaultPoints.Select(static point => new FanCurvePreviewPoint
        {
            Temperature = point.Temperature,
            Duty = point.Duty,
        }).ToArray();
        foreach (var point in Points)
        {
            point.PropertyChanged += (_, _) => Evaluate();
        }
        Evaluate();
    }

    partial void OnSimulatedTemperatureChanged(decimal? value) => Evaluate();

    [RelayCommand]
    private void Reset()
    {
        for (var i = 0; i < Points.Count; i++)
        {
            Points[i].Temperature = DefaultPoints[i].Temperature;
            Points[i].Duty = DefaultPoints[i].Duty;
        }
        SimulatedTemperature = 65;
    }

    private void Evaluate()
    {
        try
        {
            var points = Points.Select(static point =>
                point.Temperature is >= 20 and <= 110 && point.Duty is >= 0 and <= 100
                    ? new FanCurvePoint((double)point.Temperature.Value, (double)point.Duty.Value)
                    : throw new ArgumentException("Every curve point must have a temperature and duty."));
            var curve = new FanCurve(points);
            HasInvalidCurve = false;
            Plot = curve.Points.Select(static point => new Point(
                (point.TemperatureCelsius - 20d) / 90d * 1000d, 100d - point.DutyPercent)).ToArray();
            PreviewDutyText = SimulatedTemperature is >= 20 and <= 110
                ? curve.Evaluate((double)SimulatedTemperature.Value).ToString("0.#", CultureInfo.CurrentCulture) + " %"
                : "--";
        }
        catch (ArgumentException)
        {
            HasInvalidCurve = true;
            Plot = Array.Empty<Point>();
            PreviewDutyText = "--";
        }
    }
}

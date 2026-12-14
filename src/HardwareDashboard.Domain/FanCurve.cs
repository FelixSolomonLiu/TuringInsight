using System.Collections.ObjectModel;

namespace HardwareDashboard.Domain;

public readonly record struct FanCurvePoint
{
    [System.Text.Json.Serialization.JsonConstructor]
    public FanCurvePoint(double temperatureCelsius, double dutyPercent)
    {
        ModelGuard.Finite(temperatureCelsius, nameof(temperatureCelsius));
        ModelGuard.Finite(dutyPercent, nameof(dutyPercent));

        if (temperatureCelsius is < -100 or > 200)
        {
            throw new ArgumentOutOfRangeException(
                nameof(temperatureCelsius),
                temperatureCelsius,
                "Temperature must be between -100 and 200 degrees Celsius.");
        }

        if (dutyPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dutyPercent),
                dutyPercent,
                "Duty must be between 0 and 100 percent.");
        }

        TemperatureCelsius = temperatureCelsius;
        DutyPercent = dutyPercent;
    }

    public double TemperatureCelsius { get; }

    public double DutyPercent { get; }
}

/// <summary>
/// A validated, immutable and side-effect-free piecewise-linear fan curve.
/// It calculates a target only; it never writes to hardware.
/// </summary>
public sealed class FanCurve
{
    public FanCurve(IEnumerable<FanCurvePoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);

        var pointArray = points.ToArray();
        if (pointArray.Length < 2)
        {
            throw new ArgumentException("A fan curve requires at least two points.", nameof(points));
        }

        for (var index = 1; index < pointArray.Length; index++)
        {
            var previous = pointArray[index - 1];
            var current = pointArray[index];

            if (current.TemperatureCelsius <= previous.TemperatureCelsius)
            {
                throw new ArgumentException(
                    "Fan curve temperatures must be strictly increasing.",
                    nameof(points));
            }

            if (current.DutyPercent < previous.DutyPercent)
            {
                throw new ArgumentException(
                    "Fan duty cannot decrease as temperature increases.",
                    nameof(points));
            }
        }

        Points = Array.AsReadOnly(pointArray);
    }

    public ReadOnlyCollection<FanCurvePoint> Points { get; }

    public double Evaluate(double temperatureCelsius)
    {
        ModelGuard.Finite(temperatureCelsius, nameof(temperatureCelsius));

        if (temperatureCelsius <= Points[0].TemperatureCelsius)
        {
            return Points[0].DutyPercent;
        }

        if (temperatureCelsius >= Points[^1].TemperatureCelsius)
        {
            return Points[^1].DutyPercent;
        }

        var upperIndex = FindUpperPointIndex(temperatureCelsius);
        var lower = Points[upperIndex - 1];
        var upper = Points[upperIndex];
        var position = (temperatureCelsius - lower.TemperatureCelsius)
            / (upper.TemperatureCelsius - lower.TemperatureCelsius);

        return lower.DutyPercent + ((upper.DutyPercent - lower.DutyPercent) * position);
    }

    private int FindUpperPointIndex(double temperatureCelsius)
    {
        var lowerBound = 1;
        var upperBound = Points.Count - 1;

        while (lowerBound < upperBound)
        {
            var middle = lowerBound + ((upperBound - lowerBound) / 2);
            if (Points[middle].TemperatureCelsius < temperatureCelsius)
            {
                lowerBound = middle + 1;
            }
            else
            {
                upperBound = middle;
            }
        }

        return lowerBound;
    }
}

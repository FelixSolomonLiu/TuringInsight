using HardwareDashboard.Domain;

namespace HardwareDashboard.Domain.Tests;

public sealed class FanCurveTests
{
    private static readonly FanCurve Curve = new(
    [
        new FanCurvePoint(30, 20),
        new FanCurvePoint(50, 40),
        new FanCurvePoint(70, 80),
        new FanCurvePoint(90, 100),
    ]);

    [Theory]
    [InlineData(-20, 20)]
    [InlineData(30, 20)]
    [InlineData(40, 30)]
    [InlineData(50, 40)]
    [InlineData(60, 60)]
    [InlineData(90, 100)]
    [InlineData(150, 100)]
    public void Evaluate_ClampsAndInterpolates(double temperature, double expectedDuty)
    {
        Assert.Equal(expectedDuty, Curve.Evaluate(temperature), 8);
    }

    [Fact]
    public void Constructor_RejectsFewerThanTwoPoints()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new FanCurve([new FanCurvePoint(30, 20)]));

        Assert.Equal("points", exception.ParamName);
    }

    [Fact]
    public void Constructor_RejectsDuplicateOrDescendingTemperatures()
    {
        Assert.Throws<ArgumentException>(() => new FanCurve(
        [
            new FanCurvePoint(40, 30),
            new FanCurvePoint(40, 40),
        ]));

        Assert.Throws<ArgumentException>(() => new FanCurve(
        [
            new FanCurvePoint(50, 30),
            new FanCurvePoint(40, 40),
        ]));
    }

    [Fact]
    public void Constructor_RejectsDutyThatFallsAsTemperatureRises()
    {
        Assert.Throws<ArgumentException>(() => new FanCurve(
        [
            new FanCurvePoint(40, 60),
            new FanCurvePoint(60, 50),
        ]));
    }

    [Theory]
    [InlineData(-101, 20)]
    [InlineData(201, 20)]
    [InlineData(40, -0.01)]
    [InlineData(40, 100.01)]
    public void Point_RejectsOutOfRangeValues(double temperature, double duty)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FanCurvePoint(temperature, duty));
    }

    [Fact]
    public void PointAndEvaluate_RejectNonFiniteValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FanCurvePoint(double.NaN, 20));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FanCurvePoint(40, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => Curve.Evaluate(double.NegativeInfinity));
    }
}

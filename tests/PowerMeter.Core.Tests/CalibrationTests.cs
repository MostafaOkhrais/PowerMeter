using PowerMeter.Core.Measurement;

namespace PowerMeter.Core.Tests;

public class CalibrationTests
{
    private static CalibrationPoint P(double model, double meter, string? state = null) => new(model, meter, state);

    [Fact]
    public void NoPointsLeavesReadingUntouched() =>
        Assert.Equal(42.0, Calibration.Apply(Array.Empty<CalibrationPoint>(), 42.0), 6);

    [Fact]
    public void NarrowSpreadFitsOffsetOnly()
    {
        var points = new[] { P(20, 25), P(22, 27) };
        var (offset, slope) = Calibration.Fit(points);
        Assert.Equal(1.0, slope, 6);
        Assert.Equal(5.0, offset, 6);
    }

    [Fact]
    public void WideSpreadRecoversTheLine()
    {
        var points = new[] { P(20, 26), P(40, 44), P(80, 80), P(60, 62) };
        var line = points.Select(p => p.MeterW).ToArray();
        Assert.InRange(Calibration.Apply(points, 50), 50, 56);
        Assert.Equal(4, line.Length);
    }

    [Fact]
    public void SlopeIsClamped()
    {
        var points = new[] { P(10, 100), P(30, 300) };
        Assert.Equal(Calibration.MaxSlope, Calibration.Fit(points).Slope, 6);
    }

    [Fact]
    public void ErrorNeedsThreePoints()
    {
        Assert.Null(Calibration.ErrorWatts(new[] { P(10, 12), P(30, 33) }));
        Assert.NotNull(Calibration.ErrorWatts(new[] { P(10, 12), P(30, 33), P(60, 64) }));
    }

    [Fact]
    public void PerfectLineHasTinyError()
    {
        var points = new[] { P(10, 12), P(30, 32), P(50, 52), P(70, 72) };
        Assert.True(Calibration.ErrorWatts(points)! < 0.01);
    }

    [Fact]
    public void SameStateReplacesOldPoint()
    {
        var first = Calibration.Add(Array.Empty<CalibrationPoint>(), P(10, 12, "idle"));
        var second = Calibration.Add(first, P(11, 13, "idle"));
        Assert.Single(second);
        Assert.Equal(13, second[0].MeterW);
    }

    [Fact]
    public void KeepsAtMostTwelvePoints()
    {
        IReadOnlyList<CalibrationPoint> points = Array.Empty<CalibrationPoint>();
        for (int i = 0; i < 20; i++) points = Calibration.Add(points, P(i * 5, i * 5 + 1));
        Assert.Equal(Calibration.MaxPoints, points.Count);
    }
}

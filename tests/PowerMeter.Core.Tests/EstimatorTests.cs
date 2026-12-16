using PowerMeter.Core.Measurement;

namespace PowerMeter.Core.Tests;

public class EstimatorTests
{
    private static readonly IReadOnlyList<CalibrationPoint> None = Array.Empty<CalibrationPoint>();
    private static Estimator Make(double? baseW = null) =>
        new(new EstimatorOptions { CpuIdleW = 2, CpuMaxW = 15, GpuMaxW = 0 }, baseW);

    [Fact]
    public void CpuLoadMovesTheReading()
    {
        var e = Make();
        double idle = e.Estimate(new SensorFrame(0), None).Watts;
        double busy = e.Estimate(new SensorFrame(100), None).Watts;
        Assert.True(busy > idle + 10);
    }

    [Fact]
    public void ModelReadingIsLabelledAsModel()
    {
        var r = Make().Estimate(new SensorFrame(50), None);
        Assert.Equal(PowerSource.Model, r.Source);
        Assert.True(r.ErrorWatts >= 2.0);
    }

    [Fact]
    public void CpuCounterTightensTheErrorOnceBaseIsKnown()
    {
        var model = Make(10).Estimate(new SensorFrame(50), None);
        var counter = Make(10).Estimate(new SensorFrame(50, CpuPackageW: 7.5), None);
        Assert.Equal(PowerSource.CpuCounter, counter.Source);
        Assert.True(counter.ErrorWatts / counter.Watts < model.ErrorWatts / model.Watts);
    }

    [Fact]
    public void BatteryDischargeIsTakenAsTheMeasurement()
    {
        var r = Make().Estimate(new SensorFrame(20, OnBattery: true, DischargeW: 18.0), None);
        Assert.Equal(18.0, r.Watts, 6);
        Assert.Equal(PowerSource.Battery, r.Source);
    }

    [Fact]
    public void BaseIsLearnedFromBatteryAndReusedOnMains()
    {
        var e = Make();
        for (int i = 0; i < 400; i++)
            e.Estimate(new SensorFrame(0, CpuPackageW: 2.0, OnBattery: true, DischargeW: 12.0), None);
        double expectedBase = 12.0 - 2.0 / 0.90;
        Assert.InRange(e.BaseW!.Value, expectedBase - 0.1, expectedBase + 0.1);

        double onMains = e.Estimate(new SensorFrame(0, CpuPackageW: 2.0), None).Watts;
        Assert.InRange(onMains, 11.0, 14.5);
    }

    [Fact]
    public void CalibrationShiftsTheReadingAndReportsMeasuredError()
    {
        var e = Make(8);
        var points = new[]
        {
            new CalibrationPoint(10, 15), new CalibrationPoint(20, 25), new CalibrationPoint(30, 35),
        };
        double plain = e.Estimate(new SensorFrame(100), None).Watts;
        var calibrated = e.Estimate(new SensorFrame(100), points);
        Assert.True(calibrated.Watts > plain + 3);
        Assert.True(calibrated.ErrorWatts < 0.5);
    }

    [Fact]
    public void ChargerIsLessEfficientAtLowLoad()
    {
        var e = Make();
        Assert.True(e.ChargerEfficiency(3) < e.ChargerEfficiency(40));
    }
}

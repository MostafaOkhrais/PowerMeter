namespace PowerMeter.Core.Measurement;

public sealed class EstimatorOptions
{
    public double CpuIdleW { get; init; } = 2.0;
    public double CpuMaxW { get; init; } = 15.0;
    public double GpuMaxW { get; init; } = 0.0;
    public double VrmEfficiency { get; init; } = 0.90;
    public double ChargeEfficiency { get; init; } = 0.95;
    public double ChargerEfficiency { get; init; } = 0.90;
    public double ChargerRatedW { get; init; } = 65.0;
    public double DefaultBaseW { get; init; } = 8.0;
}

/// <summary>
/// Turns sensor frames into a whole-system wall-power figure.
/// On battery the gauge gives the real draw and the rest of the machine (screen, board, memory, disk)
/// is learned from what the CPU and GPU do not account for. On mains that learned figure is reused.
/// </summary>
public sealed class Estimator
{
    private const double LearnRate = 0.02;
    private readonly EstimatorOptions _o;

    public Estimator(EstimatorOptions options, double? learnedBaseW = null, int learnedSamples = 0)
    {
        _o = options;
        BaseW = learnedBaseW;
        LearnedSamples = learnedSamples;
    }

    public double? BaseW { get; private set; }
    public int LearnedSamples { get; private set; }

    public PowerReading Estimate(SensorFrame f, IReadOnlyList<CalibrationPoint> calibration)
    {
        double cpu = f.CpuPackageW ?? ModelCpu(f.CpuUtilPct);
        double gpu = f.GpuW ?? _o.GpuMaxW * Math.Clamp(f.GpuUtilPct, 0, 100) / 100.0;

        if (f.OnBattery && f.DischargeW is > 0)
        {
            Learn(f.DischargeW.Value - cpu / _o.VrmEfficiency - gpu);
            return new PowerReading(f.DischargeW.Value, Math.Max(0.5, 0.05 * f.DischargeW.Value), PowerSource.Battery, f.DischargeW.Value);
        }

        double dc = cpu / _o.VrmEfficiency + gpu + (BaseW ?? _o.DefaultBaseW);
        double charge = (f.ChargeW ?? 0.0) / _o.ChargeEfficiency;
        double raw = (dc + charge) / ChargerEfficiency(dc);
        double watts = Calibration.Apply(calibration, raw);

        double? measuredError = Calibration.ErrorWatts(calibration);
        double relative = f.CpuPackageW is not null && BaseW is not null ? 0.12 : 0.25;
        double error = measuredError ?? Math.Max(2.0, relative * watts);
        var source = f.CpuPackageW is not null ? PowerSource.CpuCounter : PowerSource.Model;
        return new PowerReading(watts, error, source, raw);
    }

    public double ModelCpu(double utilPct) =>
        _o.CpuIdleW + (_o.CpuMaxW - _o.CpuIdleW) * Math.Clamp(utilPct, 0, 100) / 100.0;

    public double ChargerEfficiency(double dcW)
    {
        double fraction = Math.Max(0.0, dcW) / Math.Max(30.0, _o.ChargerRatedW);
        return Math.Max(0.5, _o.ChargerEfficiency - 0.10 * Math.Exp(-fraction / 0.12));
    }

    private void Learn(double residualW)
    {
        residualW = Math.Max(0.0, residualW);
        BaseW = BaseW is null ? residualW : BaseW * (1 - LearnRate) + residualW * LearnRate;
        LearnedSamples++;
    }
}

using PowerMeter.Core.Measurement;

namespace PowerMeter.Core.Storage;

/// <param name="TsMs">Unix time of the end of the interval, in milliseconds.</param>
/// <param name="Seconds">Length of the interval the reading covers.</param>
public sealed record PowerSample(long TsMs, double Watts, double CpuW, double GpuW, double ErrorW,
                                 PowerSource Source, bool OnBattery, double Seconds)
{
    public double Wh => Watts * Seconds / 3600.0;
}

public sealed record Bucket(long StartMs, double Wh, double Seconds, double PeakW, double MinW)
{
    public double AverageW => Seconds > 0 ? Wh * 3600.0 / Seconds : 0.0;
}

public sealed record SessionInfo(long Id, string Name, long StartMs, long? EndMs, long LastMs,
                                 double Wh, double Seconds, double PeakW, bool Interrupted)
{
    public double AverageW => Seconds > 0 ? Wh * 3600.0 / Seconds : 0.0;
}

public sealed record AppUsage(string App, double Wh, double ForegroundSeconds);

public sealed record AppHour(long HourMs, string App, double Wh, double ForegroundSeconds);

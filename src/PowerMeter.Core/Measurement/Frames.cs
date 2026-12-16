namespace PowerMeter.Core.Measurement;

public enum PowerSource { Model = 0, CpuCounter = 1, Battery = 2 }

/// <summary>One whole-system power figure with the uncertainty we can honestly attach to it. RawWatts is the figure before plug-meter calibration.</summary>
public readonly record struct PowerReading(double Watts, double ErrorWatts, PowerSource Source, double RawWatts = 0);

/// <summary>Raw values from the sensors for one tick. Null means the sensor is not available.</summary>
public sealed record SensorFrame(
    double CpuUtilPct,
    double? CpuPackageW = null,
    double? GpuW = null,
    double GpuUtilPct = 0,
    bool OnBattery = false,
    double? DischargeW = null,
    double? ChargeW = null);

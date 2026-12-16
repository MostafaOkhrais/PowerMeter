using System.Text.RegularExpressions;

namespace PowerMeter.Core.Sensing;

public readonly record struct BatteryState(bool Present, bool OnMains, bool Charging, bool Discharging,
                                           double? DischargeW, double? ChargeW, int? Percent);

/// <summary>CPU package and discrete GPU power read from hardware counters. Null means the counter is not available.</summary>
public readonly record struct HardwareReading(double? CpuPackageW, double? GpuW, double GpuUtilPct);

/// <summary>Which programs used the CPU and GPU since the last read, and which one is in front.</summary>
public sealed record ProgramFrame(Dictionary<string, double> CpuSeconds, Dictionary<string, double> GpuUtil, string? Foreground);

/// <summary>Everything the engine needs from the operating system. One implementation per platform.</summary>
public interface ISensorSuite : IDisposable
{
    string CpuName { get; }

    /// <summary>Short human-readable state of the hardware counters, shown in the interface.</summary>
    string HardwareStatus { get; }

    /// <summary>Percent busy since the previous call, or null on the first call.</summary>
    double? ReadCpuLoadPct();

    HardwareReading ReadHardware();
    BatteryState ReadBattery();
    ProgramFrame ReadPrograms();

    /// <summary>Raw sensor details for a bug report.</summary>
    string Diagnostics();
}

public static class CpuProfile
{
    /// <summary>Sustained package power from the model suffix (U, H, HQ …). Unknown parts fall back to 25 W.</summary>
    public static double Tdp(string name)
    {
        var m = Regex.Match(name, @"i[3579]-\d{4,5}([A-Z]{0,2})\b")
             is { Success: true } intel ? intel : Regex.Match(name, @"Ryzen\s+\d\s+\d{4}([A-Z]{0,2})\b");
        string suffix = m.Success ? m.Groups[1].Value : "";
        return suffix switch
        {
            "Y" or "M" => 7,
            "U" or "G1" or "G4" or "G7" or "UE" => 15,
            "P" or "HS" => 28,
            "H" or "HQ" or "HK" or "HX" => 45,
            "" when m.Success && name.Contains("Intel") => 65,
            _ => 25,
        };
    }
}

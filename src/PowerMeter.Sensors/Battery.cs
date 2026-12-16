using System.Management;
using System.Runtime.InteropServices;

namespace PowerMeter.Sensors;

public readonly record struct BatteryState(bool Present, bool OnMains, bool Charging, bool Discharging,
                                           double? DischargeW, double? ChargeW, int? Percent);

public sealed class BatteryReader
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    private const double MaxPlausibleMilliwatts = 1_000_000;

    public BatteryState Read()
    {
        bool onMains = true, present = false;
        int? percent = null;
        if (GetSystemPowerStatus(out var s))
        {
            onMains = s.AcLineStatus != 0;
            present = s.BatteryFlag != 128 && s.BatteryFlag != 255;
            if (s.BatteryLifePercent <= 100) percent = s.BatteryLifePercent;
        }

        bool charging = false, discharging = false;
        double? dischargeW = null, chargeW = null;
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryStatus");
            foreach (ManagementObject row in search.Get())
            {
                charging = row["Charging"] is true;
                discharging = row["Discharging"] is true;
                dischargeW = Milliwatts(row["DischargeRate"]);
                chargeW = Milliwatts(row["ChargeRate"]);
                present = true;
                break;
            }
        }
        catch (Exception e) when (e is ManagementException or COMException or InvalidOperationException) { }

        return new BatteryState(present, onMains, charging, discharging, dischargeW, chargeW, percent);
    }

    private static double? Milliwatts(object? raw)
    {
        if (raw is null) return null;
        long mw = Convert.ToInt64(raw);
        return mw > 0 && mw < MaxPlausibleMilliwatts ? mw / 1000.0 : null;
    }

    public static string RawDump()
    {
        var lines = new List<string>();
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryStatus");
            foreach (ManagementObject row in search.Get())
                foreach (var p in row.Properties) lines.Add($"  {p.Name} = {p.Value}");
        }
        catch (Exception e) { lines.Add("  WMI error: " + e.Message); }
        if (lines.Count == 0) lines.Add("  (no BatteryStatus rows)");
        return string.Join(Environment.NewLine, lines);
    }
}

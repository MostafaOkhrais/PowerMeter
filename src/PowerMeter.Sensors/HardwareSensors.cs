using System.Text;
using LibreHardwareMonitor.Hardware;

namespace PowerMeter.Sensors;

public readonly record struct HardwareReading(double? CpuPackageW, double? GpuW, double GpuUtilPct);

/// <summary>
/// CPU package and discrete GPU power through LibreHardwareMonitor. If its driver cannot load,
/// the sensors simply report nothing and <see cref="Status"/> says why, so the rest of the app keeps working.
/// </summary>
public sealed class HardwareSensors : IDisposable
{
    private readonly Computer? _computer;

    public HardwareSensors()
    {
        try
        {
            _computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true };
            _computer.Open();
            Status = "open";
        }
        catch (Exception e)
        {
            _computer = null;
            Status = "failed: " + e.Message;
        }
    }

    public string Status { get; }

    public HardwareReading Read()
    {
        if (_computer is null) return new HardwareReading(null, null, 0);
        double? cpu = null, gpu = null;
        double gpuUtil = 0;
        foreach (var hw in Walk(_computer.Hardware))
        {
            hw.Update();
            bool discrete = hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd;
            foreach (var s in hw.Sensors)
            {
                if (s.Value is not float v) continue;
                if (hw.HardwareType == HardwareType.Cpu && s.SensorType == SensorType.Power && s.Name.Contains("Package"))
                    cpu = v;
                else if (discrete && s.SensorType == SensorType.Power && (gpu is null || s.Name.Contains("Package")))
                    gpu = v;
                else if (discrete && s.SensorType == SensorType.Load && s.Name == "GPU Core")
                    gpuUtil = v;
            }
        }
        return new HardwareReading(cpu is > 0 ? cpu : null, gpu, gpuUtil);
    }

    public string Dump()
    {
        var sb = new StringBuilder();
        sb.AppendLine("driver/library: " + Status);
        if (_computer is null) return sb.ToString();
        foreach (var hw in Walk(_computer.Hardware))
        {
            hw.Update();
            sb.AppendLine($"[{hw.HardwareType}] {hw.Name}");
            foreach (var s in hw.Sensors)
                sb.AppendLine($"    {s.SensorType,-12} {s.Name,-28} {(s.Value is float v ? v.ToString("0.##") : "n/a")}");
        }
        return sb.ToString();
    }

    private static IEnumerable<IHardware> Walk(IEnumerable<IHardware> roots)
    {
        foreach (var h in roots)
        {
            yield return h;
            foreach (var sub in Walk(h.SubHardware)) yield return sub;
        }
    }

    public void Dispose() => _computer?.Close();
}

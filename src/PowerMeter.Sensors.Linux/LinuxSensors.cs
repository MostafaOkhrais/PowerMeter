using System.Diagnostics;
using PowerMeter.Core.Sensing;

namespace PowerMeter.Sensors.Linux;

/// <summary>All Linux sensors behind the one interface the engine uses. The root can be pointed at a fake tree for tests.</summary>
public sealed class LinuxSensors : ISensorSuite
{
    private readonly Files _files;
    private readonly CpuSensors _cpu;
    private readonly BatterySensor _battery;
    private readonly GpuSensors _gpu;
    private readonly ProgramSensors _programs;
    private string _raplStatus = "warming up";

    public LinuxSensors(string root = "/", Func<double>? clock = null)
    {
        clock ??= () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        _files = new Files(root);
        _cpu = new CpuSensors(_files, clock);
        _battery = new BatterySensor(_files);
        _gpu = new GpuSensors(_files, clock);
        _programs = new ProgramSensors(_files, root, clock);
        CpuName = _cpu.Name();
    }

    public string CpuName { get; }
    public string HardwareStatus => "CPU energy counter: " + _raplStatus;

    public double? ReadCpuLoadPct() => _cpu.ReadLoad();

    public HardwareReading ReadHardware()
    {
        double? cpu = _cpu.ReadPackageWatts(out _raplStatus);
        var (gpuW, gpuUtil) = _gpu.Read();
        return new HardwareReading(cpu, gpuW, gpuUtil);
    }

    public BatteryState ReadBattery() => _battery.Read();
    public ProgramFrame ReadPrograms() => _programs.Read();

    public string Diagnostics() => string.Join(Environment.NewLine,
        $"Kernel: {_files.Text("proc/version")}",
        $"Session: {Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "unknown"}",
        $"CPU: {CpuName}",
        "Power supplies:", _battery.Describe(),
        "RAPL:", _cpu.Describe(),
        $"GPU: {_gpu.Describe()}");

    public void Dispose() { }
}

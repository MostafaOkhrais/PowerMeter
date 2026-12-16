using PowerMeter.Core.Sensing;

namespace PowerMeter.Sensors;

/// <summary>All Windows sensors behind the one interface the engine uses.</summary>
public sealed class WindowsSensors : ISensorSuite
{
    private readonly HardwareSensors _hardware = new();
    private readonly BatteryReader _battery = new();
    private readonly CpuLoad _load = new();
    private readonly Programs _programs = new();

    public string CpuName { get; } = CpuInfo.Name();
    public string HardwareStatus => _hardware.Status;
    public double? ReadCpuLoadPct() => _load.Read();
    public HardwareReading ReadHardware() => _hardware.Read();
    public BatteryState ReadBattery() => _battery.Read();
    public ProgramFrame ReadPrograms() => _programs.Read();

    public string Diagnostics() => string.Join(Environment.NewLine,
        $"Windows: {Environment.OSVersion.VersionString}",
        $"CPU: {CpuName}",
        $"Battery now: {_battery.Read()}",
        "BatteryStatus (WMI):", BatteryReader.RawDump(),
        "Sensors:", _hardware.Dump());

    public void Dispose() => _hardware.Dispose();
}

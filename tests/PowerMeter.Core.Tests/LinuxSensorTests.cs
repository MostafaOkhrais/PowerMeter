using PowerMeter.Core.Sensing;
using PowerMeter.Sensors.Linux;

namespace PowerMeter.Core.Tests;

public sealed class LinuxSensorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pm-linux-" + Guid.NewGuid().ToString("N"));
    private double _now;

    private void Put(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private LinuxSensors Sensors() => new(_root, () => _now);

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Fact]
    public void StatLineGivesIdleAndTotalJiffies()
    {
        var parsed = CpuSensors.ParseStat("cpu  100 0 50 800 50 0 0 0 0 0\ncpu0 1 1 1 1 1 0 0 0 0 0\n");
        Assert.Equal((850L, 1000L), parsed!.Value);
    }

    [Fact]
    public void CpuLoadIsTheBusyShareBetweenTwoReads()
    {
        using var s = Sensors();
        Put("proc/stat", "cpu  100 0 100 800 0 0 0 0 0 0\n");
        Assert.Null(s.ReadCpuLoadPct());
        Put("proc/stat", "cpu  200 0 200 900 0 0 0 0 0 0\n");   // 200 busy, 100 idle
        Assert.Equal(200.0 / 300.0 * 100, s.ReadCpuLoadPct()!.Value, 6);
    }

    [Fact]
    public void CpuNameComesFromCpuinfoAndMapsToARating()
    {
        Put("proc/cpuinfo", "processor\t: 0\nmodel name\t: Intel(R) Core(TM) i5-6200U CPU @ 2.30GHz\n");
        using var s = Sensors();
        Assert.Contains("i5-6200U", s.CpuName);
        Assert.Equal(15, CpuProfile.Tdp(s.CpuName));
    }

    [Fact]
    public void DischargingBatteryReportsPowerAndIgnoresPeripherals()
    {
        Put("sys/class/power_supply/BAT0/type", "Battery");
        Put("sys/class/power_supply/BAT0/status", "Discharging");
        Put("sys/class/power_supply/BAT0/power_now", "12345000");
        Put("sys/class/power_supply/BAT0/capacity", "80");
        Put("sys/class/power_supply/AC/type", "Mains");
        Put("sys/class/power_supply/AC/online", "0");
        Put("sys/class/power_supply/hid-mouse/type", "Battery");
        Put("sys/class/power_supply/hid-mouse/scope", "Device");
        Put("sys/class/power_supply/hid-mouse/status", "Discharging");

        var b = Sensors().ReadBattery();
        Assert.True(b.Present);
        Assert.False(b.OnMains);
        Assert.Equal(12.345, b.DischargeW!.Value, 6);
        Assert.Equal(80, b.Percent);
    }

    [Fact]
    public void PowerIsDerivedFromCurrentAndVoltageWhenNotReported()
    {
        Put("sys/class/power_supply/BAT0/type", "Battery");
        Put("sys/class/power_supply/BAT0/status", "Discharging");
        Put("sys/class/power_supply/BAT0/current_now", "1000000");
        Put("sys/class/power_supply/BAT0/voltage_now", "12000000");
        Assert.Equal(12.0, Sensors().ReadBattery().DischargeW!.Value, 6);
    }

    [Fact]
    public void ChargingOnMainsReportsChargePower()
    {
        Put("sys/class/power_supply/BAT0/type", "Battery");
        Put("sys/class/power_supply/BAT0/status", "Charging");
        Put("sys/class/power_supply/BAT0/power_now", "20000000");
        Put("sys/class/power_supply/AC/type", "Mains");
        Put("sys/class/power_supply/AC/online", "1");
        var b = Sensors().ReadBattery();
        Assert.True(b.OnMains);
        Assert.Null(b.DischargeW);
        Assert.Equal(20.0, b.ChargeW!.Value, 6);
    }

    [Fact]
    public void NoBatteryMeansDesktopOnMains()
    {
        var b = Sensors().ReadBattery();
        Assert.False(b.Present);
        Assert.True(b.OnMains);
    }

    [Fact]
    public void PackagePowerIsEnergyDeltaOverTimeAndPlatformDomainIsIgnored()
    {
        if (!OperatingSystem.IsLinux()) return;   // the kernel's directory names contain colons, which Windows forbids
        Put("sys/class/powercap/intel-rapl:0/name", "package-0");
        Put("sys/class/powercap/intel-rapl:0/energy_uj", "1000000");
        Put("sys/class/powercap/intel-rapl:0/max_energy_range_uj", "262143328850");
        Put("sys/class/powercap/intel-rapl:1/name", "psys");
        Put("sys/class/powercap/intel-rapl:1/energy_uj", "5000000");
        Put("sys/class/powercap/intel-rapl:0:0/name", "core");
        Put("sys/class/powercap/intel-rapl:0:0/energy_uj", "700000");

        using var s = Sensors();
        _now = 0;
        Assert.Null(s.ReadHardware().CpuPackageW);
        _now = 2;
        Put("sys/class/powercap/intel-rapl:0/energy_uj", "11000000");
        Put("sys/class/powercap/intel-rapl:1/energy_uj", "99000000");
        Assert.Equal(5.0, s.ReadHardware().CpuPackageW!.Value, 6);
    }

    [Fact]
    public void EnergyCounterWrapIsHandled()
    {
        if (!OperatingSystem.IsLinux()) return;
        Put("sys/class/powercap/intel-rapl:0/name", "package-0");
        Put("sys/class/powercap/intel-rapl:0/max_energy_range_uj", "100000000");
        Put("sys/class/powercap/intel-rapl:0/energy_uj", "95000000");
        using var s = Sensors();
        _now = 0; s.ReadHardware();
        _now = 1;
        Put("sys/class/powercap/intel-rapl:0/energy_uj", "5000000");   // wrapped: 5 + 5 = 10 J in one second
        Assert.Equal(10.0, s.ReadHardware().CpuPackageW!.Value, 6);
    }

    [Fact]
    public void NvidiaOutputIsSummedForPowerAndMaxedForLoad()
    {
        var (watts, util) = GpuSensors.Parse("45.20, 30\n10.00, 5\n");
        Assert.Equal(55.2, watts!.Value, 6);
        Assert.Equal(30, util);
        Assert.Null(GpuSensors.Parse("[N/A], [N/A]\n").Watts);
    }

    [Fact]
    public void ProcessStatWithSpacesAndBracketsInTheNameIsParsed()
    {
        var parsed = ProgramSensors.ParseStat("42 (my (odd) name) S 1 2 3 4 5 6 7 8 9 10 300 200 0 0 20 0 1 0 100 0 0");
        Assert.Equal("my (odd) name", parsed!.Value.Comm);
        Assert.Equal(500, parsed.Value.Ticks);
        Assert.Null(ProgramSensors.ParseStat("garbage"));
    }

    [Fact]
    public void ProgramCpuTimeIsTheTickDeltaBetweenReads()
    {
        using var s = Sensors();
        Put("proc/10/stat", "10 (bash) S 1 2 3 4 5 6 7 8 9 10 60 40 0 0 20 0 1 0 100 0 0");
        Assert.Empty(s.ReadPrograms().CpuSeconds);
        Put("proc/10/stat", "10 (bash) S 1 2 3 4 5 6 7 8 9 10 160 140 0 0 20 0 1 0 100 0 0");   // +200 ticks = 2 s
        Assert.Equal(2.0, s.ReadPrograms().CpuSeconds["bash"], 6);
    }
}

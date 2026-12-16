using PowerMeter.Core.Sensing;

namespace PowerMeter.Sensors.Linux;

/// <summary>Battery and charger state from /sys/class/power_supply.</summary>
internal sealed class BatterySensor
{
    private readonly Files _files;
    public BatterySensor(Files files) => _files = files;

    public BatteryState Read()
    {
        bool mainsOnline = false;
        string? battery = null;
        foreach (var dir in _files.Dirs("sys/class/power_supply"))
        {
            string type = _files.Text(dir + "/type") ?? "";
            if (type == "Battery")
            {
                if (_files.Text(dir + "/scope") != "Device") battery ??= dir; // "Device" is a mouse or keyboard, not the laptop
            }
            else if ((type == "Mains" || type.StartsWith("USB", StringComparison.Ordinal)) && _files.Text(dir + "/online") == "1")
                mainsOnline = true;
        }
        if (battery is null) return new BatteryState(false, true, false, false, null, null, null);

        string status = _files.Text(battery + "/status") ?? "";
        bool discharging = status == "Discharging", charging = status == "Charging";
        double? watts = Watts(battery);
        int? percent = _files.Number(battery + "/capacity") is long c ? (int)c : null;
        return new BatteryState(true, mainsOnline || !discharging, charging, discharging,
                                discharging && watts > 0 ? watts : null, charging && watts > 0 ? watts : null, percent);
    }

    private double? Watts(string dir)
    {
        if (_files.Number(dir + "/power_now") is long microWatts && microWatts != 0) return Math.Abs(microWatts) / 1e6;
        if (_files.Number(dir + "/current_now") is long microAmps && _files.Number(dir + "/voltage_now") is long microVolts)
            return Math.Abs(microAmps / 1e6 * (microVolts / 1e6));
        return null;
    }

    public string Describe()
    {
        var lines = new List<string>();
        foreach (var dir in _files.Dirs("sys/class/power_supply"))
        {
            lines.Add(dir);
            foreach (var name in new[] { "type", "status", "online", "capacity", "power_now", "current_now", "voltage_now", "scope" })
                if (_files.Text(dir + "/" + name) is { } v) lines.Add($"    {name} = {v}");
        }
        return lines.Count == 0 ? "no power supplies found" : string.Join(Environment.NewLine, lines);
    }
}

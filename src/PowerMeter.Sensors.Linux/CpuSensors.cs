using System.Diagnostics;

namespace PowerMeter.Sensors.Linux;

/// <summary>CPU name, utilisation from /proc/stat, and package power from the RAPL energy counters.</summary>
internal sealed class CpuSensors
{
    private readonly Files _files;
    private readonly Func<double> _clock;
    private long _idle, _total;
    private bool _primed;
    private readonly Dictionary<string, (long Energy, double At)> _rapl = new();

    public CpuSensors(Files files, Func<double> clock)
    {
        _files = files;
        _clock = clock;
    }

    public string Name()
    {
        string text = _files.Text("proc/cpuinfo") ?? "";
        foreach (var key in new[] { "model name", "Hardware", "Model" })
            foreach (var line in text.Split('\n'))
                if (line.StartsWith(key, StringComparison.Ordinal) && line.IndexOf(':') is int at and > 0)
                    return line[(at + 1)..].Trim();
        return "";
    }

    /// <summary>Idle and total jiffies from the aggregate "cpu" line.</summary>
    public static (long Idle, long Total)? ParseStat(string? text)
    {
        var line = text?.Split('\n').FirstOrDefault(l => l.StartsWith("cpu ", StringComparison.Ordinal));
        if (line is null) return null;
        var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(s => long.TryParse(s, out long v) ? v : 0).ToArray();
        if (f.Length < 4) return null;
        long idle = f[3] + (f.Length > 4 ? f[4] : 0);              // idle + iowait
        long total = f.Take(8).Sum();                               // user nice system idle iowait irq softirq steal
        return (idle, total);
    }

    public double? ReadLoad()
    {
        if (ParseStat(_files.Text("proc/stat")) is not { } now) return null;
        double? result = null;
        if (_primed && now.Total > _total)
            result = Math.Clamp((1.0 - (double)(now.Idle - _idle) / (now.Total - _total)) * 100.0, 0, 100);
        (_idle, _total, _primed) = (now.Idle, now.Total, true);
        return result;
    }

    /// <summary>Package power in watts from the change in the energy counter since the last call.</summary>
    public double? ReadPackageWatts(out string status)
    {
        var domains = _files.Dirs("sys/class/powercap", "intel-rapl:").Where(d => d.Count(ch => ch == ':') == 1 && (_files.Text(d + "/name") ?? "").StartsWith("package", StringComparison.Ordinal)).ToList();
        if (domains.Count == 0) { status = "not available"; return null; }

        double total = 0;
        bool any = false, denied = false;
        double now = _clock();
        foreach (var dir in domains)
        {
            if (_files.Denied(dir + "/energy_uj")) { denied = true; continue; }
            if (_files.Number(dir + "/energy_uj") is not long energy) continue;
            if (_rapl.TryGetValue(dir, out var before) && now > before.At)
            {
                long delta = energy - before.Energy;
                if (delta < 0) delta += _files.Number(dir + "/max_energy_range_uj") ?? 0;   // the counter wrapped
                if (delta >= 0)
                {
                    total += delta / 1e6 / (now - before.At);
                    any = true;
                }
            }
            _rapl[dir] = (energy, now);
        }
        status = any ? "open" : denied ? "permission denied (needs root or read access to the energy counters)" : "warming up";
        return any && total > 0 ? total : null;
    }

    public string Describe()
    {
        var lines = new List<string>();
        foreach (var dir in _files.Dirs("sys/class/powercap", "intel-rapl"))
            lines.Add($"{dir}: name={_files.Text(dir + "/name")} energy_uj={(_files.Denied(dir + "/energy_uj") ? "permission denied" : _files.Text(dir + "/energy_uj") ?? "n/a")}");
        return lines.Count == 0 ? "no RAPL domains" : string.Join(Environment.NewLine, lines);
    }
}

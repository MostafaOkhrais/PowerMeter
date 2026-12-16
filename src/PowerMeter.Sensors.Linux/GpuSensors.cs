using System.Diagnostics;
using System.Globalization;

namespace PowerMeter.Sensors.Linux;

/// <summary>
/// Discrete GPU power: NVIDIA through nvidia-smi, AMD through the amdgpu hwmon files.
/// Integrated GPUs are left out because their power is already inside the CPU package figure.
/// </summary>
internal sealed class GpuSensors
{
    private const long DiscreteVramBytes = 3L * 1024 * 1024 * 1024;
    private readonly Files _files;
    private readonly Func<double> _clock;
    private double _smiAt = double.NegativeInfinity;
    private (double? Watts, double Util) _smi;
    private bool _smiMissing;

    public GpuSensors(Files files, Func<double> clock)
    {
        _files = files;
        _clock = clock;
    }

    public (double? Watts, double Util) Read()
    {
        double? watts = null;
        double util = 0;
        void Add(double? w, double u)
        {
            if (w is not null) watts = (watts ?? 0) + w;
            util = Math.Max(util, u);
        }

        var nvidia = Nvidia();
        Add(nvidia.Watts, nvidia.Util);
        foreach (var card in _files.Dirs("sys/class/drm", "card").Where(d => !d.Contains('-')))
        {
            string device = card + "/device";
            if (_files.Text(device + "/vendor") != "0x1002" || _files.Number(device + "/mem_info_vram_total") is not long vram || vram < DiscreteVramBytes)
                continue;
            foreach (var hwmon in _files.Dirs(device + "/hwmon", "hwmon"))
            {
                var micro = _files.Number(hwmon + "/power1_average") ?? _files.Number(hwmon + "/power1_input");
                if (micro is long m && m > 0) { Add(m / 1e6, _files.Number(device + "/gpu_busy_percent") ?? 0); break; }
            }
        }
        return (watts, util);
    }

    private (double? Watts, double Util) Nvidia()
    {
        if (_smiMissing) return (null, 0);
        double now = _clock();
        if (now - _smiAt < 4) return _smi;
        _smiAt = now;
        try
        {
            var info = new ProcessStartInfo("nvidia-smi") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("--query-gpu=power.draw,utilization.gpu");
            info.ArgumentList.Add("--format=csv,noheader,nounits");
            using var p = Process.Start(info)!;
            string output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(2000)) { p.Kill(); return _smi = (null, 0); }
            return _smi = Parse(output);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _smiMissing = true;
            return _smi = (null, 0);
        }
    }

    /// <summary>One line per GPU: "power, utilisation". Power is summed, utilisation is the highest.</summary>
    public static (double? Watts, double Util) Parse(string output)
    {
        double? watts = null;
        double util = 0;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length >= 1 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double w) && w > 0)
                watts = (watts ?? 0) + w;
            if (parts.Length >= 2 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double u))
                util = Math.Max(util, u);
        }
        return (watts, util);
    }

    public string Describe() => _smiMissing ? "nvidia-smi not found" : _smi.Watts is double w ? $"NVIDIA {w:0.0} W" : "no discrete GPU power readable";
}

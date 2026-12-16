using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PowerMeter.Sensors;

/// <summary>Which programs used the CPU and GPU since the last call, and which one is in front.</summary>
public sealed class Programs
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    private Dictionary<int, (string Name, double Seconds)> _cpuPrev = new();
    private readonly Dictionary<int, string> _names = new();
    private readonly Dictionary<string, PerformanceCounter> _gpu = new();
    private DateTime _gpuRefreshed = DateTime.MinValue;
    private bool _gpuUnavailable;

    public sealed record Frame(Dictionary<string, double> CpuSeconds, Dictionary<string, double> GpuUtil, string? Foreground);

    public Frame Read()
    {
        var cpu = new Dictionary<string, double>();
        var now = new Dictionary<int, (string, double)>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    string name = p.ProcessName;
                    double seconds = p.TotalProcessorTime.TotalSeconds;
                    now[p.Id] = (name, seconds);
                    _names[p.Id] = name;
                    if (_cpuPrev.TryGetValue(p.Id, out var before) && before.Name == name && seconds > before.Seconds)
                        cpu[name] = cpu.GetValueOrDefault(name) + seconds - before.Seconds;
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            }
        }
        _cpuPrev = now;
        cpu.Remove("Idle");
        return new Frame(cpu, ReadGpu(), Foreground());
    }

    private Dictionary<string, double> ReadGpu()
    {
        var result = new Dictionary<string, double>();
        if (_gpuUnavailable) return result;
        try
        {
            if (DateTime.UtcNow - _gpuRefreshed > TimeSpan.FromSeconds(10)) RefreshGpuCounters();
            foreach (var (instance, counter) in _gpu)
            {
                float v;
                try { v = counter.NextValue(); } catch (InvalidOperationException) { continue; }
                if (v <= 0) continue;
                int at = instance.IndexOf("pid_", StringComparison.Ordinal);
                if (at < 0) continue;
                int end = instance.IndexOf('_', at + 4);
                if (end < 0 || !int.TryParse(instance.AsSpan(at + 4, end - at - 4), out int pid)) continue;
                if (!_names.TryGetValue(pid, out var name)) continue;
                result[name] = result.GetValueOrDefault(name) + v;
            }
        }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _gpuUnavailable = true;
        }
        return result;
    }

    private void RefreshGpuCounters()
    {
        _gpuRefreshed = DateTime.UtcNow;
        if (!PerformanceCounterCategory.Exists("GPU Engine")) { _gpuUnavailable = true; return; }
        var live = new HashSet<string>(new PerformanceCounterCategory("GPU Engine").GetInstanceNames());
        foreach (var gone in _gpu.Keys.Where(k => !live.Contains(k)).ToList())
        {
            _gpu[gone].Dispose();
            _gpu.Remove(gone);
        }
        foreach (var name in live.Where(n => !_gpu.ContainsKey(n)))
        {
            var c = new PerformanceCounter("GPU Engine", "Utilization Percentage", name, readOnly: true);
            try { c.NextValue(); } catch (InvalidOperationException) { c.Dispose(); continue; }
            _gpu[name] = c;
        }
    }

    private static string? Foreground()
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            if (pid == 0) return null;
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }
}

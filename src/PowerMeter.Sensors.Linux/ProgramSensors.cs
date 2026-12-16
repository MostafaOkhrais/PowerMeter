using System.Diagnostics;
using PowerMeter.Core.Sensing;

namespace PowerMeter.Sensors.Linux;

/// <summary>Which programs used the CPU since the last read (from /proc), and which one has focus (X11 only).</summary>
internal sealed class ProgramSensors
{
    private const double TicksPerSecond = 100.0;   // USER_HZ, 100 on every mainstream Linux build
    private readonly Files _files;
    private readonly Func<double> _clock;
    private readonly string _root;
    private Dictionary<int, (string Name, long Ticks)> _previous = new();
    private double _focusAt = double.NegativeInfinity;
    private string? _focus;
    private bool _xpropMissing;

    public ProgramSensors(Files files, string root, Func<double> clock)
    {
        _files = files;
        _root = root;
        _clock = clock;
    }

    /// <summary>User plus system CPU ticks from a /proc/PID/stat line. The name can contain spaces and brackets, so split at the last ")".</summary>
    public static (string Comm, long Ticks)? ParseStat(string? line)
    {
        if (line is null) return null;
        int open = line.IndexOf('('), close = line.LastIndexOf(')');
        if (open < 0 || close < open) return null;
        var rest = line[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // rest[0] is the state; utime and stime are fields 14 and 15 of the full line, i.e. rest[11] and rest[12].
        if (rest.Length < 13 || !long.TryParse(rest[11], out long user) || !long.TryParse(rest[12], out long system)) return null;
        return (line[(open + 1)..close], user + system);
    }

    public ProgramFrame Read()
    {
        var cpu = new Dictionary<string, double>(StringComparer.Ordinal);
        var now = new Dictionary<int, (string, long)>();
        foreach (var dir in _files.Dirs("proc"))
        {
            if (!int.TryParse(System.IO.Path.GetFileName(dir), out int pid)) continue;
            if (ParseStat(_files.Text(dir + "/stat")) is not { } stat) continue;
            string name = Name(pid, stat.Comm);
            now[pid] = (name, stat.Ticks);
            if (_previous.TryGetValue(pid, out var before) && before.Name == name && stat.Ticks > before.Ticks)
                cpu[name] = cpu.GetValueOrDefault(name) + (stat.Ticks - before.Ticks) / TicksPerSecond;
        }
        _previous = now;
        return new ProgramFrame(cpu, new Dictionary<string, double>(), Focus());
    }

    /// <summary>The executable's file name when it can be read, because the kernel's short name is often a thread name.</summary>
    private string Name(int pid, string comm)
    {
        try
        {
            var target = new FileInfo(System.IO.Path.Combine(_root, "proc", pid.ToString(), "exe")).LinkTarget;
            if (!string.IsNullOrEmpty(target)) return System.IO.Path.GetFileName(target.Replace(" (deleted)", ""));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return comm;
    }

    private string? Focus()
    {
        if (_xpropMissing || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
            || Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") == "wayland") return null;
        double at = _clock();
        if (at - _focusAt < 4) return _focus;
        _focusAt = at;
        try
        {
            string? window = Run("xprop", "-root", "_NET_ACTIVE_WINDOW")?.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            string? pidText = window is null or "0x0" ? null : Run("xprop", "-id", window, "_NET_WM_PID")?.Split('=').LastOrDefault()?.Trim();
            return _focus = int.TryParse(pidText, out int pid) && _previous.TryGetValue(pid, out var p) ? p.Name : null;
        }
        catch (System.ComponentModel.Win32Exception) { _xpropMissing = true; return _focus = null; }
    }

    private static string? Run(params string[] command)
    {
        var info = new ProcessStartInfo(command[0]) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in command.Skip(1)) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        string output = p.StandardOutput.ReadToEnd();
        return p.WaitForExit(1500) ? output.Trim() : null;
    }
}

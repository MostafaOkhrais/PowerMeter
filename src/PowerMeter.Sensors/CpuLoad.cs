using System.Runtime.InteropServices;

namespace PowerMeter.Sensors;

/// <summary>Whole-machine CPU utilisation from the kernel's own idle/busy counters.</summary>
public sealed class CpuLoad
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint Low, High; }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    private static ulong Ticks(FileTime t) => ((ulong)t.High << 32) | t.Low;

    private ulong _idle, _total;
    private bool _primed;

    /// <summary>Percent busy since the previous call, or null on the first call.</summary>
    public double? Read()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        ulong i = Ticks(idle), total = Ticks(kernel) + Ticks(user);
        double? result = null;
        if (_primed && total > _total)
            result = Math.Clamp((1.0 - (double)(i - _idle) / (total - _total)) * 100.0, 0, 100);
        (_idle, _total, _primed) = (i, total, true);
        return result;
    }
}

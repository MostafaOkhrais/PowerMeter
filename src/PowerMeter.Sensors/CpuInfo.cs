using Microsoft.Win32;
using PowerMeter.Core.Sensing;

namespace PowerMeter.Sensors;

public static class CpuInfo
{
    public static string Name()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return key?.GetValue("ProcessorNameString") as string ?? "";
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { return ""; }
    }

    public static double Tdp(string name) => CpuProfile.Tdp(name);
}

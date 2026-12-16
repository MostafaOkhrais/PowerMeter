using System.Text.RegularExpressions;
using Microsoft.Win32;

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

    /// <summary>Sustained package power from the model suffix (U, H, HQ …). Unknown parts fall back to 25 W.</summary>
    public static double Tdp(string name)
    {
        var m = Regex.Match(name, @"i[3579]-\d{4,5}([A-Z]{0,2})\b")
             is { Success: true } intel ? intel : Regex.Match(name, @"Ryzen\s+\d\s+\d{4}([A-Z]{0,2})\b");
        string suffix = m.Success ? m.Groups[1].Value : "";
        return suffix switch
        {
            "Y" or "M" => 7,
            "U" or "G1" or "G4" or "G7" or "UE" => 15,
            "P" or "HS" => 28,
            "H" or "HQ" or "HK" or "HX" => 45,
            "" when m.Success && name.Contains("Intel") => 65,
            _ => 25,
        };
    }
}

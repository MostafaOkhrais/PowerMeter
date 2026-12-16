using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace PowerMeter.App;

/// <summary>
/// Starts the program at sign-in through a scheduled task. A program that needs administrator rights
/// cannot start silently from a Run key, and the default task settings would stop it on battery.
/// </summary>
public static class Autostart
{
    private const string TaskName = "PowerMeter";

    public static bool Set(bool enabled)
    {
        try { return enabled ? Create() : Delete(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine("autostart failed: " + e.Message);
            return false;
        }
    }

    public static bool IsEnabled() => Run("/Query", "/TN", TaskName) == 0;

    private static bool Create()
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
        string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name) ?? "";
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers>
                <LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT20S</Delay></LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author">
                <Exec><Command>{SecurityElement.Escape(exe)}</Command><Arguments>--background</Arguments></Exec>
              </Actions>
            </Task>
            """;
        string file = Path.Combine(Path.GetTempPath(), "powermeter-task-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            File.WriteAllText(file, xml, Encoding.Unicode);
            return Run("/Create", "/TN", TaskName, "/XML", file, "/F") == 0;
        }
        finally { try { File.Delete(file); } catch (IOException) { } }
    }

    private static bool Delete() => Run("/Delete", "/TN", TaskName, "/F") == 0 || !IsEnabled();

    private static int Run(params string[] args)
    {
        var info = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit(15000);
        return p.HasExited ? p.ExitCode : -1;
    }
}

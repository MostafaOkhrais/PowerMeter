using System.Diagnostics;
using System.Text;

namespace PowerMeter.Linux;

/// <summary>Things the desktop environment provides: a window for the interface, notifications, and starting at login.</summary>
internal static class Desktop
{
    private static readonly string[] AppWindowBrowsers =
        { "google-chrome", "google-chrome-stable", "chromium", "chromium-browser", "microsoft-edge", "brave-browser", "vivaldi" };

    /// <summary>Opens the interface in its own chromeless window when a Chromium-based browser is installed, otherwise in the default browser.</summary>
    public static void OpenInterface(string url)
    {
        foreach (var browser in AppWindowBrowsers)
            if (Start(browser, $"--app={url}", "--class=PowerMeter")) return;
        Start("xdg-open", url);
    }

    public static void Notify(string title, string text)
    {
        Start("notify-send", "--app-name=Power Meter", "--icon=powermeter", title, text);
    }

    private static string AutostartFile => Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c ? c : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
        "autostart", "powermeter.desktop");

    public static bool SetAutostart(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                if (File.Exists(AutostartFile)) File.Delete(AutostartFile);
                return true;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(AutostartFile)!);
            string exe = Environment.ProcessPath ?? "powermeter";
            File.WriteAllText(AutostartFile, new StringBuilder()
                .AppendLine("[Desktop Entry]")
                .AppendLine("Type=Application")
                .AppendLine("Name=Power Meter")
                .AppendLine($"Exec=\"{exe}\" --background")
                .AppendLine("Icon=powermeter")
                .AppendLine("X-GNOME-Autostart-enabled=true")
                .ToString());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool Start(string program, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) info.ArgumentList.Add(a);
            var p = Process.Start(info);
            if (p is null) return false;
            // A browser that finds the program stays running; one that fails exits at once.
            return !p.WaitForExit(700) || p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}

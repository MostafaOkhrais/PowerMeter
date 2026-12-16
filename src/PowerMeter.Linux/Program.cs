using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using PowerMeter.Host;
using PowerMeter.Sensors.Linux;

namespace PowerMeter.Linux;

internal static class Program
{
    private const int PreferredPort = 47831;

    private static string DataDir => Path.Combine(
        Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } d ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share"),
        "powermeter");

    private static string UrlFile => Path.Combine(DataDir, "running.url");

    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        if (args.Contains("--help") || args.Contains("-h")) { Console.WriteLine(Help); return 0; }
        if (args.Contains("--version")) { Console.WriteLine(typeof(Program).Assembly.GetName().Version?.ToString(3)); return 0; }
        if (args.Contains("--quit")) return Quit();

        Directory.CreateDirectory(DataDir);
        FileStream lockFile;
        try { lockFile = new FileStream(Path.Combine(DataDir, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException)
        {
            // Already running: just bring up its window.
            if (!args.Contains("--background") && File.Exists(UrlFile)) Desktop.OpenInterface(File.ReadAllText(UrlFile).Trim());
            return 0;
        }

        using var _ = lockFile;
        using var stop = new ManualResetEventSlim();
        using var engine = new Engine(DataDir, new LinuxSensors());
        using var server = new Server(engine, new ServerOptions(PreferredPort, "linux", stop.Set));
        File.WriteAllText(UrlFile, server.BaseUrl);

        engine.AlertRaised += alert => Desktop.Notify(alert.Title, alert.Why is null ? alert.Text : alert.Text + "\n" + alert.Why);
        engine.SettingsChanged += (before, after) => { if (before.Autostart != after.Autostart) Desktop.SetAutostart(after.Autostart); };

        using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; stop.Set(); });
        using var intr = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; stop.Set(); });

        Console.WriteLine($"Power Meter is running at {server.BaseUrl}");
        if (!args.Contains("--background")) Desktop.OpenInterface(server.BaseUrl);
        stop.Wait();

        try { File.Delete(UrlFile); } catch (IOException) { }
        return 0;
    }

    private static int Quit()
    {
        if (!File.Exists(UrlFile)) { Console.WriteLine("Power Meter is not running."); return 0; }
        string url = File.ReadAllText(UrlFile).Trim();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            http.DefaultRequestHeaders.Host = new Uri(url).Authority;
            var response = http.PostAsync(url + "/api/quit", new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            Console.WriteLine(response.IsSuccessStatusCode ? "Stopped." : "Could not stop it: " + response.StatusCode);
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            File.Delete(UrlFile);
            Console.WriteLine("Power Meter was not running.");
            return 0;
        }
    }

    private const string Help = """
        Power Meter

          powermeter               start, and open the window (or bring up the running one)
          powermeter --background  start without opening a window
          powermeter --quit        stop the running instance
          powermeter --version

        CPU power needs read access to /sys/class/powercap/intel-rapl*/energy_uj.
        Without it the app still works, with lower accuracy. See the README.
        """;
}

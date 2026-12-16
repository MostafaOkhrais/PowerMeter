using PowerMeter.Host;
using System.Globalization;
using PowerMeter.Sensors;

namespace PowerMeter.App;

internal static class Program
{
    private const string ShowSignalName = @"Local\PowerMeter.Show";

    public static readonly string DataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerMeter");

    [STAThread]
    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var single = new Mutex(true, @"Local\PowerMeter.App", out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ShowSignalName).Set(); }
            catch (WaitHandleCannotBeOpenedException) { }
            return 0;
        }

        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log(e.Exception);

        try
        {
            var engine = new Engine(DataDir, new WindowsSensors());
            var server = new Server(engine);
            Application.Run(new Shell(engine, server, showSignal, args.Contains("--background")));
            return 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log(e);
            MessageBox.Show("ما قدرت أشغّل عدّاد الكهرباء.\nالتفاصيل انحفظت هون:\n" + Path.Combine(DataDir, "error.log"),
                            "عدّاد الكهرباء", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void Log(Exception e)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.AppendAllText(Path.Combine(DataDir, "error.log"), $"{DateTime.Now:s} {e}{Environment.NewLine}");
        }
        catch (IOException) { }
    }
}

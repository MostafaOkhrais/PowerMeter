namespace PowerMeter.App;

internal static class Program
{
    public static readonly string DataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerMeter");

    [STAThread]
    private static void Main()
    {
        using var single = new Mutex(true, @"Local\PowerMeter.App", out bool first);
        if (!first) return;

        ApplicationConfiguration.Initialize();
        var engine = new Engine(DataDir);
        Application.Run(new MainForm(engine));
    }
}

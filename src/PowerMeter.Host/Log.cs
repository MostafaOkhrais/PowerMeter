namespace PowerMeter.Host;

/// <summary>Writes unexpected failures to error.log in the data folder so a problem on someone else's machine can be diagnosed.</summary>
internal static class Log
{
    private static readonly object Gate = new();
    private static string? _path;
    private static readonly Dictionary<string, DateTime> Last = new();

    public static void Init(string dataDir) => _path = System.IO.Path.Combine(dataDir, "error.log");

    public static void Error(string where, Exception e)
    {
        if (_path is null) return;
        lock (Gate)
        {
            // The sampler runs every two seconds, so the same failure is written once a minute at most.
            string key = where + e.GetType().Name + e.Message;
            if (Last.TryGetValue(key, out var at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(1)) return;
            Last[key] = DateTime.UtcNow;
            try
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > 200_000) File.Delete(_path);
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {where}: {e}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static string Tail(int lines = 40)
    {
        try { return _path is not null && File.Exists(_path) ? string.Join(Environment.NewLine, File.ReadLines(_path).TakeLast(lines)) : "(no errors logged)"; }
        catch (IOException) { return "(error log is in use)"; }
    }
}

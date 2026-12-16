namespace PowerMeter.Sensors.Linux;

/// <summary>Reads small kernel files, treating anything missing or unreadable as absent.</summary>
internal sealed class Files
{
    private readonly string _root;
    public Files(string root) => _root = root;

    public string Path(string relative) => System.IO.Path.Combine(_root, relative);

    public string? Text(string relative)
    {
        try { return File.ReadAllText(Path(relative)).Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public long? Number(string relative) => long.TryParse(Text(relative), out long v) ? v : null;

    public bool Denied(string relative)
    {
        try { File.ReadAllText(Path(relative)); return false; }
        catch (UnauthorizedAccessException) { return true; }
        catch (IOException) { return false; }
    }

    public IEnumerable<string> Dirs(string relative, string prefix = "")
    {
        try
        {
            return Directory.GetDirectories(Path(relative))
                            .Where(d => System.IO.Path.GetFileName(d).StartsWith(prefix, StringComparison.Ordinal))
                            .OrderBy(d => d, StringComparer.Ordinal)
                            .Select(d => System.IO.Path.GetRelativePath(_root, d))
                            .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }
}

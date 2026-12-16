namespace PowerMeter.Core.Insights;

public sealed record ThrottleEntry(long LastMs, int Level);

/// <summary>
/// Stops a notification from repeating. Each time the same kind fires again soon after the last time,
/// the wait before it may fire again doubles, up to a week. A quiet week resets it.
/// </summary>
public sealed class Throttle
{
    private static readonly TimeSpan Cap = TimeSpan.FromDays(7);
    private readonly Dictionary<string, ThrottleEntry> _entries;

    public Throttle(IDictionary<string, ThrottleEntry>? saved = null) =>
        _entries = saved is null ? new() : new Dictionary<string, ThrottleEntry>(saved);

    public IReadOnlyDictionary<string, ThrottleEntry> Entries => _entries;

    public TimeSpan Wait(string key, TimeSpan baseWait)
    {
        if (!_entries.TryGetValue(key, out var e)) return TimeSpan.Zero;
        var wait = TimeSpan.FromTicks(baseWait.Ticks * (1L << Math.Min(e.Level, 10)));
        return wait > Cap ? Cap : wait;
    }

    public bool Allow(string key, TimeSpan baseWait, DateTime now)
    {
        if (!_entries.TryGetValue(key, out var e)) return true;
        return Stamp(now) - e.LastMs >= (long)Wait(key, baseWait).TotalMilliseconds;
    }

    public void Mark(string key, TimeSpan baseWait, DateTime now)
    {
        long at = Stamp(now);
        int level = 0;
        if (_entries.TryGetValue(key, out var e))
        {
            long since = at - e.LastMs;
            if (since > (long)Cap.TotalMilliseconds) level = 0;
            else if (since <= (long)(Wait(key, baseWait).TotalMilliseconds * 2)) level = Math.Min(e.Level + 1, 10);
            else level = e.Level;
        }
        _entries[key] = new ThrottleEntry(at, level);
    }

    /// <summary>Forgets entries that have not fired for a long time, so the saved state stays small.</summary>
    public void Prune(DateTime now, TimeSpan olderThan)
    {
        long cut = Stamp(now) - (long)olderThan.TotalMilliseconds;
        foreach (var key in _entries.Where(e => e.Value.LastMs < cut).Select(e => e.Key).ToList()) _entries.Remove(key);
    }

    private static long Stamp(DateTime local) => local.Ticks / TimeSpan.TicksPerMillisecond;
}

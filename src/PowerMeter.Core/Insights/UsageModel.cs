using PowerMeter.Core.Storage;

namespace PowerMeter.Core.Insights;

public sealed record DayTotal(DateOnly Date, double Wh);
public readonly record struct Typical(double Watts, int Samples);

/// <summary>
/// What is normal for this machine: typical draw for each hour of the week and typical energy for a weekday or a weekend day.
/// Rebuilt from stored history, so it needs no storage of its own and keeps adapting as habits change.
/// </summary>
public sealed class UsageModel
{
    public const double MinSlotSeconds = 1800;
    public const double MinDaySeconds = 6 * 3600;

    private readonly List<double>[] _slots = Enumerable.Range(0, 168).Select(_ => new List<double>()).ToArray();
    private readonly List<DayTotal> _days = new();

    public IReadOnlyList<DayTotal> Days => _days;

    public static UsageModel Build(IEnumerable<Bucket> hourly, DateTime localNow, int utcOffsetMinutes)
    {
        var model = new UsageModel();
        var perDay = new Dictionary<DateOnly, double[]>();
        foreach (var b in hourly)
        {
            var local = DateTimeOffset.FromUnixTimeMilliseconds(b.StartMs).UtcDateTime.AddMinutes(utcOffsetMinutes);
            if (b.Seconds >= MinSlotSeconds) model._slots[Slot(local)].Add(b.AverageW);
            var day = DateOnly.FromDateTime(local);
            if (!perDay.TryGetValue(day, out var sums)) perDay[day] = sums = new double[2];
            sums[0] += b.Wh;
            sums[1] += b.Seconds;
        }
        var today = DateOnly.FromDateTime(localNow);
        foreach (var pair in perDay.OrderBy(p => p.Key))
            if (pair.Key < today && pair.Value[1] >= MinDaySeconds) model._days.Add(new DayTotal(pair.Key, pair.Value[0]));
        return model;
    }

    public static int Slot(DateTime local) => (int)local.DayOfWeek * 24 + local.Hour;

    /// <summary>Friday and Saturday, as in Palestine.</summary>
    public static bool IsWeekend(DateOnly day) => day.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday;

    public Typical? TypicalWatts(DateTime local)
    {
        var values = _slots[Slot(local)];
        return values.Count == 0 ? null : new Typical(Median(values), values.Count);
    }

    /// <summary>Typical energy for a day of this kind, leaving out one date (so a day is not compared with itself).</summary>
    public double? TypicalDayWh(bool weekend, DateOnly? except = null)
    {
        var pool = _days.Where(d => d.Date != except).ToList();
        var same = pool.Where(d => IsWeekend(d.Date) == weekend).Select(d => d.Wh).ToList();
        if (same.Count < 2) same = pool.Select(d => d.Wh).ToList();
        return same.Count == 0 ? null : Median(same);
    }

    public int DayCountExcept(DateOnly? except) => _days.Count(d => d.Date != except);

    internal static double Median(IReadOnlyCollection<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        int mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}

/// <summary>What each program normally draws when it is active.</summary>
public sealed class AppModel
{
    public const int MinHours = 3;
    private readonly Dictionary<string, double> _typical = new(StringComparer.OrdinalIgnoreCase);

    public static AppModel Build(IEnumerable<AppHour> rows)
    {
        var model = new AppModel();
        foreach (var group in rows.Where(r => r.Wh >= 0.2).GroupBy(r => r.App, StringComparer.OrdinalIgnoreCase))
        {
            var values = group.Select(r => r.Wh).ToList();
            if (values.Count >= MinHours) model._typical[group.Key] = UsageModel.Median(values);
        }
        return model;
    }

    /// <summary>Typical watts while active (energy in an active hour equals average watts over that hour), or null if not enough history.</summary>
    public double? TypicalWatts(string app) => _typical.TryGetValue(app, out var w) ? w : null;
}

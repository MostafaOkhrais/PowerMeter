namespace PowerMeter.Core;

public sealed record Alert(string Key, string Title, string Text, string Kind = "budget", string? Why = null);

/// <summary>Decides when a notification is worth showing. Each condition fires once per day (or per cooldown) and never during quiet hours.</summary>
public sealed class AlertEngine
{
    private static readonly TimeSpan HighHold = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan HighCooldown = TimeSpan.FromMinutes(30);

    private readonly HashSet<string> _firedToday = new();
    private DateOnly _day;
    private DateTime? _highSince;
    private DateTime _lastHigh = DateTime.MinValue;

    public IReadOnlyList<Alert> Check(Settings s, DateTime now, double watts, double todayCost, double monthCost)
    {
        if (DateOnly.FromDateTime(now) != _day)
        {
            _day = DateOnly.FromDateTime(now);
            _firedToday.Clear();
        }
        var found = new List<Alert>();
        if (!s.Notifications || Quiet(s, now.Hour)) { _highSince = null; return found; }

        Budget(found, "day", "ميزانية اليوم", s.DailyBudget, todayCost, s.Currency);
        Budget(found, "month", "ميزانية الشهر", s.MonthlyBudget, monthCost, s.Currency);

        if (s.HighWatts > 0 && watts >= s.HighWatts)
        {
            _highSince ??= now;
            if (now - _highSince >= HighHold && now - _lastHigh >= HighCooldown)
            {
                _lastHigh = now;
                found.Add(new Alert("high", "سحب عالي", $"الجهاز بيسحب {watts:0} واط من أكثر من 5 دقايق.", "high"));
            }
        }
        else _highSince = null;
        return found;
    }

    private void Budget(List<Alert> found, string id, string label, double budget, double cost, string currency)
    {
        if (budget <= 0) return;
        if (cost >= budget && _firedToday.Add(id + ":over"))
            found.Add(new Alert(id + ":over", label, $"وصلت {cost:0.00} {currency} من {budget:0.00} {currency}."));
        else if (cost >= budget * 0.8 && cost < budget && _firedToday.Add(id + ":near"))
            found.Add(new Alert(id + ":near", label, $"صرت على 80% من الميزانية ({cost:0.00} {currency})."));
    }

    public static bool Quiet(Settings s, int hour) =>
        s.QuietFromHour == s.QuietToHour ? false
        : s.QuietFromHour < s.QuietToHour ? hour >= s.QuietFromHour && hour < s.QuietToHour
        : hour >= s.QuietFromHour || hour < s.QuietToHour;
}

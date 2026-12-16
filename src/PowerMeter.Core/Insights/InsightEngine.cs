using System.Globalization;
using PowerMeter.Core.Storage;

namespace PowerMeter.Core.Insights;

/// <param name="ForegroundSeconds">How long the program was the one in front during the window.</param>
public sealed record AppActivity(string App, double Wh, double ForegroundSeconds);

/// <summary>What happened over roughly the last ten minutes, plus running totals.</summary>
public sealed record InsightInput(DateTime Now, double WindowSeconds, double WindowAvgW,
                                  IReadOnlyList<AppActivity> Apps, double TodayWh, double MonthWh);

/// <summary>
/// Notifications that compare the present with what is normal for this machine: an unusually high draw for the hour,
/// a program hogging power in the background, a budget that will run out early, a summary of yesterday, and a debrief of a session.
/// Every notification says why it fired, and each kind backs off when it repeats.
/// </summary>
public sealed class InsightEngine
{
    public const string Anomaly = "anomaly", Hog = "hog", Forecast = "forecast", Digest = "digest", Session = "session";
    public static readonly string[] Kinds = { Anomaly, Hog, Forecast, Digest, Session };

    public const double MinWindowSeconds = 540;
    public const int MinWeeksForAnomaly = 3;

    private static readonly string[] DayNames = { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };
    private readonly Throttle _throttle;

    public InsightEngine(Throttle throttle) => _throttle = throttle;

    public IReadOnlyList<Alert> Evaluate(Settings s, InsightInput i, UsageModel usage, AppModel apps)
    {
        var found = new List<Alert>();
        if (!s.Notifications || AlertEngine.Quiet(s, i.Now.Hour)) return found;
        foreach (var check in new Func<Alert?>[]
                 {
                     () => Digest_(s, i, usage),
                     () => Forecast_(s, i, usage),
                     () => Anomaly_(s, i, usage),
                     () => Hog_(s, i, apps),
                 })
        {
            var alert = check();
            if (alert is not null) { found.Add(alert); break; } // one at a time: never a pile of notifications
        }
        return found;
    }

    private Alert? Anomaly_(Settings s, InsightInput i, UsageModel usage)
    {
        if (s.IsMuted(Anomaly) || i.WindowSeconds < MinWindowSeconds) return null;
        if (usage.TypicalWatts(i.Now) is not { } typical || typical.Samples < MinWeeksForAnomaly) return null;
        if (i.WindowAvgW < typical.Watts * 1.6 || i.WindowAvgW - typical.Watts < 12) return null;
        var wait = TimeSpan.FromHours(2);
        if (!_throttle.Allow(Anomaly, wait, i.Now)) return null;
        _throttle.Mark(Anomaly, wait, i.Now);

        var top = i.Apps.OrderByDescending(a => a.Wh).FirstOrDefault();
        string text = $"آخر {Minutes(i.WindowSeconds)} دقايق بتسحب {N(i.WindowAvgW)} واط، وعادةً بهالوقت حوالي {N(typical.Watts)}.";
        if (top is not null && top.Wh > 0) text += $" أكثر برنامج مسبّب: {top.App}.";
        return new Alert(Anomaly, "سحبك أعلى من عادتك", text, Anomaly,
                         $"مقارنة مع {typical.Samples} {DayNames[(int)i.Now.DayOfWeek]} سابقة بنفس الساعة.");
    }

    private Alert? Hog_(Settings s, InsightInput i, AppModel apps)
    {
        if (s.IsMuted(Hog) || i.WindowSeconds < MinWindowSeconds) return null;
        foreach (var app in i.Apps.OrderByDescending(a => a.Wh))
        {
            double watts = app.Wh * 3600.0 / i.WindowSeconds;
            if (watts < 6 || app.ForegroundSeconds / i.WindowSeconds >= 0.1) continue;
            double? usual = apps.TypicalWatts(app.App);
            if (usual is null ? watts < 10 : watts < usual * 1.5) continue;

            string key = Hog + ":" + app.App.ToLowerInvariant();
            var wait = TimeSpan.FromHours(3);
            if (!_throttle.Allow(key, wait, i.Now)) continue;
            _throttle.Mark(key, wait, i.Now);

            double share = i.WindowAvgW > 0 ? Math.Min(100, watts / i.WindowAvgW * 100) : 0;
            return new Alert(key, "برنامج بالخلفية بياكل كهربا",
                             $"{app.App} شغّال بالخلفية وبياخد حوالي {N(watts)} واط ({N(share)}% من سحبك). وقّفه إذا مش لازم.", Hog,
                             usual is double u ? $"عادةً بياخد حوالي {N(u)} واط لما بيشتغل." : "ما سجّلنا إله استهلاك مشابه قبل.");
        }
        return null;
    }

    private Alert? Forecast_(Settings s, InsightInput i, UsageModel usage)
    {
        if (s.IsMuted(Forecast) || s.MonthlyBudget <= 0 || usage.Days.Count < 3) return null;
        if (s.Cost(i.MonthWh) >= s.MonthlyBudget) return null; // the budget notification covers that

        var today = DateOnly.FromDateTime(i.Now);
        int daysInMonth = DateTime.DaysInMonth(today.Year, today.Month);
        double todayExpected = Math.Max(i.TodayWh, usage.TypicalDayWh(UsageModel.IsWeekend(today)) ?? 0);
        double running = i.MonthWh - i.TodayWh + todayExpected;
        DateOnly? crosses = s.Cost(running) >= s.MonthlyBudget ? today : null;
        for (int d = today.Day + 1; d <= daysInMonth; d++)
        {
            var date = new DateOnly(today.Year, today.Month, d);
            running += usage.TypicalDayWh(UsageModel.IsWeekend(date)) ?? 0;
            if (crosses is null && s.Cost(running) >= s.MonthlyBudget) crosses = date;
        }
        double projected = s.Cost(running);
        if (crosses is null || projected < s.MonthlyBudget * 1.05) return null;

        var wait = TimeSpan.FromHours(24);
        if (!_throttle.Allow(Forecast, wait, i.Now)) return null;
        _throttle.Mark(Forecast, wait, i.Now);
        return new Alert(Forecast, "ميزانية الشهر",
                         $"بهالمعدّل رح توصل ميزانية الشهر ({N(s.MonthlyBudget, 2)} {s.Currency}) يوم {crosses.Value.Day}. المتوقع آخر الشهر {N(projected, 2)} {s.Currency}.",
                         Forecast, $"محسوب من معدّل {usage.Days.Count} يوم سابقة، مع حساب الجمعة والسبت لحالهم.");
    }

    private Alert? Digest_(Settings s, InsightInput i, UsageModel usage)
    {
        if (s.IsMuted(Digest)) return null;
        var yesterday = DateOnly.FromDateTime(i.Now).AddDays(-1);
        var day = usage.Days.FirstOrDefault(d => d.Date == yesterday);
        if (day is null) return null;
        string key = Digest + ":" + yesterday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (_throttle.Entries.ContainsKey(key)) return null;
        _throttle.Mark(key, TimeSpan.FromDays(1), i.Now);

        string text = $"أمس استهلكت {N(day.Wh / 1000.0, 2)} كيلوواط ساعة ({N(s.Cost(day.Wh), 2)} {s.Currency}).";
        string? why = null;
        var usual = usage.TypicalDayWh(UsageModel.IsWeekend(yesterday), yesterday);
        if (usual is double u && u > 0 && usage.DayCountExcept(yesterday) >= 3)
        {
            double change = (day.Wh - u) / u * 100;
            text += Math.Abs(change) < 8 ? " قريب من عادتك." : change > 0 ? $" أكثر من عادتك بـ {N(change)}%." : $" أقل من عادتك بـ {N(-change)}%.";
            why = $"مقارنة مع عادتك بأيام مثل {DayNames[(int)yesterday.DayOfWeek]} ({N(u / 1000.0, 2)} كيلوواط ساعة).";
        }
        return new Alert(key, "ملخص أمس", text, Digest, why);
    }

    /// <summary>A short debrief when a session ends, compared with the person's earlier sessions.</summary>
    public Alert? DebriefSession(Settings s, SessionInfo ended, IReadOnlyList<SessionInfo> history)
    {
        if (s.IsMuted(Session) || !s.Notifications || ended.Seconds < 120) return null;
        string text = $"{N(ended.Wh / 1000.0, 3)} كيلوواط ساعة ({N(s.Cost(ended.Wh), 3)} {s.Currency})، متوسط {N(ended.AverageW)} واط خلال {Minutes(ended.Seconds)} دقيقة.";
        string? why = null;

        var done = history.Where(h => h.Id != ended.Id && h.EndMs is not null && h.Seconds >= 120).ToList();
        var same = done.Where(h => string.Equals(h.Name, ended.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var pool = same.Count >= 2 ? same : done;
        if (pool.Count >= 2)
        {
            double usual = UsageModel.Median(pool.Select(h => h.AverageW).ToList());
            if (usual > 0)
            {
                double change = (ended.AverageW - usual) / usual * 100;
                text += Math.Abs(change) < 8 ? " نفس معدّل جلساتك." : change > 0 ? $" أعلى من معدّل جلساتك بـ {N(change)}%." : $" أقل من معدّل جلساتك بـ {N(-change)}%.";
                why = same.Count >= 2 ? $"مقارنة مع {same.Count} جلسة سابقة بنفس الاسم." : $"مقارنة مع آخر {pool.Count} جلسات.";
            }
        }
        return new Alert(Session + ":" + ended.Id, $"خلصت جلسة «{ended.Name}»", text, Session, why);
    }

    private static int Minutes(double seconds) => (int)Math.Round(seconds / 60.0);
    private static string N(double v, int decimals = 0) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);
}

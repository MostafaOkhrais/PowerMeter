using PowerMeter.Core;
using PowerMeter.Core.Insights;
using PowerMeter.Core.Storage;

namespace PowerMeter.Core.Tests;

public class InsightTests
{
    // A Wednesday at noon.
    private static readonly DateTime Now = new(2026, 12, 16, 12, 0, 0);

    private static UsageModel History(Func<DateTime, double> wattsAt, int days = 28)
    {
        var rows = new List<Bucket>();
        var first = Now.Date.AddDays(-days);
        for (int h = 0; h < days * 24; h++)
        {
            var at = first.AddHours(h);
            double w = wattsAt(at);
            rows.Add(new Bucket(new DateTimeOffset(at, TimeSpan.Zero).ToUnixTimeMilliseconds(), w, 3600, w, w));
        }
        return UsageModel.Build(rows, Now, 0);
    }

    private static InsightEngine NewEngine() => new(new Throttle());
    private static readonly Settings Quietly = new() { Muted = "digest" };

    private static InsightInput Window(double avgW, DateTime? at = null, params AppActivity[] apps) =>
        new(at ?? Now, 600, avgW, apps, 1000, 20000);

    [Fact]
    public void TypicalWattsIsTheMedianForThatHourOfTheWeek()
    {
        var usage = History(_ => 20);
        var typical = usage.TypicalWatts(Now);
        Assert.NotNull(typical);
        Assert.Equal(20, typical!.Value.Watts, 6);
        Assert.Equal(4, typical.Value.Samples);
    }

    [Fact]
    public void UnusuallyHighDrawFiresOnceAndNamesTheTopProgram()
    {
        var engine = NewEngine();
        var usage = History(_ => 20);
        var apps = new[] { new AppActivity("Premiere", 5, 600) };

        var found = engine.Evaluate(Quietly, Window(50, null, apps), usage, new AppModel());
        var alert = Assert.Single(found);
        Assert.Equal(InsightEngine.Anomaly, alert.Kind);
        Assert.Contains("Premiere", alert.Text);
        Assert.NotNull(alert.Why);

        Assert.Empty(engine.Evaluate(Quietly, Window(50, Now.AddMinutes(5), apps), usage, new AppModel()));
    }

    [Fact]
    public void NormalDrawAndMissingHistoryStaySilent()
    {
        var engine = NewEngine();
        Assert.Empty(engine.Evaluate(Quietly, Window(25), History(_ => 20), new AppModel()));
        Assert.Empty(engine.Evaluate(Quietly, Window(80), new UsageModel(), new AppModel()));
    }

    [Fact]
    public void BackgroundProgramIsFlaggedButAForegroundOneIsNot()
    {
        var usage = new UsageModel();
        var hidden = new[] { new AppActivity("Premiere", 2.0, 0) };      // 12 W over ten minutes, never in front
        var visible = new[] { new AppActivity("Premiere", 2.0, 400) };

        var found = NewEngine().Evaluate(Quietly, Window(20, null, hidden), usage, new AppModel());
        Assert.Equal(InsightEngine.Hog, Assert.Single(found).Kind);
        Assert.Empty(NewEngine().Evaluate(Quietly, Window(20, null, visible), usage, new AppModel()));
    }

    [Fact]
    public void RepeatedNoticeWaitsLongerEachTime()
    {
        var engine = NewEngine();
        var usage = new UsageModel();
        var hidden = new[] { new AppActivity("Premiere", 2.0, 0) };
        InsightInput At(DateTime t) => Window(20, t, hidden);

        var t0 = Now;
        Assert.Single(engine.Evaluate(Quietly, At(t0), usage, new AppModel()));
        Assert.Empty(engine.Evaluate(Quietly, At(t0.AddHours(2)), usage, new AppModel()));

        var t1 = t0.AddHours(3).AddMinutes(1);
        Assert.Single(engine.Evaluate(Quietly, At(t1), usage, new AppModel()));

        Assert.Empty(engine.Evaluate(Quietly, At(t1.AddHours(3).AddMinutes(1)), usage, new AppModel()));
        Assert.Single(engine.Evaluate(Quietly, At(t1.AddHours(6).AddMinutes(1)), usage, new AppModel()));
    }

    [Fact]
    public void ProgramThatIsAlwaysHeavyIsNotNagged()
    {
        var rows = Enumerable.Range(0, 10).Select(i => new AppHour(i * 3_600_000L, "Premiere", 12, 0));
        var model = AppModel.Build(rows);
        var hidden = new[] { new AppActivity("Premiere", 2.0, 0) };
        Assert.Empty(NewEngine().Evaluate(Quietly, Window(20, null, hidden), new UsageModel(), model));
    }

    [Fact]
    public void BudgetForecastNamesTheDayItRunsOut()
    {
        var usage = History(_ => 100);                                       // 2.4 kWh a day, 1.44 at 0.6 per kWh
        var s = new Settings { Muted = "digest", MonthlyBudget = 30 };
        var input = new InsightInput(Now, 0, 0, Array.Empty<AppActivity>(), 1000, 36000);

        var alert = Assert.Single(NewEngine().Evaluate(s, input, usage, new AppModel()));
        Assert.Equal(InsightEngine.Forecast, alert.Kind);
        Assert.Contains("يوم 22", alert.Text);

        var roomy = new Settings { Muted = "digest", MonthlyBudget = 100 };
        Assert.Empty(NewEngine().Evaluate(roomy, input, usage, new AppModel()));
    }

    [Fact]
    public void YesterdaySummaryComparesWithAnOrdinaryDayAndIsSentOnce()
    {
        var yesterday = Now.Date.AddDays(-1);
        var usage = History(at => at.Date == yesterday ? 150 : 100);
        var engine = NewEngine();

        var alert = Assert.Single(engine.Evaluate(new Settings(), Window(25), usage, new AppModel()));
        Assert.Equal(InsightEngine.Digest, alert.Kind);
        Assert.Contains("أكثر من عادتك بـ 50%", alert.Text);
        Assert.Empty(engine.Evaluate(new Settings(), Window(25, Now.AddMinutes(1)), usage, new AppModel()));
    }

    [Fact]
    public void MutedKindsAndQuietHoursProduceNothing()
    {
        var usage = History(_ => 20);
        var muted = new Settings { Muted = "anomaly,digest" };
        Assert.Empty(NewEngine().Evaluate(muted, Window(50), usage, new AppModel()));

        var night = new DateTime(2026, 12, 16, 2, 0, 0);
        Assert.Empty(NewEngine().Evaluate(Quietly, Window(50, night), History(_ => 20), new AppModel()));
    }

    private static SessionInfo Done(long id, string name, double avgW) =>
        new(id, name, 0, 3_600_000, 3_600_000, avgW, 3600, avgW * 2, false);

    [Fact]
    public void SessionDebriefComparesWithEarlierSessions()
    {
        var history = new[] { Done(1, "Render", 40), Done(2, "Render", 40), Done(3, "Render", 40) };
        var ended = Done(4, "Render", 60);

        var alert = NewEngine().DebriefSession(new Settings(), ended, history.Append(ended).ToList());
        Assert.NotNull(alert);
        Assert.Contains("أعلى من معدّل جلساتك بـ 50%", alert!.Text);
        Assert.Contains("3 جلسة سابقة", alert.Why);
    }

    [Fact]
    public void VeryShortSessionsGetNoDebrief()
    {
        var tiny = new SessionInfo(1, "x", 0, 60_000, 60_000, 1, 60, 5, false);
        Assert.Null(NewEngine().DebriefSession(new Settings(), tiny, new[] { tiny }));
    }

    [Fact]
    public void MutedListKeepsOnlyKnownKinds()
    {
        Assert.Equal("anomaly", new Settings { Muted = "anomaly,bogus,anomaly" }.Validated().Muted);
    }

    [Fact]
    public void ThrottleResetsAfterAQuietWeek()
    {
        var throttle = new Throttle();
        var wait = TimeSpan.FromHours(1);
        throttle.Mark("k", wait, Now);
        throttle.Mark("k", wait, Now.AddHours(1).AddMinutes(1));
        Assert.Equal(TimeSpan.FromHours(2), throttle.Wait("k", wait));
        throttle.Mark("k", wait, Now.AddDays(10));
        Assert.Equal(wait, throttle.Wait("k", wait));
    }
}

using PowerMeter.Core;
using PowerMeter.Core.Measurement;
using PowerMeter.Core.Storage;

namespace PowerMeter.Core.Tests;

public class AlertTests
{
    private static readonly DateTime Noon = new(2026, 12, 16, 12, 0, 0);

    [Fact]
    public void BudgetWarnsAtEightyPercentThenAtLimitOnlyOnce()
    {
        var engine = new AlertEngine();
        var s = new Settings { DailyBudget = 10 };
        Assert.Empty(engine.Check(s, Noon, 30, 5, 5));
        Assert.Single(engine.Check(s, Noon, 30, 8.5, 8.5));
        Assert.Empty(engine.Check(s, Noon, 30, 9, 9));
        Assert.Single(engine.Check(s, Noon, 30, 10.2, 10.2));
        Assert.Empty(engine.Check(s, Noon, 30, 11, 11));
    }

    [Fact]
    public void BudgetFiresAgainOnTheNextDay()
    {
        var engine = new AlertEngine();
        var s = new Settings { DailyBudget = 10 };
        Assert.Single(engine.Check(s, Noon, 30, 11, 11));
        Assert.Single(engine.Check(s, Noon.AddDays(1), 30, 11, 11));
    }

    [Fact]
    public void QuietHoursSilenceEverythingAcrossMidnight()
    {
        var engine = new AlertEngine();
        var s = new Settings { DailyBudget = 10, QuietFromHour = 23, QuietToHour = 7 };
        Assert.Empty(engine.Check(s, new DateTime(2026, 12, 16, 2, 0, 0), 30, 11, 11));
        Assert.True(AlertEngine.Quiet(s, 23));
        Assert.False(AlertEngine.Quiet(s, 7));
    }

    [Fact]
    public void HighPowerNeedsFiveSustainedMinutesAndThenCoolsDown()
    {
        var engine = new AlertEngine();
        var s = new Settings { HighWatts = 50 };
        Assert.Empty(engine.Check(s, Noon, 80, 0, 0));
        Assert.Empty(engine.Check(s, Noon.AddMinutes(4), 80, 0, 0));
        Assert.Single(engine.Check(s, Noon.AddMinutes(5), 80, 0, 0));
        Assert.Empty(engine.Check(s, Noon.AddMinutes(6), 80, 0, 0));
    }

    [Fact]
    public void DipBelowThresholdResetsTheTimer()
    {
        var engine = new AlertEngine();
        var s = new Settings { HighWatts = 50 };
        engine.Check(s, Noon, 80, 0, 0);
        engine.Check(s, Noon.AddMinutes(3), 20, 0, 0);
        Assert.Empty(engine.Check(s, Noon.AddMinutes(6), 80, 0, 0));
    }

    [Fact]
    public void SettingsAreClamped()
    {
        var v = new Settings { PricePerKwh = -5, HighWatts = 99999, Theme = "neon" }.Validated();
        Assert.True(v.PricePerKwh > 0);
        Assert.Equal(2000, v.HighWatts);
        Assert.Equal("auto", v.Theme);
    }
}

public sealed class AttributionTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pm-{Guid.NewGuid():N}.db");

    [Fact]
    public void EnergyIsSharedByWeightAndNothingIsCreated()
    {
        var split = Attribution.Split(10, new Dictionary<string, double> { ["a"] = 3, ["b"] = 1 },
                                      4, new Dictionary<string, double> { ["b"] = 1 });
        Assert.Equal(7.5, split["a"], 6);
        Assert.Equal(2.5 + 4, split["b"], 6);
        Assert.Equal(14.0, split.Values.Sum(), 6);
    }

    [Fact]
    public void NoLoadMeansNoAttribution() =>
        Assert.Empty(Attribution.Split(0, new Dictionary<string, double> { ["a"] = 1 }, 5, new Dictionary<string, double>()));

    [Fact]
    public void AppTotalsAccumulateAcrossCallsAndRank()
    {
        const long t = 1_800_000_000_000;
        using var db = new Database(_path);
        db.AddApps(t, new Dictionary<string, double> { ["chrome"] = 1.0, ["code"] = 0.5 }, "chrome", 2);
        db.AddApps(t + 2000, new Dictionary<string, double> { ["chrome"] = 1.5 }, "code", 2);
        var apps = db.Apps(t, t + 3_600_000);
        Assert.Equal("chrome", apps[0].App);
        Assert.Equal(2.5, apps[0].Wh, 6);
        Assert.Equal(2.0, apps[1].ForegroundSeconds, 6);
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            try { File.Delete(f); } catch (IOException) { }
    }
}

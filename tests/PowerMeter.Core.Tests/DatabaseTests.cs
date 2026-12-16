using PowerMeter.Core.Measurement;
using PowerMeter.Core.Storage;

namespace PowerMeter.Core.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"pm-{Guid.NewGuid():N}.db");
    private const long T0 = 1_800_000_000_000;

    private static PowerSample Sample(long ts, double watts, double seconds = 2.0) =>
        new(ts, watts, watts / 2, 0, 1.0, PowerSource.Model, false, seconds);

    private void FeedHour(Database db, double watts, long startMs)
    {
        for (int i = 1; i <= 1800; i++) db.Record(Sample(startMs + i * 2000L, watts));
    }

    [Fact]
    public void OneHourAtThirtyWattsIsThirtyWattHours()
    {
        using var db = new Database(_path);
        FeedHour(db, 30, T0);
        var total = db.Total(T0, T0 + 3_700_000);
        Assert.Equal(30.0, total.Wh, 3);
        Assert.Equal(3600.0, total.Seconds, 3);
        Assert.Equal(30.0, total.PeakW, 6);
    }

    [Fact]
    public void DataSurvivesReopeningAfterFlush()
    {
        using (var db = new Database(_path))
        {
            FeedHour(db, 20, T0);
            db.Flush();
        }
        using var again = new Database(_path);
        Assert.Equal(20.0, again.Total(T0, T0 + 3_700_000).Wh, 3);
    }

    [Fact]
    public void BucketsSplitByHour()
    {
        using var db = new Database(_path);
        long hour = T0 - T0 % 3_600_000;
        FeedHour(db, 10, hour);
        FeedHour(db, 40, hour + 3_600_000);
        var hours = db.Buckets(hour, hour + 2 * 3_600_000 + 60_000, 60);
        Assert.Equal(2, hours.Count);
        Assert.Equal(10.0, hours[0].Wh, 2);
        Assert.Equal(40.0, hours[1].Wh, 2);
        Assert.Equal(hour, hours[0].StartMs);
    }

    [Fact]
    public void SessionAccumulatesOnlyWhileRunning()
    {
        using var db = new Database(_path);
        db.Record(Sample(T0, 100));
        db.StartSession("render", T0);
        for (int i = 1; i <= 900; i++) db.Record(Sample(T0 + i * 2000L, 60));
        var done = db.StopSession(T0 + 1_800_000)!;
        db.Record(Sample(T0 + 1_802_000, 100));

        Assert.Equal("render", done.Name);
        Assert.Equal(30.0, done.Wh, 3);
        Assert.Equal(60.0, done.AverageW, 3);
        Assert.False(done.Interrupted);
        Assert.Null(db.ActiveSessionId);
    }

    [Fact]
    public void CrashedSessionIsClosedAsInterruptedWithItsLastTotals()
    {
        var db = new Database(_path);
        db.StartSession("export", T0);
        for (int i = 1; i <= 300; i++) db.Record(Sample(T0 + i * 2000L, 50));
        db.Flush();
        db.Dispose();

        using var after = new Database(_path);
        var s = after.Sessions(5).Single();
        Assert.True(s.Interrupted);
        Assert.NotNull(s.EndMs);
        Assert.Equal(300 * 2 * 50 / 3600.0, s.Wh, 3);
    }

    [Fact]
    public void OnlyOneSessionAtATime()
    {
        using var db = new Database(_path);
        db.StartSession("a", T0);
        Assert.Throws<InvalidOperationException>(() => db.StartSession("b", T0 + 1000));
    }

    [Fact]
    public void RawSamplesArePrunedButMinutesStay()
    {
        using var db = new Database(_path);
        FeedHour(db, 25, T0);
        db.PruneRaw(T0 + (long)TimeSpan.FromDays(5).TotalMilliseconds);
        Assert.Empty(db.Raw(T0, T0 + 3_700_000));
        Assert.Equal(25.0, db.Total(T0, T0 + 3_700_000).Wh, 3);
    }

    [Fact]
    public void StateRoundTrips()
    {
        using (var db = new Database(_path)) db.SetState("calibration", "{\"a\":1}");
        using var again = new Database(_path);
        Assert.Equal("{\"a\":1}", again.GetState("calibration"));
        Assert.Null(again.GetState("missing"));
    }

    public void Dispose()
    {
        foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" })
            try { File.Delete(f); } catch (IOException) { }
    }

    [Fact]
    public void ProgramHoursAreReadBackPerHour()
    {
        using var db = new Database(_path);
        db.AddApps(T0, new Dictionary<string, double> { ["Code"] = 4.0 }, "Code", 60);
        db.AddApps(T0 + 3_600_000, new Dictionary<string, double> { ["Code"] = 6.0 }, null, 0);
        var rows = db.AppHours(T0, T0 + 7_200_000);
        Assert.Equal(2, rows.Count);
        Assert.Equal(10.0, rows.Sum(r => r.Wh), 6);
        Assert.Equal(60.0, rows.Sum(r => r.ForegroundSeconds), 6);
    }
}

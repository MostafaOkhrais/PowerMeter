using Microsoft.Data.Sqlite;

namespace PowerMeter.Core.Storage;

/// <summary>
/// Local store. Raw readings are kept for a few days, per-minute totals forever, and sessions are
/// written through on every flush so a crash or power cut loses at most the last unflushed batch.
/// </summary>
public sealed class Database : IDisposable
{
    public const int FlushEvery = 30;
    public static readonly TimeSpan RawRetention = TimeSpan.FromDays(3);

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS samples(ts INTEGER PRIMARY KEY, w REAL, cpu REAL, gpu REAL, err REAL, src INTEGER, bat INTEGER, dt REAL);
        CREATE TABLE IF NOT EXISTS minutes(minute INTEGER PRIMARY KEY, wh REAL, sec REAL, peak REAL, minw REAL);
        CREATE TABLE IF NOT EXISTS sessions(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, start_ms INTEGER NOT NULL,
            end_ms INTEGER, last_ms INTEGER NOT NULL, wh REAL NOT NULL DEFAULT 0, sec REAL NOT NULL DEFAULT 0,
            peak REAL NOT NULL DEFAULT 0, interrupted INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS app_hours(hour INTEGER, app TEXT, wh REAL NOT NULL DEFAULT 0, fg_sec REAL NOT NULL DEFAULT 0, PRIMARY KEY(hour, app));
        CREATE TABLE IF NOT EXISTS state(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        """;

    private readonly SqliteConnection _db;
    private readonly List<PowerSample> _pending = new();
    private readonly object _gate = new();
    private long? _sessionId;
    private double _sessionWh, _sessionSec, _sessionPeak;
    private long _sessionLastMs;

    public Database(string path)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        _db = new SqliteConnection(cs);
        _db.Open();
        Run("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
        Run(Schema);
        Run("UPDATE sessions SET end_ms = last_ms, interrupted = 1 WHERE end_ms IS NULL");
    }

    public void Record(PowerSample s)
    {
        lock (_gate)
        {
            _pending.Add(s);
            if (_sessionId is not null)
            {
                _sessionWh += s.Wh;
                _sessionSec += s.Seconds;
                _sessionPeak = Math.Max(_sessionPeak, s.Watts);
                _sessionLastMs = s.TsMs;
            }
            if (_pending.Count >= FlushEvery) FlushLocked();
        }
    }

    public void Flush() { lock (_gate) FlushLocked(); }

    private void FlushLocked()
    {
        if (_pending.Count == 0 && _sessionId is null) return;
        using var tx = _db.BeginTransaction();
        foreach (var s in _pending)
        {
            Run("INSERT OR REPLACE INTO samples VALUES($ts,$w,$cpu,$gpu,$err,$src,$bat,$dt)", tx,
                ("$ts", s.TsMs), ("$w", s.Watts), ("$cpu", s.CpuW), ("$gpu", s.GpuW), ("$err", s.ErrorW),
                ("$src", (int)s.Source), ("$bat", s.OnBattery ? 1 : 0), ("$dt", s.Seconds));
            Run("""
                INSERT INTO minutes(minute,wh,sec,peak,minw) VALUES($m,$wh,$dt,$w,$w)
                ON CONFLICT(minute) DO UPDATE SET wh=wh+excluded.wh, sec=sec+excluded.sec,
                    peak=max(peak,excluded.peak), minw=min(minw,excluded.minw)
                """, tx, ("$m", (s.TsMs - (long)(s.Seconds * 1000)) / 60000), ("$wh", s.Wh), ("$dt", s.Seconds), ("$w", s.Watts));
        }
        if (_sessionId is not null)
        {
            Run("UPDATE sessions SET wh=$wh, sec=$sec, peak=$peak, last_ms=$last WHERE id=$id", tx,
                ("$wh", _sessionWh), ("$sec", _sessionSec), ("$peak", _sessionPeak), ("$last", _sessionLastMs), ("$id", _sessionId));
        }
        tx.Commit();
        _pending.Clear();
    }

    public void PruneRaw(long nowMs)
    {
        lock (_gate)
            Run("DELETE FROM samples WHERE ts < $cut", null, ("$cut", nowMs - (long)RawRetention.TotalMilliseconds));
    }

    public IReadOnlyList<Bucket> Buckets(long fromMs, long toMs, int bucketMinutes, int utcOffsetMinutes = 0)
    {
        Flush();
        var rows = new List<Bucket>();
        using var cmd = _db.CreateCommand();
        cmd.CommandText = """
            SELECT (minute + $off) / $size AS b, SUM(wh), SUM(sec), MAX(peak), MIN(minw)
            FROM minutes WHERE minute >= $a AND minute < $z GROUP BY b ORDER BY b
            """;
        cmd.Parameters.AddWithValue("$off", utcOffsetMinutes);
        cmd.Parameters.AddWithValue("$size", bucketMinutes);
        cmd.Parameters.AddWithValue("$a", fromMs / 60000);
        cmd.Parameters.AddWithValue("$z", toMs / 60000);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            long startMinute = r.GetInt64(0) * bucketMinutes - utcOffsetMinutes;
            rows.Add(new Bucket(startMinute * 60000, r.GetDouble(1), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4)));
        }
        return rows;
    }

    public Bucket Total(long fromMs, long toMs)
    {
        var all = Buckets(fromMs, toMs, 1);
        return all.Count == 0
            ? new Bucket(fromMs, 0, 0, 0, 0)
            : new Bucket(fromMs, all.Sum(b => b.Wh), all.Sum(b => b.Seconds), all.Max(b => b.PeakW), all.Min(b => b.MinW));
    }

    public IReadOnlyList<PowerSample> Raw(long fromMs, long toMs)
    {
        Flush();
        var rows = new List<PowerSample>();
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT ts,w,cpu,gpu,err,src,bat,dt FROM samples WHERE ts >= $a AND ts < $z ORDER BY ts";
        cmd.Parameters.AddWithValue("$a", fromMs);
        cmd.Parameters.AddWithValue("$z", toMs);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            rows.Add(new PowerSample(r.GetInt64(0), r.GetDouble(1), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4),
                                     (Measurement.PowerSource)r.GetInt32(5), r.GetInt32(6) == 1, r.GetDouble(7)));
        return rows;
    }

    public long StartSession(string name, long tsMs)
    {
        lock (_gate)
        {
            if (_sessionId is not null) throw new InvalidOperationException("A session is already running.");
            FlushLocked();
            Run("INSERT INTO sessions(name,start_ms,last_ms) VALUES($n,$t,$t)", null, ("$n", name), ("$t", tsMs));
            _sessionId = LastInsertId();
            _sessionWh = _sessionSec = _sessionPeak = 0;
            _sessionLastMs = tsMs;
            return _sessionId.Value;
        }
    }

    public SessionInfo? StopSession(long tsMs)
    {
        lock (_gate)
        {
            if (_sessionId is null) return null;
            long id = _sessionId.Value;
            FlushLocked();
            Run("UPDATE sessions SET end_ms=$t, last_ms=$t WHERE id=$id", null, ("$t", tsMs), ("$id", id));
            _sessionId = null;
            return Sessions(1, id).FirstOrDefault();
        }
    }

    public long? ActiveSessionId { get { lock (_gate) return _sessionId; } }

    public IReadOnlyList<SessionInfo> Sessions(int limit, long? onlyId = null)
    {
        lock (_gate) FlushLocked();
        var rows = new List<SessionInfo>();
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT id,name,start_ms,end_ms,last_ms,wh,sec,peak,interrupted FROM sessions "
                        + (onlyId is null ? "" : "WHERE id=$id ") + "ORDER BY start_ms DESC LIMIT $n";
        if (onlyId is not null) cmd.Parameters.AddWithValue("$id", onlyId);
        cmd.Parameters.AddWithValue("$n", limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            rows.Add(new SessionInfo(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.IsDBNull(3) ? null : r.GetInt64(3),
                                     r.GetInt64(4), r.GetDouble(5), r.GetDouble(6), r.GetDouble(7), r.GetInt32(8) == 1));
        return rows;
    }

    public void AddApps(long tsMs, IReadOnlyDictionary<string, double> wh, string? foreground, double seconds)
    {
        if (wh.Count == 0 && foreground is null) return;
        long hour = tsMs / 3_600_000;
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            foreach (var (app, value) in wh)
                Run(AppUpsert, tx, ("$h", hour), ("$a", app), ("$wh", value), ("$fg", 0.0));
            if (foreground is not null)
                Run(AppUpsert, tx, ("$h", hour), ("$a", foreground), ("$wh", 0.0), ("$fg", seconds));
            tx.Commit();
        }
    }

    private const string AppUpsert =
        "INSERT INTO app_hours(hour,app,wh,fg_sec) VALUES($h,$a,$wh,$fg) " +
        "ON CONFLICT(hour,app) DO UPDATE SET wh=wh+excluded.wh, fg_sec=fg_sec+excluded.fg_sec";

    public IReadOnlyList<AppUsage> Apps(long fromMs, long toMs, int limit = 50)
    {
        lock (_gate)
        {
            var rows = new List<AppUsage>();
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT app, SUM(wh), SUM(fg_sec) FROM app_hours WHERE hour >= $a AND hour < $z " +
                              "GROUP BY app ORDER BY SUM(wh) DESC, SUM(fg_sec) DESC LIMIT $n";
            cmd.Parameters.AddWithValue("$a", fromMs / 3_600_000);
            cmd.Parameters.AddWithValue("$z", (toMs + 3_599_999) / 3_600_000);
            cmd.Parameters.AddWithValue("$n", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read()) rows.Add(new AppUsage(r.GetString(0), r.GetDouble(1), r.GetDouble(2)));
            return rows;
        }
    }

    /// <summary>Per-program energy for each hour in the range, used to learn what is normal for each program.</summary>
    public IReadOnlyList<AppHour> AppHours(long fromMs, long toMs)
    {
        lock (_gate)
        {
            var rows = new List<AppHour>();
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT hour, app, wh, fg_sec FROM app_hours WHERE hour >= $a AND hour < $z";
            cmd.Parameters.AddWithValue("$a", fromMs / 3_600_000);
            cmd.Parameters.AddWithValue("$z", (toMs + 3_599_999) / 3_600_000);
            using var r = cmd.ExecuteReader();
            while (r.Read()) rows.Add(new AppHour(r.GetInt64(0) * 3_600_000, r.GetString(1), r.GetDouble(2), r.GetDouble(3)));
            return rows;
        }
    }

    public string? GetState(string key)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT value FROM state WHERE key=$k";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetState(string key, string value)
    {
        lock (_gate)
            Run("INSERT INTO state(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
                null, ("$k", key), ("$v", value));
    }

    private long LastInsertId()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT last_insert_rowid()";
        return (long)cmd.ExecuteScalar()!;
    }

    private void Run(string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] args)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        Flush();
        _db.Dispose();
    }
}

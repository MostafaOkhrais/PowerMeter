using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using PowerMeter.Core;
using PowerMeter.Core.Insights;
using PowerMeter.Core.Measurement;
using PowerMeter.Core.Storage;
using PowerMeter.Core.Sensing;

namespace PowerMeter.Host;

public sealed record Snapshot(long TsMs, PowerReading Reading, double CpuW, double GpuW, double CpuUtilPct, double? BaseW,
                              int LearnedSamples, BatteryState Battery, bool CpuCounterLive, string? Foreground,
                              double TodayWh, double MonthWh);

public readonly record struct LivePoint(long T, double W, double E);

public sealed record AlertRecord(long TsMs, string Kind, string Title, string Text, string? Why);

internal sealed record WindowTick(long TsMs, double Seconds, double Wh, IReadOnlyDictionary<string, double> AppWh, string? Foreground);

/// <summary>Samples the sensors every two seconds, records the result and publishes the latest snapshot.</summary>
public sealed class Engine : IDisposable
{
    private const int TickMs = 2000;
    private const int LiveCapacity = 1800;
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new FiniteDouble() },
    };

    /// <summary>JSON has no NaN or infinity; a sensor that produces one must not take the whole interface down.</summary>
    private sealed class FiniteDouble : System.Text.Json.Serialization.JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetDouble();
        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(double.IsFinite(value) ? value : 0);
    }

    private readonly Database _db;
    private readonly ISensorSuite _sensors;
    private readonly Estimator _estimator;
    private readonly EstimatorOptions _options;
    private readonly AlertEngine _alerts = new();
    private readonly Throttle _throttle;
    private readonly InsightEngine _insights;
    private readonly Queue<WindowTick> _window = new();
    private readonly List<AlertRecord> _history;
    private UsageModel _usage = new();
    private AppModel _appModel = new();
    private long _modelsBuiltMs;
    private int _tick;
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;
    private readonly ConcurrentQueue<LivePoint> _live = new();
    private readonly object _config = new();
    private List<CalibrationPoint> _calibration;
    private Settings _settings;
    private long _lastSaveMs;
    private double _gpuFloorW = double.MaxValue;
    private DateOnly _totalsDay;
    private int _totalsMonth;
    private long _totalsSyncedMs;
    private double _todayWh, _monthWh;

    public Engine(string dataDir, ISensorSuite sensors)
    {
        _sensors = sensors;
        Directory.CreateDirectory(dataDir);
        Log.Init(dataDir);
        _db = new Database(Path.Combine(dataDir, "powermeter.db"));

        double tdp = CpuProfile.Tdp(sensors.CpuName);
        _options = new EstimatorOptions { CpuIdleW = Math.Round(tdp * 0.12, 1), CpuMaxW = tdp };
        var saved = Load<EstimatorState>("estimator");
        _estimator = new Estimator(_options, saved?.BaseW, saved?.Samples ?? 0);
        _calibration = Load<List<CalibrationPoint>>("calibration") ?? new List<CalibrationPoint>();
        _settings = (Load<Settings>("settings") ?? new Settings()).Validated();
        _throttle = new Throttle(Load<Dictionary<string, ThrottleEntry>>("insight.throttle"));
        _insights = new InsightEngine(_throttle);
        _history = Load<List<AlertRecord>>("alerts.history") ?? new List<AlertRecord>();

        _thread = new Thread(Loop) { IsBackground = true, Name = "sampler" };
        _thread.Start();
    }

    public event Action<Snapshot>? Updated;
    public event Action<Alert>? AlertRaised;
    public event Action<Settings, Settings>? SettingsChanged;

    public Snapshot? Latest { get; private set; }
    public string HardwareStatus => _sensors.HardwareStatus;
    public Database Database => _db;
    public string CpuName => _sensors.CpuName;

    public Settings Settings { get { lock (_config) return _settings; } }

    public (IReadOnlyList<CalibrationPoint> Points, double? ErrorW) CalibrationInfo()
    {
        lock (_config) return (_calibration.ToList(), Calibration.ErrorWatts(_calibration));
    }

    public Settings UpdateSettings(JsonObject patch)
    {
        Settings before, after;
        lock (_config)
        {
            before = _settings;
            var current = JsonSerializer.SerializeToNode(before, Json)!.AsObject();
            foreach (var (key, value) in patch)
                if (current.ContainsKey(key)) current[key] = value?.DeepClone();
            after = (current.Deserialize<Settings>(Json) ?? before).Validated();
            _settings = after;
            Save("settings", after);
        }
        if (after != before) SettingsChanged?.Invoke(before, after);
        return after;
    }

    /// <summary>Records what the plug-in meter shows against the uncalibrated figure we have right now.</summary>
    public bool AddCalibration(string state, double meterW)
    {
        var now = Latest;
        if (now is null || meterW <= 0 || meterW > 2000) return false;
        lock (_config)
        {
            _calibration = Calibration.Add(_calibration, new CalibrationPoint(now.Reading.RawWatts, meterW, state)).ToList();
            Save("calibration", _calibration);
        }
        return true;
    }

    public void ClearCalibration()
    {
        lock (_config)
        {
            _calibration = new List<CalibrationPoint>();
            Save("calibration", _calibration);
        }
    }

    public IReadOnlyList<LivePoint> Live(int seconds)
    {
        long from = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - seconds * 1000L;
        return _live.Where(p => p.T >= from).ToList();
    }

    public string Diagnostics() => string.Join(Environment.NewLine,
        $"Power Meter {typeof(Engine).Assembly.GetName().Version}",
        $"CPU: {CpuName}  (assumed sustained power {CpuProfile.Tdp(CpuName)} W)",
        _sensors.Diagnostics(),
        $"Hardware counters: {HardwareStatus}",
        $"Learned base load: {(_estimator.BaseW is double b ? b.ToString("0.0") + " W" : "none")} from {_estimator.LearnedSamples} samples",
        "",
        "Recent errors:",
        Log.Tail());

    private void Loop()
    {
        var clock = Stopwatch.StartNew();
        long last = clock.ElapsedMilliseconds;
        while (!_stop.IsCancellationRequested)
        {
            if (_stop.Token.WaitHandle.WaitOne(TickMs)) break;
            long now = clock.ElapsedMilliseconds;
            double seconds = (now - last) / 1000.0;
            last = now;
            try { Step(seconds); }
            catch (Exception e) when (e is not OutOfMemoryException) { Log.Error("sampler", e); }
        }
    }

    private void Step(double seconds)
    {
        double? util = _sensors.ReadCpuLoadPct();
        var hw = _sensors.ReadHardware();
        var bat = _sensors.ReadBattery();
        var programs = _sensors.ReadPrograms();

        var frame = new SensorFrame(util ?? 0, hw.CpuPackageW, hw.GpuW, hw.GpuUtilPct,
                                    OnBattery: !bat.OnMains, DischargeW: bat.DischargeW, ChargeW: bat.ChargeW);
        IReadOnlyList<CalibrationPoint> calibration;
        lock (_config) calibration = _calibration;
        var reading = _estimator.Estimate(frame, calibration);
        double cpuW = hw.CpuPackageW ?? _estimator.ModelCpu(frame.CpuUtilPct);
        double gpuW = hw.GpuW ?? 0;

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var sample = new PowerSample(nowMs, reading.Watts, cpuW, gpuW, reading.ErrorWatts, reading.Source, !bat.OnMains, seconds);
        _db.Record(sample);
        var appWh = AttributeToPrograms(nowMs, seconds, cpuW, gpuW, programs);
        TrackTotals(nowMs, sample.Wh);

        _live.Enqueue(new LivePoint(nowMs, reading.Watts, reading.ErrorWatts));
        while (_live.Count > LiveCapacity && _live.TryDequeue(out _)) { }

        if (nowMs - _lastSaveMs > 60_000)
        {
            _lastSaveMs = nowMs;
            Save("estimator", new EstimatorState(_estimator.BaseW, _estimator.LearnedSamples));
            _db.PruneRaw(nowMs);
        }

        var snapshot = new Snapshot(nowMs, reading, cpuW, gpuW, frame.CpuUtilPct, _estimator.BaseW, _estimator.LearnedSamples,
                                    bat, hw.CpuPackageW is not null, programs.Foreground, _todayWh, _monthWh);
        Latest = snapshot;
        Updated?.Invoke(snapshot);

        var s = Settings;
        foreach (var alert in _alerts.Check(s, DateTime.Now, reading.Watts, s.Cost(_todayWh), s.Cost(_monthWh)))
            Raise(alert);

        TrackWindow(new WindowTick(nowMs, seconds, sample.Wh, appWh, programs.Foreground));
        if (++_tick % 15 == 0) EvaluateInsights(nowMs);
    }

    private void TrackWindow(WindowTick tick)
    {
        _window.Enqueue(tick);
        while (_window.Count > 0 && tick.TsMs - _window.Peek().TsMs > 600_000) _window.Dequeue();
    }

    private void EvaluateInsights(long nowMs)
    {
        try
        {
            if (nowMs - _modelsBuiltMs > 3_600_000) RebuildModels(nowMs);
            double seconds = _window.Sum(w => w.Seconds), wh = _window.Sum(w => w.Wh);
            var perApp = new Dictionary<string, (double Wh, double Fg)>(StringComparer.OrdinalIgnoreCase);
            foreach (var tick in _window)
            {
                foreach (var (app, value) in tick.AppWh)
                    perApp[app] = (perApp.GetValueOrDefault(app).Wh + value, perApp.GetValueOrDefault(app).Fg);
                if (tick.Foreground is { } fg)
                    perApp[fg] = (perApp.GetValueOrDefault(fg).Wh, perApp.GetValueOrDefault(fg).Fg + tick.Seconds);
            }
            var apps = perApp.Select(p => new AppActivity(p.Key, p.Value.Wh, p.Value.Fg)).ToList();
            var input = new InsightInput(DateTime.Now, seconds, seconds > 0 ? wh * 3600.0 / seconds : 0, apps, _todayWh, _monthWh);
            var found = _insights.Evaluate(Settings, input, _usage, _appModel);
            if (found.Count == 0) return;
            _throttle.Prune(DateTime.Now, TimeSpan.FromDays(14));
            Save("insight.throttle", _throttle.Entries);
            foreach (var alert in found) Raise(alert);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Error("insights", e); }
    }

    private void RebuildModels(long nowMs)
    {
        long from = nowMs - 28L * 86_400_000;
        int offset = (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes;
        _usage = UsageModel.Build(_db.Buckets(from, nowMs + 60_000, 60, offset), DateTime.Now, offset);
        _appModel = AppModel.Build(_db.AppHours(from, nowMs));
        _modelsBuiltMs = nowMs;
    }

    private void Raise(Alert alert)
    {
        lock (_history)
        {
            _history.Add(new AlertRecord(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), alert.Kind, alert.Title, alert.Text, alert.Why));
            while (_history.Count > 30) _history.RemoveAt(0);
            Save("alerts.history", _history);
        }
        AlertRaised?.Invoke(alert);
    }

    public IReadOnlyList<AlertRecord> AlertHistory()
    {
        lock (_history) return _history.AsEnumerable().Reverse().ToList();
    }

    public long StartSession(string name)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return _db.StartSession(name, now);
    }

    /// <summary>Ends the running session and notifies with a short debrief compared with earlier ones.</summary>
    public void StopSession()
    {
        var ended = _db.StopSession(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (ended is null) return;
        var alert = _insights.DebriefSession(Settings, ended, _db.Sessions(50));
        if (alert is not null) Raise(alert);
    }

    private Dictionary<string, double> AttributeToPrograms(long nowMs, double seconds, double cpuW, double gpuW, ProgramFrame programs)
    {
        _gpuFloorW = Math.Min(gpuW, _gpuFloorW + 0.002);
        double cpuDynamicWh = Math.Max(0, cpuW - _options.CpuIdleW) * seconds / 3600.0;
        double gpuDynamicWh = Math.Max(0, gpuW - _gpuFloorW) * seconds / 3600.0;
        var split = Attribution.Split(cpuDynamicWh, programs.CpuSeconds, gpuDynamicWh, programs.GpuUtil);
        _db.AddApps(nowMs, split, programs.Foreground, seconds);
        return split;
    }

    /// <summary>Keeps today's and this month's totals current without querying the database on every tick.</summary>
    private void TrackTotals(long nowMs, double addWh)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        bool stale = today != _totalsDay || today.Month != _totalsMonth || nowMs - _totalsSyncedMs > 600_000;
        if (stale)
        {
            _db.Flush();
            _todayWh = _db.Total(StartOfDayMs(), nowMs + 1000).Wh;
            _monthWh = _db.Total(StartOfMonthMs(), nowMs + 1000).Wh;
            _totalsDay = today;
            _totalsMonth = today.Month;
            _totalsSyncedMs = nowMs;
        }
        else
        {
            _todayWh += addWh;
            _monthWh += addWh;
        }
    }

    public static long StartOfDayMs() => new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();
    public static long StartOfMonthMs() =>
        new DateTimeOffset(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)).ToUnixTimeMilliseconds();

    private T? Load<T>(string key)
    {
        var text = _db.GetState(key);
        if (text is null) return default;
        try { return JsonSerializer.Deserialize<T>(text, Json); }
        catch (JsonException) { return default; }
    }

    private void Save<T>(string key, T value) => _db.SetState(key, JsonSerializer.Serialize(value, Json));

    public void Dispose()
    {
        _stop.Cancel();
        _thread.Join(3000);
        Save("estimator", new EstimatorState(_estimator.BaseW, _estimator.LearnedSamples));
        _db.Dispose();
        _sensors.Dispose();
    }

    private sealed record EstimatorState(double? BaseW, int Samples);
}

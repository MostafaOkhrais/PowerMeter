using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using PowerMeter.Core;
using PowerMeter.Core.Measurement;
using PowerMeter.Core.Storage;
using PowerMeter.Sensors;

namespace PowerMeter.App;

public sealed record Snapshot(long TsMs, PowerReading Reading, double CpuW, double GpuW, double CpuUtilPct, double? BaseW,
                              int LearnedSamples, BatteryState Battery, bool CpuCounterLive, string? Foreground,
                              double TodayWh, double MonthWh);

public readonly record struct LivePoint(long T, double W, double E);

/// <summary>Samples the sensors every two seconds, records the result and publishes the latest snapshot.</summary>
public sealed class Engine : IDisposable
{
    private const int TickMs = 2000;
    private const int LiveCapacity = 1800;
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly Database _db;
    private readonly HardwareSensors _hardware = new();
    private readonly BatteryReader _battery = new();
    private readonly CpuLoad _load = new();
    private readonly Programs _programs = new();
    private readonly Estimator _estimator;
    private readonly EstimatorOptions _options;
    private readonly AlertEngine _alerts = new();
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

    public Engine(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        _db = new Database(Path.Combine(dataDir, "powermeter.db"));

        double tdp = CpuInfo.Tdp(CpuInfo.Name());
        _options = new EstimatorOptions { CpuIdleW = Math.Round(tdp * 0.12, 1), CpuMaxW = tdp };
        var saved = Load<EstimatorState>("estimator");
        _estimator = new Estimator(_options, saved?.BaseW, saved?.Samples ?? 0);
        _calibration = Load<List<CalibrationPoint>>("calibration") ?? new List<CalibrationPoint>();
        _settings = (Load<Settings>("settings") ?? new Settings()).Validated();

        _thread = new Thread(Loop) { IsBackground = true, Name = "sampler" };
        _thread.Start();
    }

    public event Action<Snapshot>? Updated;
    public event Action<Alert>? AlertRaised;
    public event Action<Settings, Settings>? SettingsChanged;

    public Snapshot? Latest { get; private set; }
    public string HardwareStatus => _hardware.Status;
    public Database Database => _db;
    public string CpuName { get; } = CpuInfo.Name();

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

    public string Diagnostics()
    {
        return string.Join(Environment.NewLine,
            $"Power Meter {typeof(Engine).Assembly.GetName().Version}",
            $"Windows: {Environment.OSVersion.VersionString}",
            $"CPU: {CpuName}  (assumed sustained power {CpuInfo.Tdp(CpuName)} W)",
            $"Battery now: {_battery.Read()}",
            "BatteryStatus (WMI):", BatteryReader.RawDump(),
            "Sensors:", _hardware.Dump(),
            $"Learned base load: {(_estimator.BaseW is double b ? b.ToString("0.0") + " W" : "none")} from {_estimator.LearnedSamples} samples");
    }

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
            catch (Exception e) when (e is not OutOfMemoryException) { Trace.WriteLine("tick failed: " + e); }
        }
    }

    private void Step(double seconds)
    {
        double? util = _load.Read();
        var hw = _hardware.Read();
        var bat = _battery.Read();
        var programs = _programs.Read();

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
        AttributeToPrograms(nowMs, seconds, cpuW, gpuW, programs);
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
            AlertRaised?.Invoke(alert);
    }

    private void AttributeToPrograms(long nowMs, double seconds, double cpuW, double gpuW, Programs.Frame programs)
    {
        _gpuFloorW = Math.Min(gpuW, _gpuFloorW + 0.002);
        double cpuDynamicWh = Math.Max(0, cpuW - _options.CpuIdleW) * seconds / 3600.0;
        double gpuDynamicWh = Math.Max(0, gpuW - _gpuFloorW) * seconds / 3600.0;
        var split = Attribution.Split(cpuDynamicWh, programs.CpuSeconds, gpuDynamicWh, programs.GpuUtil);
        _db.AddApps(nowMs, split, programs.Foreground, seconds);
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
        _hardware.Dispose();
    }

    private sealed record EstimatorState(double? BaseW, int Samples);
}

using System.Diagnostics;
using System.Text.Json;
using PowerMeter.Core.Measurement;
using PowerMeter.Core.Storage;
using PowerMeter.Sensors;

namespace PowerMeter.App;

public sealed record Snapshot(PowerReading Reading, double CpuW, double GpuW, double CpuUtilPct, double? BaseW,
                              int LearnedSamples, BatteryState Battery, bool CpuCounterLive,
                              double TodayWh, SessionInfo? Session);

/// <summary>Samples the sensors every two seconds, records the result and publishes the latest snapshot.</summary>
public sealed class Engine : IDisposable
{
    private const int TickMs = 2000;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly Database _db;
    private readonly HardwareSensors _hardware = new();
    private readonly BatteryReader _battery = new();
    private readonly CpuLoad _load = new();
    private readonly Estimator _estimator;
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;
    private IReadOnlyList<CalibrationPoint> _calibration;
    private long _lastSaveMs;

    public Engine(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        _db = new Database(Path.Combine(dataDir, "powermeter.db"));

        double tdp = CpuInfo.Tdp(CpuInfo.Name());
        var options = new EstimatorOptions { CpuIdleW = Math.Round(tdp * 0.12, 1), CpuMaxW = tdp };
        var saved = Load<EstimatorState>("estimator");
        _estimator = new Estimator(options, saved?.BaseW, saved?.Samples ?? 0);
        _calibration = Load<List<CalibrationPoint>>("calibration") ?? new List<CalibrationPoint>();

        _thread = new Thread(Loop) { IsBackground = true, Name = "sampler" };
        _thread.Start();
    }

    public event Action<Snapshot>? Updated;
    public Snapshot? Latest { get; private set; }
    public string HardwareStatus => _hardware.Status;
    public Database Database => _db;

    public string Diagnostics()
    {
        string name = CpuInfo.Name();
        return string.Join(Environment.NewLine,
            $"Power Meter {typeof(Engine).Assembly.GetName().Version}",
            $"Windows: {Environment.OSVersion.VersionString}",
            $"CPU: {name}  (assumed sustained power {CpuInfo.Tdp(name)} W)",
            $"Battery now: {_battery.Read()}",
            "BatteryStatus (WMI):", BatteryReader.RawDump(),
            "Sensors:", _hardware.Dump());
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

        var frame = new SensorFrame(util ?? 0, hw.CpuPackageW, hw.GpuW, hw.GpuUtilPct,
                                    OnBattery: !bat.OnMains, DischargeW: bat.DischargeW, ChargeW: bat.ChargeW);
        var reading = _estimator.Estimate(frame, _calibration);
        double cpuW = hw.CpuPackageW ?? _estimator.ModelCpu(frame.CpuUtilPct);
        double gpuW = hw.GpuW ?? 0;

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _db.Record(new PowerSample(nowMs, reading.Watts, cpuW, gpuW, reading.ErrorWatts, reading.Source, !bat.OnMains, seconds));

        if (nowMs - _lastSaveMs > 60_000)
        {
            _lastSaveMs = nowMs;
            Save("estimator", new EstimatorState(_estimator.BaseW, _estimator.LearnedSamples));
            _db.PruneRaw(nowMs);
        }

        var dayStart = new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();
        var session = _db.ActiveSessionId is long id ? _db.Sessions(1, id).FirstOrDefault() : null;
        Latest = new Snapshot(reading, cpuW, gpuW, frame.CpuUtilPct, _estimator.BaseW, _estimator.LearnedSamples, bat,
                              hw.CpuPackageW is not null, _db.Total(dayStart, nowMs + 1000).Wh, session);
        Updated?.Invoke(Latest);
    }

    private T? Load<T>(string key)
    {
        var text = _db.GetState(key);
        return text is null ? default : JsonSerializer.Deserialize<T>(text, Json);
    }

    private void Save<T>(string key, T value) => _db.SetState(key, JsonSerializer.Serialize(value));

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

using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PowerMeter.Core.Measurement;

namespace PowerMeter.Host;

public sealed record ServerOptions(int PreferredPort = 0, string Platform = "windows", Action? Quit = null);

/// <summary>Serves the interface and its JSON API to the window on this computer only.</summary>
public sealed class Server : IDisposable
{
    private static readonly Dictionary<string, string> Types = new()
    {
        [".html"] = "text/html; charset=utf-8", [".css"] = "text/css; charset=utf-8", [".js"] = "text/javascript; charset=utf-8",
        [".woff2"] = "font/woff2", [".svg"] = "image/svg+xml", [".png"] = "image/png", [".txt"] = "text/plain; charset=utf-8",
    };

    private readonly Engine _engine;
    private readonly HttpListener _listener = new();
    private readonly Dictionary<string, string> _assets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Thread _thread;
    private (long At, Core.Storage.Bucket Day, Core.Storage.Bucket Month) _totals;

    private readonly ServerOptions _options;

    public Server(Engine engine, ServerOptions? options = null)
    {
        _engine = engine;
        _options = options ?? new ServerOptions();
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames())
            if (name.StartsWith("web/", StringComparison.OrdinalIgnoreCase) || name.StartsWith("web\\", StringComparison.OrdinalIgnoreCase))
                _assets[name.Replace('\\', '/')[4..]] = name;

        int port = FreePort(_options.PreferredPort);
        BaseUrl = $"http://127.0.0.1:{port}";
        _listener.Prefixes.Add(BaseUrl + "/");
        _listener.Start();
        _thread = new Thread(Serve) { IsBackground = true, Name = "http" };
        _thread.Start();
    }

    public string BaseUrl { get; }

    private static int FreePort(int preferred)
    {
        foreach (int candidate in preferred > 0 ? new[] { preferred, 0 } : new[] { 0 })
        {
            try
            {
                var probe = new TcpListener(IPAddress.Loopback, candidate);
                probe.Start();
                int port = ((IPEndPoint)probe.LocalEndpoint).Port;
                probe.Stop();
                return port;
            }
            catch (SocketException) { }
        }
        throw new InvalidOperationException("no free port");
    }

    private void Serve()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = _listener.GetContext(); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }
            ThreadPool.QueueUserWorkItem(_ => Handle(context));
        }
    }

    private void Handle(HttpListenerContext c)
    {
        try
        {
            var request = c.Request;
            // Only this window may talk to us: guards against other web pages reaching the local port.
            string host = request.Headers["Host"] ?? "";
            string? origin = request.Headers["Origin"];
            if (host != BaseUrl["http://".Length..] || (origin is not null && origin != BaseUrl))
            {
                Reply(c, 403, "text/plain", "forbidden");
                return;
            }

            string path = request.Url!.AbsolutePath;
            if (path.StartsWith("/api/", StringComparison.Ordinal))
            {
                if (request.HttpMethod == "POST" && !(request.ContentType ?? "").StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
                {
                    Reply(c, 415, "text/plain", "json only");
                    return;
                }
                Api(c, path, request.HttpMethod);
                return;
            }
            Asset(c, path == "/" ? "index.html" : path.TrimStart('/'));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            try { Reply(c, 500, "text/plain", "error"); } catch { }
            System.Diagnostics.Trace.WriteLine("request failed: " + e);
        }
    }

    private void Asset(HttpListenerContext c, string path)
    {
        if (!_assets.TryGetValue(path, out var resource)) { Reply(c, 404, "text/plain", "not found"); return; }
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)!;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        string ext = Path.GetExtension(path);
        c.Response.Headers["Cache-Control"] = ext == ".woff2" ? "max-age=86400" : "no-cache";
        Reply(c, 200, Types.GetValueOrDefault(ext, "application/octet-stream"), memory.ToArray());
    }

    private void Api(HttpListenerContext c, string path, string method)
    {
        var q = System.Web.HttpUtility.ParseQueryString(c.Request.Url!.Query);
        switch (path)
        {
            case "/api/state": Json(c, State()); return;
            case "/api/live":
                Json(c, _engine.Live(Math.Clamp(Int(q["seconds"], 600), 10, 3600)).Select(p => new { t = p.T, w = p.W, e = p.E }));
                return;
            case "/api/apps": Json(c, Apps(q["range"] ?? "day")); return;
            case "/api/buckets": Json(c, Buckets(q["size"] == "hour" ? 60 : 1440, Math.Clamp(Int(q["count"], 30), 1, 400))); return;
            case "/api/sessions": Json(c, _engine.Database.Sessions(200).Select(SessionJson)); return;
            case "/api/alerts": Json(c, _engine.AlertHistory()); return;
            case "/api/report": Reply(c, 200, "text/plain; charset=utf-8", _engine.Diagnostics()); return;
        }

        if (method != "POST") { Reply(c, 404, "text/plain", "not found"); return; }
        JsonObject body;
        try { body = JsonNode.Parse(c.Request.InputStream)?.AsObject() ?? new JsonObject(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { Reply(c, 400, "text/plain", "bad json"); return; }

        switch (path)
        {
            case "/api/session":
            {
                if ((string?)body["action"] == "start")
                {
                    if (_engine.Database.ActiveSessionId is null)
                    {
                        string name = ((string?)body["name"])?.Trim() ?? "";
                        _engine.StartSession(name.Length > 0 ? name[..Math.Min(60, name.Length)] : "جلسة " + DateTime.Now.ToString("HH:mm"));
                    }
                }
                else _engine.StopSession();
                Json(c, new { ok = true });
                return;
            }
            case "/api/calibration":
                if (body["clear"]?.GetValue<bool>() == true) _engine.ClearCalibration();
                else if (!_engine.AddCalibration((string?)body["state"] ?? "other", (double?)body["meterW"] ?? 0))
                { Reply(c, 400, "text/plain", "bad reading"); return; }
                Json(c, new { calibration = CalibrationJson() });
                return;
            case "/api/quit":
                Json(c, new { ok = true });
                _options.Quit?.Invoke();
                return;
            case "/api/settings":
                try { Json(c, new { settings = _engine.UpdateSettings(body) }); }
                catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
                { Reply(c, 400, "text/plain", "bad settings"); }
                return;
        }
        Reply(c, 404, "text/plain", "not found");
    }

    private object CalibrationJson()
    {
        var (points, error) = _engine.CalibrationInfo();
        return new { points = points.Select(p => new { state = p.State, modelW = p.ModelW, meterW = p.MeterW }), errorW = error };
    }

    private static object SessionJson(Core.Storage.SessionInfo s) => new
    {
        id = s.Id, name = s.Name, startMs = s.StartMs, endMs = s.EndMs, wh = s.Wh, seconds = s.Seconds,
        avgW = s.AverageW, peakW = s.PeakW, interrupted = s.Interrupted,
    };

    private object State()
    {
        var now = Engine.StartOfDayMs();
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (nowMs - _totals.At > 5000 || _totals.Day is null)
            _totals = (nowMs, _engine.Database.Total(now, nowMs + 1000), _engine.Database.Total(Engine.StartOfMonthMs(), nowMs + 1000));

        var s = _engine.Latest;
        var active = _engine.Database.ActiveSessionId is long id ? _engine.Database.Sessions(1, id).FirstOrDefault() : null;
        return new
        {
            version = typeof(Server).Assembly.GetName().Version?.ToString(3) ?? "2.0.0",
            platform = _options.Platform,
            now = s is null ? null : new
            {
                watts = s.Reading.Watts, error = s.Reading.ErrorWatts,
                source = s.Reading.Source switch { PowerSource.Battery => "battery", PowerSource.CpuCounter => "counter", _ => "model" },
                raw = s.Reading.RawWatts, cpuW = s.CpuW, gpuW = s.GpuW, cpuUtil = s.CpuUtilPct, baseW = s.BaseW,
                learned = s.LearnedSamples, onBattery = !s.Battery.OnMains, batteryPct = s.Battery.Percent, fg = s.Foreground,
            },
            today = new { wh = _totals.Day.Wh, avgW = _totals.Day.AverageW, peakW = _totals.Day.PeakW },
            month = new { wh = _totals.Month.Wh, avgW = _totals.Month.AverageW, peakW = _totals.Month.PeakW },
            session = active is null ? null : new { id = active.Id, name = active.Name, startMs = active.StartMs, wh = active.Wh, seconds = active.Seconds, avgW = active.AverageW },
            calibration = CalibrationJson(),
            settings = _engine.Settings,
            hardware = new { status = _engine.HardwareStatus, cpu = _engine.CpuName, cpuCounter = s?.CpuCounterLive ?? false },
        };
    }

    private object Apps(string range)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long from = range switch { "hour" => now - 3_600_000, "month" => Engine.StartOfMonthMs(), _ => Engine.StartOfDayMs() };
        var rows = _engine.Database.Apps(from, now + 1000, 30);
        double total = _engine.Database.Total(from, now + 1000).Wh;
        double used = rows.Sum(r => r.Wh);
        return new { apps = rows.Select(r => new { app = r.App, wh = r.Wh, fgSec = r.ForegroundSeconds }), totalWh = total, restWh = Math.Max(0, total - used) };
    }

    private object Buckets(int sizeMinutes, int count)
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        int offset = (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes;
        long nowMinute = nowMs / 60000;
        long currentIndex = (nowMinute + offset) / sizeMinutes;
        long firstStart = (currentIndex - count + 1) * sizeMinutes - offset;
        var found = _engine.Database.Buckets(firstStart * 60000, nowMs + 60000, sizeMinutes, offset)
                           .ToDictionary(b => b.StartMs);
        var rows = new List<object>(count);
        for (int i = 0; i < count; i++)
        {
            long start = ((currentIndex - i) * sizeMinutes - offset) * 60000;
            found.TryGetValue(start, out var b);
            rows.Add(new { start, wh = b?.Wh ?? 0, avgW = b?.AverageW ?? 0, peakW = b?.PeakW ?? 0 });
        }
        return rows;
    }

    private static int Int(string? text, int fallback) => int.TryParse(text, out int v) ? v : fallback;

    private static void Json(HttpListenerContext c, object value) =>
        Reply(c, 200, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(value, Engine.Json));

    private static void Reply(HttpListenerContext c, int status, string type, string text) =>
        Reply(c, status, type, Encoding.UTF8.GetBytes(text));

    private static void Reply(HttpListenerContext c, int status, string type, byte[] bytes)
    {
        c.Response.StatusCode = status;
        c.Response.ContentType = type;
        c.Response.ContentLength64 = bytes.Length;
        c.Response.OutputStream.Write(bytes, 0, bytes.Length);
        c.Response.Close();
    }

    public void Dispose()
    {
        try { _listener.Stop(); _listener.Close(); } catch (ObjectDisposedException) { }
    }
}

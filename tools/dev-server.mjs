// Serves the interface with made-up data so the design can be developed and screenshotted without Windows.
// Usage: node tools/dev-server.mjs [port] [model|counter|battery]
import http from "node:http";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = path.join(path.dirname(fileURLToPath(import.meta.url)), "..", "src", "PowerMeter.Host", "Web");
const port = Number(process.argv[2] || 5180);
const source = process.argv[3] || "counter";
const types = { ".html": "text/html; charset=utf-8", ".css": "text/css", ".js": "text/javascript", ".woff2": "font/woff2" };

let seed = 7;
const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
const now = Date.now();
const watts = t => 24 + 9 * Math.sin(t / 90000) + (Math.floor(t / 240000) % 3 === 0 ? 22 : 0) + 3 * Math.sin(t / 7000);
const err = source === "battery" ? 1.3 : source === "counter" ? 4.1 : 6.4;

let settings = { pricePerKwh: 0.6, currency: "₪", dailyBudget: 1.5, monthlyBudget: 30, highWatts: 55, quietFromHour: 23, quietToHour: 7, notifications: true, widget: false, autostart: false, theme: process.env.THEME || "auto", muted: "digest" };
let session = null;
let calibration = { points: [{ state: "idle", modelW: 14.2, meterW: 16.1 }, { state: "video", modelW: 27.8, meterW: 30.4 }], errorW: null };
const sessions = [
  { id: 3, name: "تصدير فيديو 4K", startMs: now - 6 * 3600e3, endMs: now - 5 * 3600e3, lastMs: now - 5 * 3600e3, wh: 61.3, seconds: 3600, peakW: 92, interrupted: false, avgW: 61.3 },
  { id: 2, name: "تصدير فيديو 1080p", startMs: now - 9 * 3600e3, endMs: now - 8.5 * 3600e3, lastMs: now - 8.5 * 3600e3, wh: 24.6, seconds: 1800, peakW: 70, interrupted: false, avgW: 49.2 },
  { id: 1, name: "لعبة", startMs: now - 30 * 3600e3, endMs: now - 28 * 3600e3, lastMs: now - 28 * 3600e3, wh: 88.0, seconds: 7200, peakW: 64, interrupted: true, avgW: 44 },
];

function snapshot() {
  const t = Date.now(), w = watts(t), cpu = Math.max(2, w * 0.42), gpu = Math.max(0, w * 0.16);
  return {
    version: "2.0.0",
    platform: process.env.PLATFORM || "windows",
    now: { watts: w, error: err, source, raw: w - 1.7, cpuW: cpu, gpuW: gpu, cpuUtil: 38, baseW: source === "model" ? null : 8.4, learned: 240, onBattery: source === "battery", batteryPct: 82, fg: "chrome" },
    today: { wh: 142.6, avgW: 31.2, peakW: 88.4 },
    month: { wh: 2410.2, avgW: 28, peakW: 96 },
    session: session && { ...session, wh: (t - session.startMs) / 3600e3 * 31, seconds: (t - session.startMs) / 1000, avgW: 31 },
    calibration, settings,
    hardware: { status: source === "model" ? "failed: driver blocked" : "open", cpu: "Intel(R) Core(TM) i5-6200U CPU @ 2.30GHz", cpuCounter: source !== "model" },
  };
}

function buckets(size, count) {
  const step = size === "day" ? 86400e3 : 3600e3, out = [];
  const start = Math.floor(now / step) * step;
  for (let i = 0; i < count; i++) {
    const hourly = size === "hour", base = hourly ? 18 + 20 * Math.abs(Math.sin((count - i) / 4)) : 30 + 14 * Math.sin(i / 3);
    const avg = i > 24 && !hourly && i % 11 === 0 ? 0 : base + rnd() * 8;
    out.push({ start: start - i * step, avgW: avg, wh: avg * (hourly ? 1 : 24 * 0.6), peakW: avg * 1.9 });
  }
  return out;
}

const apps = [["chrome", 38], ["Code", 21], ["Premiere", 17], ["Spotify", 4.2], ["Telegram", 2.6], ["explorer", 1.4]];

function api(url, body) {
  const u = new URL(url, "http://x");
  switch (u.pathname) {
    case "/api/state": return snapshot();
    case "/api/alerts": return [
      { tsMs: now - 40 * 60e3, kind: "hog", title: "برنامج بالخلفية بياكل كهربا", text: "Premiere شغّال بالخلفية وبياخد حوالي 14 واط (38% من سحبك). وقّفه إذا مش لازم.", why: "عادةً بياخد حوالي 9 واط لما بيشتغل." },
      { tsMs: now - 5 * 3600e3, kind: "session", title: "خلصت جلسة «تصدير فيديو 4K»", text: "0.061 كيلوواط ساعة (0.037 ₪)، متوسط 61 واط خلال 60 دقيقة. أعلى من معدّل جلساتك بـ 35%.", why: "مقارنة مع 3 جلسة سابقة بنفس الاسم." },
      { tsMs: now - 26 * 3600e3, kind: "forecast", title: "ميزانية الشهر", text: "بهالمعدّل رح توصل ميزانية الشهر (30.00 ₪) يوم 27. المتوقع آخر الشهر 34.20 ₪.", why: "محسوب من معدّل 12 يوم سابقة، مع حساب الجمعة والسبت لحالهم." },
    ];
    case "/api/live": return Array.from({ length: 300 }, (_, i) => { const t = Date.now() - (299 - i) * 2000; return { t, w: watts(t), e: err }; });
    case "/api/apps": {
      const k = { hour: 0.15, day: 1, month: 24 }[u.searchParams.get("range")] ?? 1;
      const list = apps.map(([app, wh]) => ({ app, wh: wh * k, fgSec: wh * k * 90 }));
      const used = list.reduce((a, b) => a + b.wh, 0), rest = used * 1.35;
      return { apps: list, totalWh: used + rest, restWh: rest };
    }
    case "/api/buckets": return buckets(u.searchParams.get("size"), Number(u.searchParams.get("count")));
    case "/api/sessions": return session ? [{ id: 4, name: session.name, startMs: session.startMs, endMs: null, wh: 3, seconds: 600, avgW: 31, interrupted: false }, ...sessions] : sessions;
    case "/api/session": if (body.action === "start") session = { id: 4, name: body.name || "جلسة", startMs: Date.now() }; else session = null; return { ok: true };
    case "/api/calibration":
      calibration = body.clear ? { points: [], errorW: null } : { points: [...calibration.points, { state: body.state, modelW: watts(Date.now()), meterW: body.meterW }], errorW: calibration.points.length >= 2 ? 1.8 : null };
      return { ok: true, calibration };
    case "/api/settings": settings = { ...settings, ...body }; return { ok: true, settings };
  }
  return null;
}

http.createServer((req, res) => {
  let data = "";
  req.on("data", c => (data += c));
  req.on("end", () => {
    if (req.url.startsWith("/api/")) {
      const out = api(req.url, data ? JSON.parse(data) : undefined);
      res.writeHead(out ? 200 : 404, { "Content-Type": "application/json" });
      return res.end(JSON.stringify(out ?? {}));
    }
    const file = path.join(root, req.url === "/" ? "index.html" : decodeURIComponent(req.url.split("?")[0]));
    if (!file.startsWith(root) || !fs.existsSync(file)) { res.writeHead(404); return res.end(); }
    res.writeHead(200, { "Content-Type": types[path.extname(file)] || "application/octet-stream" });
    fs.createReadStream(file).pipe(res);
  });
}).listen(port, () => console.log(`http://localhost:${port}/  (${source})`));

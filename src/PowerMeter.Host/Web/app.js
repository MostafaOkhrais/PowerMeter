"use strict";

const $ = (s, e = document) => e.querySelector(s);
const esc = s => String(s).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
const num = (v, d = 1) => Number(v).toLocaleString("en", { minimumFractionDigits: d, maximumFractionDigits: d });
const N = (v, d = 1) => `<span class="num">${num(v, d)}</span>`;
const U = (v, unit, d = 1) => `<span class="num">${num(v, d)} ${unit}</span>`;
const api = async (path, body) => {
  const r = await fetch(path, body === undefined ? undefined
    : { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });
  if (!r.ok) throw new Error(path + " " + r.status);
  return r.json();
};

const SOURCES = {
  battery: ["measured", "مقاس من البطارية"],
  counter: ["counter", "عدّاد المعالج وتقدير الباقي"],
  model: ["model", "تقدير من حمل المعالج"],
};
const STATES = { idle: "خامل", video: "فيديو", load: "ضغط عالي", charge: "شحن", other: "غير ذلك" };

let state = null;
let view = "now";
let timer10 = 0;
let mounted = false;
const money = (wh, s = state) => wh / 1000 * s.settings.pricePerKwh;
const cur = () => esc(state.settings.currency);
const dur = sec => {
  sec = Math.round(sec);
  const h = Math.floor(sec / 3600), m = Math.floor(sec % 3600 / 60);
  return h ? `${h} س ${m} د` : m ? `${m} د ${sec % 60} ث` : `${sec} ث`;
};
const kwh = wh => wh >= 1000 ? U(wh / 1000, "kWh", 3) : U(wh, "Wh", 1);

function toast(text) {
  const t = document.createElement("div");
  t.className = "toast"; t.textContent = text; t.setAttribute("role", "status");
  document.body.append(t);
  setTimeout(() => t.remove(), 2600);
}

/* ---------- the meter plate: a spinning disc and a roll counter, like the old street meters ---------- */
const THRESHOLDS = [40, 60, 100, 160, 240, 400, 720];
let rulerMax = 0;
const pickMax = w => {
  const need = THRESHOLDS.find(t => w * 1.12 <= t) ?? 1000;
  if (!rulerMax || need > rulerMax) return need;
  const lower = THRESHOLDS.filter(t => t < rulerMax).pop();
  return lower && w * 1.12 < lower * 0.8 ? lower : rulerMax;
};

const REDUCED = matchMedia("(prefers-reduced-motion: reduce)").matches;
const WH_PER_TURN = 0.1;          // the disc makes one turn for every 0.1 Wh, so faster draw spins it faster
let discAngle = 0, discW = 0, discTarget = 0, discLast = 0, discRunning = false;

function spin(t) {
  const disc = $("#disc");
  if (!disc) { discRunning = false; return; }
  const dt = Math.min(0.25, (t - discLast) / 1000); discLast = t;
  discW += (discTarget - discW) * Math.min(1, dt * 1.8);
  discAngle = (discAngle + discW / (WH_PER_TURN * 3600) * 360 * dt) % 360;
  disc.setAttribute("transform", `rotate(${discAngle.toFixed(2)} 70 70)`);
  requestAnimationFrame(spin);
}
function startDisc() {
  if (REDUCED || discRunning) return;
  discRunning = true; discLast = performance.now(); requestAnimationFrame(spin);
}

function discSvg() {
  const slots = Array.from({ length: 12 }, (_, i) => `<rect x="68.6" y="22" width="2.8" height="10" rx="1.2" transform="rotate(${i * 30} 70 70)"/>`).join("");
  return `<svg viewBox="0 0 140 140" role="img" aria-label="قرص العدّاد، بيلف أسرع كل ما زاد السحب">
    <defs>
      <radialGradient id="metal" cx="42%" cy="36%" r="75%"><stop offset="0" stop-color="#F2F5F7"/><stop offset=".6" stop-color="#C3CBD2"/><stop offset="1" stop-color="#97A2AC"/></radialGradient>
      <linearGradient id="glare" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#fff" stop-opacity=".34"/><stop offset=".42" stop-color="#fff" stop-opacity="0"/></linearGradient>
    </defs>
    <circle cx="70" cy="70" r="67" fill="#0B1218"/>
    <g id="disc">
      <circle cx="70" cy="70" r="58" fill="url(#metal)"/>
      <circle cx="70" cy="70" r="46" fill="none" stroke="#8793A0" stroke-width=".8" opacity=".7"/>
      <circle cx="70" cy="70" r="30" fill="none" stroke="#8793A0" stroke-width=".8" opacity=".5"/>
      <g fill="#6F7B87" opacity=".55">${slots}</g>
      <rect x="66.4" y="12.5" width="7.2" height="17" rx="1" fill="#D8412C"/>
      <circle cx="70" cy="70" r="5" fill="#59646F"/>
    </g>
    <circle cx="70" cy="70" r="67" fill="url(#glare)"/>
    <circle cx="70" cy="70" r="66" fill="none" stroke="#2B3A47" stroke-width="2"/>
  </svg>`;
}

const digitColumn = () => `<span class="dg"><span class="strip">${[0,1,2,3,4,5,6,7,8,9].map(d => `<b>${d}</b>`).join("")}</span></span>`;

function plateSkeleton() {
  return `<section class="plate" aria-label="عدّاد السحب الحالي">
    <i class="screw a"></i><i class="screw b"></i><i class="screw c"></i><i class="screw d"></i>
    <header><b>عدّاد كهرباء</b><span>Power Meter</span></header>
    <div class="plate-main">
      <div class="readout">
        <div class="watts"><span class="num" id="d-read">--</span><small>واط</small></div>
        <div class="ruler"><div id="r-band"></div><div id="r-mark"></div></div>
        <div class="r-labs num" id="r-labs"></div>
        <div class="plate-meta"><span class="pill" id="src"><i></i><span></span></span><span id="err"></span></div>
      </div>
      <div class="disc-win">${discSvg()}</div>
    </div>
    <footer>
      <div class="glass num">${digitColumn().repeat(5)}</div>
      <span class="cap">كيلوواط ساعة هالشهر<br><small>آخر خانة (الحمرا) = عُشر</small></span>
    </footer>
  </section>`;
}

function updatePlate(n, monthWh) {
  const max = pickMax(n.watts + n.error), pct = v => `${Math.min(100, Math.max(0, v / max * 100)).toFixed(2)}%`;
  if (max !== rulerMax) {
    rulerMax = max;
    $("#r-labs").innerHTML = [0, 1, 2, 3, 4].map(i => `<span>${Math.round(max * i / 4)}</span>`).join("");
  }
  const lo = Math.max(0, n.watts - n.error), hi = n.watts + n.error;
  const band = $("#r-band"); band.style.left = pct(lo); band.style.width = `calc(${pct(hi)} - ${pct(lo)})`;
  $("#r-mark").style.left = pct(n.watts);
  $("#d-read").textContent = num(n.watts, n.watts < 100 ? 1 : 0);
  discTarget = n.watts; if (!discRunning) { discW = n.watts; startDisc(); }
  const tenths = String(Math.min(99999, Math.floor(monthWh / 100))).padStart(5, "0");
  document.querySelectorAll(".glass .strip").forEach((s, i) => { s.style.transform = `translateY(calc(${-tenths[i]} * 1.2em))`; });
}

/* ---------- charts ---------- */
function niceMax(v) {
  const e = Math.pow(10, Math.floor(Math.log10(v * 1.08)));
  return [1, 2, 4, 6, 8, 10].map(m => m * e).find(m => m >= v * 1.08) ?? 10 * e;
}

function drawChart(svg, { points, band, yUnit = "", format = v => num(v, 0), label }) {
  const W = svg.clientWidth || 600, H = 190, L = 40, R = 8, T = 10, B = 24;
  svg.setAttribute("viewBox", `0 0 ${W} ${H}`);
  if (!points.length) { svg.innerHTML = ""; return; }
  const ymax = niceMax(Math.max(...points.map(p => p.y + (band ? p.e || 0 : 0)), 1));
  const x = i => L + (W - L - R) * (points.length === 1 ? 0.5 : i / (points.length - 1));
  const y = v => T + (H - T - B) * (1 - v / ymax);
  let s = "";
  for (let i = 0; i <= 4; i++) {
    const v = ymax * i / 4;
    s += `<line class="grid-l" x1="${L}" x2="${W - R}" y1="${y(v)}" y2="${y(v)}"/><text class="axis" x="${L - 7}" y="${y(v) + 4}" text-anchor="end">${format(v)}</text>`;
  }
  if (band) {
    const up = points.map((p, i) => `${x(i)},${y(p.y + (p.e || 0))}`);
    const down = points.map((p, i) => `${x(i)},${y(Math.max(0, p.y - (p.e || 0)))}`).reverse();
    s += `<polygon class="band-a" points="${up.concat(down).join(" ")}"/>`;
  }
  s += `<polyline class="line" points="${points.map((p, i) => `${x(i)},${y(p.y)}`).join(" ")}"/>`;
  s += `<text class="axis" x="${L}" y="${H - 6}" text-anchor="start">${label(points[0])}</text><text class="axis" x="${W - R}" y="${H - 6}" text-anchor="end">${label(points.at(-1))}</text>`;
  svg.innerHTML = s;
  attachTip(svg, points, x, p => `${num(p.y, 1)} W${p.e ? " ± " + num(p.e, 1) : ""} · ${label(p)}`);
}

function drawBars(svg, { points, format, label, tip, current }) {
  const W = svg.clientWidth || 600, H = 190, L = 44, R = 6, T = 10, B = 24;
  svg.setAttribute("viewBox", `0 0 ${W} ${H}`);
  const ymax = niceMax(Math.max(...points.map(p => p.y), 0.001));
  const slot = (W - L - R) / points.length, bw = Math.max(2, slot * 0.68);
  let s = "";
  for (let i = 0; i <= 4; i++) {
    const v = ymax * i / 4, yy = T + (H - T - B) * (1 - v / ymax);
    s += `<line class="grid-l" x1="${L}" x2="${W - R}" y1="${yy}" y2="${yy}"/><text class="axis" x="${L - 7}" y="${yy + 4}" text-anchor="end">${format(v)}</text>`;
  }
  points.forEach((p, i) => {
    const h = Math.max(p.y > 0 ? 2 : 1.5, (H - T - B) * p.y / ymax), bx = L + slot * i + (slot - bw) / 2;
    s += `<rect class="bar${p.y <= 0 ? " zero" : ""}${i === current ? " now" : ""}" x="${bx}" y="${H - B - h}" width="${bw}" height="${h}" rx="2" data-i="${i}"/>`;
  });
  const every = Math.ceil(points.length / 8);
  points.forEach((p, i) => { if (i % every === 0) s += `<text class="axis" x="${L + slot * (i + 0.5)}" y="${H - 6}" text-anchor="middle">${label(p)}</text>`; });
  svg.innerHTML = s;
  svg.onmousemove = e => { const r = e.target.closest("rect"); r ? showTip(e, tip(points[+r.dataset.i])) : hideTip(); };
  svg.onmouseleave = hideTip;
}

let tipEl;
function showTip(e, text) {
  tipEl ??= Object.assign(document.createElement("div"), { className: "tip" });
  tipEl.textContent = text; document.body.append(tipEl);
  tipEl.style.left = Math.max(8, e.clientX - tipEl.offsetWidth - 12) + "px"; tipEl.style.top = e.clientY - 38 + "px";
}
const hideTip = () => tipEl?.remove();
function attachTip(svg, points, x, text) {
  svg.onmousemove = e => {
    const box = svg.getBoundingClientRect(), vx = (e.clientX - box.left) * (svg.viewBox.baseVal.width / box.width);
    let best = 0, d = 1e9;
    points.forEach((p, i) => { const dd = Math.abs(x(i) - vx); if (dd < d) { d = dd; best = i; } });
    showTip(e, text(points[best]));
  };
  svg.onmouseleave = hideTip;
}

/* ---------- views ---------- */
const main = $("#main");

const KINDS = [
  ["anomaly", "سحب أعلى من عادتك", "بيقارن السحب بعادتك بنفس الساعة ونفس اليوم"],
  ["hog", "برنامج بالخلفية بياكل كهربا", "بيقارنه بعادة البرنامج نفسه"],
  ["forecast", "توقّع الميزانية", "بيحكيلك قبل ما تخلص ميزانية الشهر"],
  ["digest", "ملخص أمس", "مرة باليوم، بعد ساعات الهدوء"],
  ["session", "ملخص الجلسة", "لما توقّف جلسة، مقارنة مع جلساتك السابقة"],
];

async function loadAlerts() {
  const list = await api("/api/alerts").catch(() => null), box = $("#alert-list");
  if (!box || !list || !list.length) return;
  box.innerHTML = list.slice(0, 8).map(a => `<div class="alog-item"><div class="alog-top"><b>${esc(a.title)}</b>
    <span class="faint small num">${new Date(a.tsMs).toLocaleString("en-GB", { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit", hour12: false }).replace(",", "")}</span></div>
    <div class="small">${esc(a.text)}</div>${a.why ? `<div class="faint small">ليش؟ ${esc(a.why)}</div>` : ""}</div>`).join("");
}

const views = {
  now: {
    mount() {
      main.innerHTML = `
        <h1>هلأ</h1><p class="lede" id="status"></p>
        <div class="grid cols-2">
          ${plateSkeleton()}
          <div class="stack">
            <section class="card tight"><h2>اليوم</h2><div class="big" id="today-cost"></div><div id="today-kv"></div></section>
            <section class="card tight"><h2>هالشهر</h2><div class="big" id="month-cost"></div></section>
            <section class="card tight" id="session"></section>
          </div>
        </div>
        <section class="card" style="margin-top:16px"><h2>آخر 10 دقايق</h2><svg class="chart" id="live" role="img" aria-label="رسم السحب آخر عشر دقايق"></svg></section>
        <div class="grid cols-2" style="margin-top:16px">
          <section class="card"><h2>من وين جاي السحب</h2><div class="split" id="split"></div><div class="legend" id="legend"></div></section>
          <section class="card"><h2>قديش القراءة دقيقة؟</h2><div id="accuracy"></div></section>
        </div>`;
      rulerMax = 0;
      views.now.refresh();
      timer10 = setInterval(views.now.refresh, 10000);
    },
    async refresh() {
      const rows = await api("/api/live?seconds=600").catch(() => []);
      const svg = $("#live"); if (!svg) return;
      drawChart(svg, { points: rows.map(r => ({ t: r.t, y: r.w, e: r.e })), band: true, format: v => num(v, 0),
                       label: p => new Date(p.t).toLocaleTimeString("en", { hour: "2-digit", minute: "2-digit", hour12: false }) });
    },
    update(s) {
      const n = s.now, [cls, text] = SOURCES[n.source];
      $("#status").textContent = n.onBattery ? "الجهاز على البطارية، والقراءة مقاسة منها مباشرة."
        : "الجهاز على الشاحن. السحب من الكهرباء بيتقدّر كل ثانيتين.";
      updatePlate(n, s.month.wh);
      $("#src").className = `pill ${cls}`; $("#src span").textContent = text;
      $("#err").innerHTML = `± ${N(n.error)} واط`;
      $("#today-cost").innerHTML = `${N(money(s.today.wh), 2)} <small>${cur()}</small>`;
      $("#today-kv").innerHTML = `<div class="kv"><span>الاستهلاك</span><span>${kwh(s.today.wh)}</span></div>
        <div class="kv"><span>المتوسط · الأعلى</span><span><span class="num">${num(s.today.avgW, 0)} · ${num(s.today.peakW, 0)} W</span></span></div>`;
      $("#month-cost").innerHTML = `${N(money(s.month.wh), 2)} <small>${cur()} · ${kwh(s.month.wh)}</small>`;
      const ses = s.session;
      $("#session").innerHTML = ses
        ? `<h2>الجلسة: ${esc(ses.name)}</h2><div class="kv"><span>المدة</span><span>${dur(ses.seconds)}</span></div>
           <div class="kv"><span>الاستهلاك</span><span>${kwh(ses.wh)} · ${N(money(ses.wh), 3)} ${cur()}</span></div>
           <button class="btn quiet" data-act="stop" style="margin-top:10px">أوقف الجلسة</button>`
        : `<h2>الجلسات</h2><p class="muted small" style="margin-bottom:10px">سجّل قديش بتاكل شغلة معينة، مثل تصدير فيديو أو لعبة.</p>
           <button class="btn quiet" data-act="start">ابدأ جلسة</button>`;
      const rest = Math.max(0, n.watts - n.cpuW - n.gpuW);
      const parts = [["المعالج", n.cpuW, "var(--lapis)"], ["كرت الشاشة", n.gpuW, "var(--green)"], ["الشاشة وباقي القطع", rest, "var(--faint)"]];
      $("#split").innerHTML = parts.map(([, w, c]) => `<div style="flex:${Math.max(w, 0.05)};background:${c}"></div>`).join("");
      $("#legend").innerHTML = parts.map(([l, w, c]) => `<div><i style="background:${c}"></i>${l}<b>${U(w, "W")}</b></div>`).join("");
      $("#accuracy").innerHTML = accuracyNote(s);
    },
  },

  apps: {
    range: "day",
    mount() {
      main.innerHTML = `<h1>البرامج</h1><p class="lede">مين من برامجك بياكل كهربا أكثر. الأرقام تقديرية: بتتوزّع حسب استخدام كل برنامج للمعالج والكرت.</p>
        <div class="seg" role="group" aria-label="الفترة">
          ${[["hour", "هالساعة"], ["day", "اليوم"], ["month", "الشهر"]].map(([k, t]) => `<button data-range="${k}" aria-pressed="${k === views.apps.range}">${t}</button>`).join("")}
        </div><section class="card" id="apps-body"></section>`;
      views.apps.refresh(); timer10 = setInterval(views.apps.refresh, 10000);
    },
    async refresh() {
      const d = await api("/api/apps?range=" + views.apps.range).catch(() => null);
      const el = $("#apps-body"); if (!el || !d) return;
      if (!d.apps.length) { el.innerHTML = `<p class="empty">لسا ما في بيانات للفترة هاي. خلي التطبيق شغّال وبتبلّش تظهر.</p>`; return; }
      const top = Math.max(...d.apps.map(a => a.wh), d.restWh, 0.001);
      const row = (i, name, wh, fg, soft) => `<tr><td class="faint">${i}</td><td ${soft ? 'class="muted"' : ""}>${name}</td>
        <td><div class="rank"><i style="width:${Math.max(1, wh / top * 100)}%"></i></div></td>
        <td class="r">${U(d.totalWh ? wh / d.totalWh * 100 : 0, "%", 1).replace(" %", "%")}</td><td class="r">${N(wh, 1)}</td>
        <td class="r">${N(money(wh), 4)} ${cur()}</td><td class="r muted">${fg ? dur(fg) : "—"}</td></tr>`;
      el.innerHTML = `<table><thead><tr><th>#</th><th>البرنامج</th><th></th><th class="r">الحصة</th><th class="r">Wh</th><th class="r">التكلفة</th><th class="r">وقت قدّامك</th></tr></thead><tbody>
        ${d.apps.map((a, i) => row(i + 1, esc(a.app), a.wh, a.fgSec)).join("")}
        ${row("", "الجهاز نفسه (شاشة، قطع، خامل)", d.restWh, 0, true)}</tbody></table>
        <p class="muted small" style="margin-top:14px">المجموع: <b>${kwh(d.totalWh)}</b> · ${N(money(d.totalWh), 3)} ${cur()}</p>`;
    },
  },

  days: {
    mount() {
      main.innerHTML = `<h1>الأيام</h1><p class="lede">استهلاكك على مدى الأيام والساعات.</p>
        <section class="card"><h2>آخر 30 يوم (kWh)</h2><svg class="chart" id="b-days"></svg></section>
        <section class="card" style="margin-top:16px"><h2>آخر 24 ساعة (واط بالمتوسط)</h2><svg class="chart" id="b-hours"></svg></section>
        <section class="card" style="margin-top:16px"><h2>تفصيل الأيام</h2><div id="day-table"></div></section>`;
      views.days.refresh(); timer10 = setInterval(views.days.refresh, 10000);
    },
    async refresh() {
      const [days, hours] = await Promise.all([api("/api/buckets?size=day&count=30"), api("/api/buckets?size=hour&count=24")]).catch(() => [null, null]);
      if (!days || !$("#b-days")) return;
      const D = d => new Date(d.start).toLocaleDateString("en", { day: "2-digit", month: "2-digit" });
      drawBars($("#b-days"), { points: days.slice().reverse().map(d => ({ ...d, y: d.wh / 1000 })), format: v => num(v, v < 10 ? 2 : 1),
        label: D, tip: d => `${D(d)} · ${num(d.wh / 1000, 3)} kWh · ${num(money(d.wh), 2)} ${state.settings.currency}`, current: days.length - 1 });
      const H = h => new Date(h.start).toLocaleTimeString("en", { hour: "2-digit", hour12: false }) + ":00";
      drawBars($("#b-hours"), { points: hours.slice().reverse().map(h => ({ ...h, y: h.avgW })), format: v => num(v, 0),
        label: H, tip: h => `${H(h)} · ${num(h.avgW, 1)} W · ${num(h.wh, 1)} Wh`, current: hours.length - 1 });
      $("#day-table").innerHTML = `<table><thead><tr><th>اليوم</th><th class="r">kWh</th><th class="r">التكلفة</th><th class="r">متوسط W</th><th class="r">أعلى W</th></tr></thead><tbody>
        ${days.filter(d => d.wh > 0).slice(0, 14).map(d => `<tr><td>${new Date(d.start).toLocaleDateString("ar-EG-u-nu-latn", { weekday: "long", day: "numeric", month: "numeric" })}</td>
          <td class="r">${N(d.wh / 1000, 3)}</td><td class="r">${N(money(d.wh), 2)} ${cur()}</td><td class="r">${N(d.avgW, 1)}</td><td class="r">${N(d.peakW, 0)}</td></tr>`).join("")}</tbody></table>`;
    },
  },

  sessions: {
    mount() {
      main.innerHTML = `<h1>الجلسات</h1><p class="lede">ابدأ جلسة قبل ما تشتغل شغلة، وأوقفها بعدها، وبتعرف قديش كلّفتك.</p>
        <section class="card" id="ses-form"></section>
        <section class="card" style="margin-top:16px"><h2>آخر الجلسات</h2><div id="ses-list"></div></section>
        <section class="card" style="margin-top:16px"><h2>قارن جلستين</h2><div id="ses-cmp"></div></section>`;
      views.sessions.refresh(); timer10 = setInterval(views.sessions.refresh, 10000);
    },
    list: [],
    async refresh() {
      const rows = await api("/api/sessions").catch(() => null);
      if (!rows || !$("#ses-list")) return;
      views.sessions.list = rows;
      const form = $("#ses-form"), live = state?.session;
      if (!form.dataset.mode || form.dataset.mode !== String(!!live)) {
        form.dataset.mode = String(!!live);
        form.innerHTML = live
          ? `<h2>جلسة شغّالة: ${esc(live.name)}</h2><button class="btn" data-act="stop">أوقف الجلسة</button>`
          : `<div class="row2" style="align-items:end"><div class="field"><label for="ses-name">اسم الجلسة</label><input id="ses-name" maxlength="60" placeholder="مثلاً: تصدير فيديو 4K"></div><div><button class="btn" data-act="start">ابدأ الجلسة</button></div></div>`;
      }
      $("#ses-list").innerHTML = rows.length ? `<table><thead><tr><th>الاسم</th><th>بدأت</th><th class="r">المدة</th><th class="r">Wh</th><th class="r">التكلفة</th><th class="r">متوسط W</th></tr></thead><tbody>
        ${rows.map(s => `<tr><td>${esc(s.name)}${s.interrupted ? ' <span class="faint small">(انقطعت)</span>' : ""}${s.endMs ? "" : ' <span class="pill counter"><i></i>شغّالة</span>'}</td>
        <td class="muted"><span class="num">${new Date(s.startMs).toLocaleString("en-GB", { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit", hour12: false }).replace(",", "")}</span></td>
        <td class="r">${dur(s.seconds)}</td><td class="r">${N(s.wh, 2)}</td><td class="r">${N(money(s.wh), 3)} ${cur()}</td><td class="r">${N(s.avgW, 1)}</td></tr>`).join("")}</tbody></table>`
        : `<p class="empty">ما في جلسات لسا.</p>`;
      const done = rows.filter(s => s.endMs && s.seconds > 0);
      const cmp = $("#ses-cmp"), keep = [$("#cmp-a")?.value, $("#cmp-b")?.value];
      if (done.length < 2) { cmp.innerHTML = `<p class="empty">بدك جلستين منتهيتين عالأقل عشان تقارن.</p>`; return; }
      const opts = i => done.map(s => `<option value="${s.id}"${String(s.id) === keep[i] ? " selected" : ""}>${esc(s.name)}</option>`).join("");
      cmp.innerHTML = `<div class="row2"><select id="cmp-a" aria-label="الجلسة الأولى">${opts(0)}</select><select id="cmp-b" aria-label="الجلسة التانية">${opts(1)}</select></div><div id="cmp-out"></div>`;
      if (!keep[1]) $("#cmp-b").selectedIndex = 1;
      views.sessions.compare();
    },
    compare() {
      const a = views.sessions.list.find(s => s.id == $("#cmp-a").value), b = views.sessions.list.find(s => s.id == $("#cmp-b").value);
      if (!a || !b) return;
      const card = s => `<div class="card tight"><h2>${esc(s.name)}</h2><div class="kv"><span>المدة</span><span>${dur(s.seconds)}</span></div><div class="kv"><span>الاستهلاك</span><span>${U(s.wh, "Wh", 2)}</span></div>
        <div class="kv"><span>التكلفة</span><span>${num(money(s.wh), 3)} ${cur()}</span></div><div class="kv"><span>متوسط السحب</span><span>${U(s.avgW, "W")}</span></div></div>`;
      const less = a.wh <= b.wh ? a : b, more = less === a ? b : a;
      const pct = more.wh > 0 ? (1 - less.wh / more.wh) * 100 : 0;
      $("#cmp-out").innerHTML = `<div class="cmp">${card(a)}${card(b)}</div>
        <p class="delta">${a.id === b.id ? "اخترت نفس الجلسة مرتين." : `«${esc(less.name)}» صرفت أقل بـ ${num(pct, 0)}%.`}</p>
        <p class="muted small">المقارنة عادلة بس إذا الشغلة نفسها، مثلاً نفس الفيديو بإعدادين مختلفين.</p>`;
    },
  },

  settings: {
    mount() {
      const s = state.settings, c = state.calibration;
      main.innerHTML = `<h1>الإعدادات</h1><p class="lede">كل شي بينحفظ على جهازك بس.</p>
        <div class="grid cols-2" style="align-items:start">
          <form class="card form" id="set-form">
            <h2>الأسعار والتنبيهات</h2>
            <div class="row2"><div class="field"><label for="s-price">سعر الكيلوواط ساعة</label><input id="s-price" type="number" step="0.01" min="0" value="${s.pricePerKwh}"></div>
              <div class="field"><label for="s-cur">العملة</label><input id="s-cur" maxlength="4" value="${esc(s.currency)}"></div></div>
            <div class="row2"><div class="field"><label for="s-day">ميزانية اليوم (0 = بدون)</label><input id="s-day" type="number" step="0.1" min="0" value="${s.dailyBudget}"></div>
              <div class="field"><label for="s-month">ميزانية الشهر (0 = بدون)</label><input id="s-month" type="number" step="1" min="0" value="${s.monthlyBudget}"></div></div>
            <div class="field"><label for="s-high">نبّهني لما السحب يزيد عن (واط، 0 = بدون)</label><input id="s-high" type="number" step="5" min="0" value="${s.highWatts}"></div>
            <div class="row2"><div class="field"><label for="s-qf">ساعات الهدوء من</label><input id="s-qf" type="number" min="0" max="23" value="${s.quietFromHour}"></div>
              <div class="field"><label for="s-qt">إلى</label><input id="s-qt" type="number" min="0" max="23" value="${s.quietToHour}"></div></div>
            <div class="switch"><div>إشعارات<small>ميزانية وسحب عالي، وبدون إزعاج بساعات الهدوء</small></div><input id="s-notif" type="checkbox" role="switch" ${s.notifications ? "checked" : ""}></div>
            <div class="group"><b>تنبيهات ذكية</b><small>بتتعلّم من عادات استخدامك. أول 3 أيام بتجمع بيانات وبس، وكل نوع بيصير يستنى أكثر لما يتكرر.</small></div>
            ${KINDS.map(([k, title, hint]) => `<div class="switch"><div>${title}<small>${hint}</small></div><input id="s-k-${k}" type="checkbox" role="switch" ${(s.muted || "").split(",").includes(k) ? "" : "checked"}></div>`).join("")}
            ${state.platform === "linux" ? "" : `<div class="switch"><div>ويدجت عالسطح<small>نافذة صغيرة بتعرض السحب الحالي</small></div><input id="s-widget" type="checkbox" role="switch" ${s.widget ? "checked" : ""}></div>`}
            <div class="switch"><div>شغّله مع ويندوز<small>بيفتح تلقائي بعد تسجيل الدخول</small></div><input id="s-auto" type="checkbox" role="switch" ${s.autostart ? "checked" : ""}></div>
            <div class="field"><label for="s-theme">المظهر</label><select id="s-theme">${[["auto", "حسب ويندوز"], ["light", "فاتح"], ["dark", "داكن"]].map(([k, t]) => `<option value="${k}"${s.theme === k ? " selected" : ""}>${t}</option>`).join("")}</select></div>
            <div><button class="btn" type="submit">احفظ</button></div>
          </form>
          <div class="stack">
            <section class="card"><h2>آخر التنبيهات</h2><div id="alert-list" class="alog"><p class="empty">ما في تنبيهات لسا.</p></div></section>
            <section class="card form"><h2>المعايرة بقابس قياس</h2>
              <p class="muted small">وصّل الجهاز بقابس قياس، وسجّل قراءته بنفس لحظة الضغط. 3 قراءات على أحمال مختلفة بتخلّي التطبيق يحسب خطأه الفعلي.</p>
              <div class="kv"><span>قراءة التطبيق هلأ (قبل المعايرة)</span><span id="raw-now">${U(state.now.raw, "W")}</span></div>
              <div class="row2"><div class="field"><label for="c-state">الحالة</label><select id="c-state">${Object.entries(STATES).map(([k, t]) => `<option value="${k}">${t}</option>`).join("")}</select></div>
                <div class="field"><label for="c-w">قراءة القابس (واط)</label><input id="c-w" type="number" step="0.1" min="0"></div></div>
              <div style="display:flex;gap:10px"><button class="btn" type="button" data-act="cal-add">سجّل القراءة</button><button class="btn danger" type="button" data-act="cal-clear">امسح المعايرة</button></div>
              <div id="cal-list">${calList(c)}</div>
            </section>
            <section class="card"><h2>عن التطبيق</h2>
              <p class="muted small">القراءات تقديرية: قريبة من السحب الفعلي، بس مش قياس معتمد ولا بديل عن عدّاد الكهربا. التطبيق بيقيس اللي بيقدر عليه من جوّا الجهاز، وبيقدّر الباقي.</p>
              <p class="muted small" style="margin-top:8px">مبني على فكرة مشروع PowerMeter الأصلي من designibraheem-bot (رخصة MIT). طوّره مصطفى، والكود مفتوح على GitHub.</p>
              <p class="faint small" style="margin-top:8px">الإصدار ${esc(state.version)} · المعالج: ${esc(state.hardware.cpu)} · الحساسات: ${esc(state.hardware.status)}</p>
            </section>
          </div>
        </div>`;
      loadAlerts();
    },
    update(s) { const el = $("#raw-now"); if (el) el.innerHTML = U(s.now.raw, "W"); },
  },
};

function calList(c) {
  if (!c.points.length) return `<p class="muted small">ما في قراءات لسا.</p>`;
  return `<table><thead><tr><th>الحالة</th><th class="r">التطبيق</th><th class="r">القابس</th></tr></thead><tbody>
    ${c.points.map(p => `<tr><td>${esc(STATES[p.state] || "—")}</td><td class="r">${N(p.modelW)}</td><td class="r">${N(p.meterW)}</td></tr>`).join("")}</tbody></table>
    <p class="small ${c.errorW == null ? "muted" : ""}" style="margin-top:8px">${c.errorW == null ? ({ 1: "بدك قراءة وحدة كمان", 2: "بدك قراءتين كمان", 3: "بدك 3 قراءات كمان" }[3 - c.points.length] || "") + " عشان يتحسب الخطأ." : `الخطأ المتوقع حوالي ± ${num(c.errorW, 1)} واط.`}</p>`;
}

function accuracyNote(s) {
  const n = s.now, c = s.calibration, parts = [];
  if (c.errorW != null) parts.push(`<div class="note ok">معايَر بقابس قياس: الخطأ المتوقع حوالي ± ${num(c.errorW, 1)} واط، محسوب من ${c.points.length} قراءات.</div>`);
  else if (n.source === "battery") parts.push(`<div class="note ok">القراءة مقاسة فعلاً من البطارية. وبنفس الوقت الجهاز بيتعلّم استهلاك باقي القطع.</div>`);
  else if (n.baseW == null) parts.push(`<div class="note">افصل الشاحن 5 إلى 10 دقايق وإنت شغّال. هيك التطبيق بيتعلّم استهلاك باقي الجهاز، وبتصير القراءة على الشاحن أقرب.</div>`);
  else parts.push(`<div class="note info">القراءة على الشاحن مبنية على اللي اتعلّمه (${num(n.baseW, 1)} واط لباقي الجهاز). لأدق رقم، سجّل 3 قراءات من قابس قياس من الإعدادات.</div>`);
  if (!s.hardware.cpuCounter) parts.push(`<p class="muted small" style="margin-top:12px">ما في عدّاد واتات للمعالج على جهازك (الدرايفر: ${esc(s.hardware.status)})، فالمعالج بيتقدّر من حمله.</p>`);
  return parts.join("");
}

/* ---------- plumbing ---------- */
async function handle(e) {
  const b = e.target.closest("button"); if (!b) return;
  try {
    if (b.dataset.view) return go(b.dataset.view);
    if (b.dataset.range) { views.apps.range = b.dataset.range; return views.apps.mount(); }
    if (b.dataset.act === "start") { await api("/api/session", { action: "start", name: $("#ses-name")?.value.trim() || "" }); toast("بلّشت الجلسة"); }
    if (b.dataset.act === "stop") { await api("/api/session", { action: "stop" }); toast("وقّفت الجلسة"); }
    if (b.dataset.act === "cal-add") {
      const w = parseFloat($("#c-w").value);
      if (!(w > 0)) return toast("اكتب قراءة القابس أول");
      state.calibration = (await api("/api/calibration", { state: $("#c-state").value, meterW: w })).calibration;
      $("#cal-list").innerHTML = calList(state.calibration); $("#c-w").value = ""; toast("انسجّلت القراءة");
    }
    if (b.dataset.act === "cal-clear") { state.calibration = (await api("/api/calibration", { clear: true })).calibration; $("#cal-list").innerHTML = calList(state.calibration); toast("انمسحت المعايرة"); }
    if (b.dataset.act === "start" || b.dataset.act === "stop") { await tick(); if (view === "sessions") views.sessions.refresh(); }
  } catch { toast("صار خطأ، جرّب كمان مرة"); }
}

async function save(e) {
  e.preventDefault();
  const v = id => $("#" + id).value;
  try {
    const r = await api("/api/settings", { pricePerKwh: +v("s-price"), currency: v("s-cur"), dailyBudget: +v("s-day"), monthlyBudget: +v("s-month"),
      highWatts: +v("s-high"), quietFromHour: +v("s-qf"), quietToHour: +v("s-qt"), notifications: $("#s-notif").checked,
      muted: KINDS.filter(([k]) => !$("#s-k-" + k).checked).map(([k]) => k).join(","), widget: $("#s-widget") ? $("#s-widget").checked : false, autostart: $("#s-auto").checked, theme: v("s-theme") });
    state.settings = r.settings; applyTheme(); toast("انحفظت الإعدادات");
  } catch { toast("ما انحفظت، تأكد من القيم"); }
}

const applyTheme = () => { document.documentElement.dataset.theme = state.settings.theme; };

function go(name) {
  clearInterval(timer10); hideTip();
  view = name; history.replaceState(null, "", "#" + name);
  document.querySelectorAll(".rail button[data-view]").forEach(b => b.toggleAttribute("aria-current", b.dataset.view === name) || b.removeAttribute("aria-current"));
  document.querySelectorAll(".rail button[aria-current]").forEach(b => b.setAttribute("aria-current", "page"));
  views[name].mount(); mounted = true;
  if (views[name].update) views[name].update(state);
  main.focus({ preventScroll: true });
}

async function tick() {
  try { state = await api("/api/state"); } catch { return; }
  applyTheme();
  $("#ver").textContent = "v" + state.version;
  if (mounted && views[view].update) views[view].update(state);
}

document.addEventListener("click", handle);
document.addEventListener("submit", e => { if (e.target.id === "set-form") save(e); });
document.addEventListener("change", e => { if (e.target.id === "cmp-a" || e.target.id === "cmp-b") views.sessions.compare(); });
window.addEventListener("resize", () => { if (view === "now") views.now.refresh(); else if (views[view].refresh) views[view].refresh(); });

(async () => {
  await tick();
  while (!state) { await new Promise(r => setTimeout(r, 800)); await tick(); }
  const start = location.hash.slice(1);
  go(views[start] ? start : "now");
  setInterval(tick, 2000);
})();

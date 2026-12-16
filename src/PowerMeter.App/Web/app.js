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

/* ---------- dial ---------- */
const DIAL = { start: 150, sweep: 240, cx: 150, cy: 150, r: 108 };
const pt = (deg, r) => { const a = deg * Math.PI / 180; return [DIAL.cx + r * Math.cos(a), DIAL.cy + r * Math.sin(a)]; };
const arc = (d0, d1, r) => {
  const [x0, y0] = pt(d0, r), [x1, y1] = pt(d1, r);
  return `M${x0.toFixed(2)} ${y0.toFixed(2)}A${r} ${r} 0 ${d1 - d0 > 180 ? 1 : 0} 1 ${x1.toFixed(2)} ${y1.toFixed(2)}`;
};
const THRESHOLDS = [30, 60, 100, 150, 250, 400, 700];
let dialMax = 0;
const pickMax = w => {
  const need = THRESHOLDS.find(t => w * 1.12 <= t) ?? 1000;
  if (!dialMax || need > dialMax) return need;
  const lower = THRESHOLDS.filter(t => t < dialMax).pop();
  return lower && w * 1.12 < lower * 0.8 ? lower : dialMax;
};

function dialSkeleton() {
  const len = DIAL.r * DIAL.sweep * Math.PI / 180;
  return `<svg viewBox="0 0 300 250" role="img" aria-label="عدّاد السحب الحالي">
    <path class="track" d="${arc(DIAL.start, DIAL.start + DIAL.sweep, DIAL.r)}"/>
    <path class="fill" id="d-fill" d="${arc(DIAL.start, DIAL.start + DIAL.sweep, DIAL.r)}" stroke-dasharray="0 ${len}"/>
    <path class="band" id="d-band" d=""/>
    <g id="d-ticks"></g>
    <g class="needle" id="d-needle"><line x1="150" y1="150" x2="150" y2="68"/></g>
    <circle class="hub" cx="150" cy="150" r="9"/><circle class="hub2" cx="150" cy="150" r="3.5"/>
    <text class="read" id="d-read" x="150" y="214">--</text>
    <text class="unit" x="150" y="236">واط</text>
  </svg>`;
}

function updateDial(w, err) {
  const max = pickMax(w + err);
  const len = DIAL.r * DIAL.sweep * Math.PI / 180;
  const frac = v => Math.min(1, Math.max(0, v / max));
  if (max !== dialMax) {
    dialMax = max;
    let t = "";
    for (let i = 0; i <= 5; i++) {
      const v = max * i / 5, d = DIAL.start + DIAL.sweep * i / 5;
      const [x0, y0] = pt(d, DIAL.r + 11), [x1, y1] = pt(d, DIAL.r + 17), [lx, ly] = pt(d, DIAL.r + 31);
      t += `<line class="tick" x1="${x0}" y1="${y0}" x2="${x1}" y2="${y1}"/><text class="lab" x="${lx}" y="${ly + 4}">${Math.round(v)}</text>`;
    }
    $("#d-ticks").innerHTML = t;
  }
  $("#d-fill").setAttribute("stroke-dasharray", `${len * frac(w)} ${len}`);
  const a = DIAL.start + DIAL.sweep * frac(Math.max(0, w - err)), b = DIAL.start + DIAL.sweep * frac(w + err);
  $("#d-band").setAttribute("d", b - a > 0.4 ? arc(a, b, DIAL.r - 18) : "");
  $("#d-needle").style.transform = `rotate(${DIAL.start + DIAL.sweep * frac(w) - 270}deg)`;
  $("#d-read").textContent = num(w, w < 100 ? 1 : 0);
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

const views = {
  now: {
    mount() {
      main.innerHTML = `
        <h1>هلأ</h1><p class="lede" id="status"></p>
        <div class="grid cols-2">
          <section class="card dial" aria-live="off">
            ${dialSkeleton()}
            <div class="dial-meta"><span class="pill" id="src"><i></i><span></span></span><span id="err"></span>
              <span class="key"><s></s>مجال الخطأ</span></div>
          </section>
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
      dialMax = 0;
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
      updateDial(n.watts, n.error);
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
            <div class="switch"><div>ويدجت عالسطح<small>نافذة صغيرة بتعرض السحب الحالي</small></div><input id="s-widget" type="checkbox" role="switch" ${s.widget ? "checked" : ""}></div>
            <div class="switch"><div>شغّله مع ويندوز<small>بيفتح تلقائي بعد تسجيل الدخول</small></div><input id="s-auto" type="checkbox" role="switch" ${s.autostart ? "checked" : ""}></div>
            <div class="field"><label for="s-theme">المظهر</label><select id="s-theme">${[["auto", "حسب ويندوز"], ["light", "فاتح"], ["dark", "داكن"]].map(([k, t]) => `<option value="${k}"${s.theme === k ? " selected" : ""}>${t}</option>`).join("")}</select></div>
            <div><button class="btn" type="submit">احفظ</button></div>
          </form>
          <div class="stack">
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
              <p class="faint small" style="margin-top:8px">الإصدار ${esc(state.version)} · المعالج: ${esc(state.hardware.cpu)} · الدرايفر: ${esc(state.hardware.status)}</p>
            </section>
          </div>
        </div>`;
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
      widget: $("#s-widget").checked, autostart: $("#s-auto").checked, theme: v("s-theme") });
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

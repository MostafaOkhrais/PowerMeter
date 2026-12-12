import csv
import datetime as dtm
import json
import threading
import time
from collections import deque

import math

import calibration

from config import HOURLY_CSV, HOURLY_JSON, STATE_JSON, cfg, eff, load_json, price, save_json, target_wh

NO_VALUE = -2147483648
MAX_GAP = 20
VRM_EFF = 0.90
CHARGE_EFF = 0.95
BRIGHT_SLOPE0 = 0.06
HOUR_KEYS = {"wh": 0.0, "cpu": 0.0, "gpu": 0.0, "other": 0.0, "chg": 0.0,
             "sec": 0.0, "peak": 0.0, "min": None}

lock = threading.RLock()
hours = load_json(HOURLY_JSON, {})
for _h in hours.values():
    for _k, _v in HOUR_KEYS.items():
        _h.setdefault(_k, _v)
calib = load_json(STATE_JSON, {})
calib.setdefault("other_w", None)
calib.setdefault("n", 0)
calib.setdefault("cal_offset_w", 0.0)
calib.setdefault("cycle", {"base_wh": 0.0, "kilos": 0, "acked": 0, "warned": False})
calib.setdefault("points", [])
calib.setdefault("alerts", {})
calib.setdefault("scr", None)
total_wh_run = sum(h["wh"] for h in hours.values())

live = {"total_w": 0.0, "cpu_w": 0.0, "gpu_w": 0.0, "other_w": 0.0, "charge_w": 0.0,
        "cpu_util": None, "gpu_util": None, "gpu_temp": None, "battery_pct": None,
        "online": None, "charging": None, "discharging": None, "mode": "start", "updated": 0.0,
        "top_app": None, "fg_app": None, "cpu_source": None, "gpu_vendor": None, "gpu_sleep": None, "brightness": None, "loss_w": 0.0}
sess = {"start": time.time(), "wh": 0.0, "sec": 0.0, "peak": 0.0, "min": None, "bat_sec": 0.0}
prev = {"t": None, "pwh": None, "gpu": None, "dis": None, "online": None}
recent = deque(maxlen=400)
recent_raw = deque(maxlen=400)

def hour_key(dt):
    return dt.strftime("%Y-%m-%d %H")

def charger_eff(dc_w):
    frac = max(0.0, dc_w) / max(30.0, float(cfg.get("charger_watts") or 150))
    return max(0.5, eff() - 0.10 * math.exp(-frac / 0.12))

def bright_slope():
    st = calib.get("scr")
    if not st:
        return BRIGHT_SLOPE0
    var = st["bb"] - st["b"] ** 2
    cov = st["br"] - st["b"] * st["r"]
    lam = 100.0
    return min(0.2, max(0.0, (cov + BRIGHT_SLOPE0 * lam) / (max(0.0, var) + lam)))

def learn_other(residual, bright):
    old = calib["other_w"]
    calib["other_w"] = residual if old is None else old * 0.98 + residual * 0.02
    calib["n"] += 1
    if bright is not None:
        st = calib.get("scr")
        if not st:
            calib["scr"] = {"b": bright, "r": residual, "bb": bright * bright, "br": bright * residual}
        else:
            a = 0.01
            for k, v in (("b", bright), ("r", residual), ("bb", bright * bright), ("br", bright * residual)):
                st[k] += a * (v - st[k])

def other_watts_now():
    base = calib["other_w"] if calib.get("other_w") is not None else float(cfg["other_watts"])
    st, b = calib.get("scr"), live.get("brightness")
    if calib.get("other_w") is not None and st and b is not None:
        base += bright_slope() * (b - st["b"])
    return max(0.3, base + calib["cal_offset_w"])

def check_cycle():
    c = calib["cycle"]
    alerts = []
    target = target_wh()
    prog = total_wh_run - c["base_wh"]
    if 0.9 * target <= prog < target and not c["warned"]:
        c["warned"] = True
        alerts.append(("قرّبت على الكيلو",
                       f"باقي {target - prog:.1f} واط ساعة وتوصل {cfg['alert_kwh']:g} كيلوواط ساعة"))
    while prog >= target:
        c["base_wh"] += target
        c["kilos"] += 1
        c["warned"] = False
        prog = total_wh_run - c["base_wh"]
        alerts.append(("وصلت الكيلو",
                       f"استهلكت {cfg['alert_kwh']:g} كيلوواط ساعة (المرة رقم {c['kilos']}) "
                       f"— التكلفة {float(cfg['alert_kwh']) * price():.2f} {cfg['currency']}"))
    return alerts

def reset_cycle():
    with lock:
        calib["cycle"] = {"base_wh": total_wh_run, "kilos": 0, "acked": 0, "warned": False}

def ack_cycle():
    with lock:
        calib["cycle"]["acked"] = calib["cycle"]["kilos"]

def calibrate(measured_wall_w, state=None):
    with lock:
        if live["mode"] != "plugged":
            return False, "المعايرة تحتاج الجهاز موصول بالشاحن"
        if not 5 <= measured_wall_w <= 500:
            return False, "القراءة خارج المعقول (5–500 واط)"
        if state is not None and state not in calibration.STATES:
            return False, "حالة غير معروفة"
        if state == "charge" and live["charge_w"] < 1:
            return False, "البطارية مش عم تشحن هلأ. فضّيها لتحت 80% ووصّل الشاحن"
        if calib["cal_offset_w"]:
            calib.update(cal_offset_w=0.0, calibrated_at=None)
            recent_raw.clear()
            return False, "مسحنا المعايرة القديمة. استنى 30 ثانية واكتب القراءة من جديد"
        pts = [w for t, w in recent_raw if t >= live["updated"] - 30]
        if not pts:
            return False, "استنى كم ثانية لحد ما تتجمّع قراءات"
        before = sum(pts) / len(pts)
        calib["points"] = calibration.add(calib["points"], before, measured_wall_w, state)
        calib["calibrated_at"] = time.time()
        n = len(calib["points"])
        hint = "" if n >= 3 else " — ضيف قراءة بحالة تانية"
        return True, f"انحفظت القراءة {n}: العداد {before:.1f} واط والقابس {measured_wall_w:.1f} واط{hint}"

def reset_calibration():
    with lock:
        calib.update(cal_offset_w=0.0, calibrated_at=None, points=[])

def split_add(t0, t1, total_wh, cpu_wh, gpu_wh, other_wh, chg_wh, power_w):
    span = t1 - t0
    t = t0
    while t < t1 - 1e-9:
        hs = dtm.datetime.fromtimestamp(t).replace(minute=0, second=0, microsecond=0)
        seg_end = min(t1, hs.timestamp() + 3600.0)
        frac = (seg_end - t) / span
        h = hours.setdefault(hour_key(hs), dict(HOUR_KEYS))
        h["wh"] += total_wh * frac
        h["cpu"] += cpu_wh * frac
        h["gpu"] += gpu_wh * frac
        h["other"] += other_wh * frac
        h["chg"] += chg_wh * frac
        h["sec"] += seg_end - t
        h["peak"] = max(h["peak"], power_w)
        h["min"] = power_w if h["min"] is None else min(h["min"], power_w)
        t = seg_end

def _cpu_energy(s, p, dt):
    cpu_pwh = s.get("cpu_pwh")
    if cpu_pwh is None and not s.get("cpu_mw"):
        util = live["cpu_util"] if live["cpu_util"] is not None else 0.0
        lo, hi = float(cfg["cpu_idle_watts"]), float(cfg["cpu_max_watts"])
        return (lo + (hi - lo) * min(100.0, util) / 100.0) * dt / 3600.0, "model"
    if cpu_pwh is not None and p["pwh"] is not None and cpu_pwh >= p["pwh"]:
        return (cpu_pwh - p["pwh"]) / 1e12, "meter"
    return (s.get("cpu_mw") or 0.0) / 1000.0 * dt / 3600.0, "meter"

def process(s):
    global total_wh_run
    now = (s["ts"] / 1000.0) if s.get("ts") else time.time()
    gpu_w = float(s.get("gpu_w") or 0.0)
    online = bool(s["online"]) if s.get("online") is not None else True
    dis_mw = s.get("discharge_mw")
    dis_ok = dis_mw not in (None, NO_VALUE) and dis_mw > 0
    chg_mw = s.get("charge_mw")

    p = dict(prev)
    prev.update(t=now, pwh=s.get("cpu_pwh"), gpu=gpu_w, dis=dis_mw if (not online and dis_ok) else None, online=online)

    with lock:
        for k in ("cpu_util", "gpu_util", "gpu_temp", "gpu_vendor", "battery_pct", "brightness"):
            if s.get(k) is not None:
                live[k] = s[k]
        live.update(gpu_sleep=bool(s.get("gpu_sleep")) if "gpu_w" in s else None, online=online, charging=bool(s.get("charging")), discharging=bool(s.get("discharging")), updated=now)

    dt = now - p["t"] if p["t"] is not None else 0
    if dt <= 0 or dt > MAX_GAP:
        return None

    cpu_wh, source = _cpu_energy(s, p, dt)
    cpu_w = cpu_wh * 3600.0 / dt
    gpu_avg = (p["gpu"] + gpu_w) / 2.0 if p["gpu"] is not None else gpu_w
    gpu_wh = gpu_avg * dt / 3600.0

    if not online or not p["online"]:
        if dis_ok:
            dis_w = dis_mw / 1000.0
            batt_w = (p["dis"] / 1000.0 + dis_w) / 2.0 if p["dis"] is not None else dis_w
            residual = max(0.0, batt_w - cpu_w / VRM_EFF - gpu_avg)
            with lock:
                learn_other(residual, s.get("brightness"))
        else:
            batt_w = cpu_w / VRM_EFF + gpu_avg + other_watts_now()
        with lock:
            live.update(total_w=batt_w, cpu_w=cpu_w, gpu_w=gpu_avg, other_w=max(0.0, batt_w - cpu_w - gpu_avg),
                        charge_w=0.0, mode="battery", cpu_source=source)
            sess["bat_sec"] += dt
        return None

    charge_dc = chg_mw / 1000.0 if (s.get("charging") and chg_mw not in (None, NO_VALUE) and chg_mw > 0) else 0.0
    dc_wh = cpu_wh / VRM_EFF + gpu_wh + (other_watts_now() + charge_dc / CHARGE_EFF) * dt / 3600.0
    e = charger_eff(dc_wh * 3600.0 / dt)
    raw_w = dc_wh / e * 3600.0 / dt
    total_wh = calibration.apply(calib["points"], raw_w) * dt / 3600.0
    chg_wh = charge_dc * dt / 3600.0 / CHARGE_EFF / e
    other_wh = max(0.0, total_wh - cpu_wh - gpu_wh - chg_wh)
    total_w = total_wh * 3600.0 / dt
    loss_w = (dc_wh / e - dc_wh) * 3600.0 / dt + cpu_w * (1 / VRM_EFF - 1)

    with lock:
        split_add(p["t"], now, total_wh, cpu_wh, gpu_wh, other_wh, chg_wh, total_w)
        total_wh_run += total_wh
        live.update(total_w=total_w, cpu_w=cpu_w, gpu_w=gpu_avg, other_w=other_wh * 3600.0 / dt,
                    charge_w=chg_wh * 3600.0 / dt, loss_w=loss_w, mode="plugged", cpu_source=source)
        recent.append((now, total_w))
        recent_raw.append((now, raw_w))
        sess["wh"] += total_wh
        sess["sec"] += dt
        sess["peak"] = max(sess["peak"], total_w)
        sess["min"] = total_w if sess["min"] is None else min(sess["min"], total_w)
        alerts = check_cycle()
        return {"t0": p["t"], "t1": now, "dt": dt,
                "total_wh": total_wh, "cpu_wh": cpu_wh, "gpu_wh": gpu_wh, "other_wh": other_wh, "chg_wh": chg_wh,
                "total_w": total_w, "cpu_w": cpu_w, "gpu_w": gpu_avg,
                "other_w": other_wh * 3600.0 / dt, "chg_w": chg_wh * 3600.0 / dt,
                "gpu_util": live["gpu_util"], "alerts": alerts}

def hours_snapshot():
    with lock:
        return {k: dict(v) for k, v in hours.items()}

def state_snapshot():
    now = time.time()
    today = dtm.date.today().strftime("%Y-%m-%d")
    month = dtm.date.today().strftime("%Y-%m")
    with lock:
        keys = sorted(hours)
        rows = [{"hour": k, **{f: hours[k][f] for f in ("wh", "cpu", "gpu", "other", "chg", "sec", "peak", "min")},
                 "avg_w": hours[k]["wh"] * 3600.0 / hours[k]["sec"] if hours[k]["sec"] else 0}
                for k in keys[-48:]]

        def agg(prefix):
            ks = [k for k in keys if k.startswith(prefix)]
            wh = sum(hours[k]["wh"] for k in ks)
            sec = sum(hours[k]["sec"] for k in ks)
            return {"wh": wh, "avg_w": wh * 3600.0 / sec if sec else 0,
                    "peak": max([hours[k]["peak"] for k in ks] or [0])}
        c = calib["cycle"]
        return {
            "now": dict(live),
            "current_hour_key": hour_key(dtm.datetime.fromtimestamp(now)),
            "today": agg(today), "month": agg(month), "total_wh": total_wh_run,
            "cycle": {"progress_wh": total_wh_run - c["base_wh"], "target_wh": target_wh(),
                      "kilos": c["kilos"], "acked": c["acked"]},
            "session": dict(sess),
            "rows": rows,
            "cfg": {"price": price(), "currency": cfg["currency"], "alert_kwh": float(cfg["alert_kwh"])},
            "learned_other_w": calib["other_w"],
            "cal_offset_w": calib["cal_offset_w"],
            "accuracy": accuracy_info(sum(hours[k]["wh"] for k in keys if k.startswith(today)),
                                      sum(hours[k]["cpu"] + hours[k]["gpu"] + hours[k]["chg"] for k in keys if k.startswith(today))),
        }

def accuracy_info(day_wh, measured_wh):
    err = calibration.error_w(calib["points"])
    n = len(calib["points"])
    if err is not None:
        level, note = "measured", f"خطأ متوقّع حوالي ±{err:.1f} واط، محسوب من {n} قراءات قابس"
    elif calib.get("calibrated_at"):
        level, note = "calibrated", "معايَر، بس الخطأ لسا مش معروف. بيلزم 3 قراءات على أحمال مختلفة"
    elif live.get("cpu_source") == "model":
        level, note = "approx", "جهازك ما فيه عدّاد طاقة للمعالج، فبيتقدّر من نسبة الاستخدام"
    else:
        level, note = "unverified", "تقدير ما انقارن بقابس. عايِر من تبويب الإعدادات لتعرف الخطأ"
    return {"level": level, "err_w": err, "points": n, "note": note, "learn_n": calib["n"],
            "measured_pct": measured_wh / day_wh * 100 if day_wh > 0 else None,
            "bright_slope": bright_slope(), "screen_learned": bool(calib.get("scr"))}

def save_all(write_csv=True):
    with lock:
        snap = json.loads(json.dumps(hours))
        state = json.loads(json.dumps(calib))
    save_json(HOURLY_JSON, snap)
    save_json(STATE_JSON, state)
    if not write_csv:
        return
    try:
        with open(HOURLY_CSV, "w", newline="", encoding="utf-8-sig") as f:
            w = csv.writer(f)
            w.writerow(HOURS_HEADER)
            w.writerows(hours_rows(snap))
    except OSError as e:
        print("csv error:", e)

HOURS_HEADER = ["الساعة", "kWh", "التكلفة", "متوسط W", "أعلى W", "أدنى W", "معالج mWh", "كرت mWh",
                "شاشة وباقي القطع mWh", "شحن البطارية mWh", "دقائق على الشاحن"]

def hours_rows(snap):
    for k in sorted(snap):
        h = snap[k]
        yield [k + ":00", round(h["wh"] / 1000, 6), round(h["wh"] / 1000 * price(), 4),
               round(h["wh"] * 3600.0 / h["sec"], 2) if h["sec"] else 0,
               round(h["peak"], 2), round(h["min"] or 0, 2),
               round(h["cpu"] * 1000, 1), round(h["gpu"] * 1000, 1),
               round(h["other"] * 1000, 1), round(h["chg"] * 1000, 1),
               round(h["sec"] / 60, 2)]

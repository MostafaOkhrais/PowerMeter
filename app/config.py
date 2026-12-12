import json
import os

APP_DIR = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(APP_DIR)
WEB_DIR = os.path.join(APP_DIR, "web")
DATA_DIR = os.environ.get("METER_DATA") or os.path.join(ROOT, "data")
os.makedirs(DATA_DIR, exist_ok=True)

HOURLY_JSON = os.path.join(DATA_DIR, "hourly.json")
HOURLY_CSV = os.path.join(DATA_DIR, "hourly.csv")
STATE_JSON = os.path.join(DATA_DIR, "state.json")
DB_PATH = os.path.join(DATA_DIR, "meter.db")
LOG_PATH = os.path.join(DATA_DIR, "meter.log")
CFG_PATH = os.path.join(ROOT, "config.json")

DEFAULT_CFG = {
    "price_per_kwh": 0.6,
    "currency": "₪",
    "alert_kwh": 1.0,
    "daily_budget": 0,
    "monthly_budget": 0,
    "high_watts": 0,
    "saver_mode": 0,
    "quiet_from": 23,
    "quiet_to": 7,
    "other_watts": 14,
    "charger_efficiency": 0.90,
    "charger_watts": 150,
    "cpu_idle_watts": 4,
    "cpu_max_watts": 45,
    "tiers": [],
    "telegram": {"token": "", "chat_id": "", "daily_at": "22:00"},
    "port": 8765,
}

EDITABLE = {"price_per_kwh": (0.0001, 1000), "alert_kwh": (0.01, 1000), "daily_budget": (0, 1e6),
            "monthly_budget": (0, 1e7), "high_watts": (0, 2000),
            "saver_mode": (0, 1), "quiet_from": (0, 23), "quiet_to": (0, 23)}

def load_json(path, default):
    try:
        with open(path, "r", encoding="utf-8-sig") as f:
            return json.load(f)
    except FileNotFoundError:
        return default
    except ValueError:
        os.replace(path, path + ".bad")
        return default

def save_json(path, obj):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(obj, f, ensure_ascii=False, indent=1)
    os.replace(tmp, path)

cfg = {**DEFAULT_CFG, **load_json(CFG_PATH, {})}
cfg["telegram"] = {**DEFAULT_CFG["telegram"], **(cfg.get("telegram") or {})}
if not os.path.exists(CFG_PATH):
    save_json(CFG_PATH, cfg)

PORT = int(os.environ.get("METER_PORT") or cfg["port"])

def price():
    return float(cfg["price_per_kwh"])

def eff():
    return float(cfg["charger_efficiency"])

def target_wh():
    return float(cfg["alert_kwh"]) * 1000.0

def update_settings(changes):
    clean = {}
    for key, value in (changes or {}).items():
        if key == "currency":
            text = str(value).strip()[:8]
            if not text:
                return False, "اكتب اسم العملة"
            clean[key] = text
        elif key in EDITABLE:
            try:
                v = float(str(value).replace(",", "."))
            except ValueError:
                return False, "القيمة لازم تكون رقم"
            lo, hi = EDITABLE[key]
            if not lo <= v <= hi:
                return False, f"القيمة خارج المسموح ({lo:g} – {hi:g})"
            clean[key] = v
    if not clean:
        return False, "ما في شي يتغيّر"
    cfg.update(clean)
    saved = {**load_json(CFG_PATH, {}), **clean}
    save_json(CFG_PATH, saved)
    return True, "انحفظت الإعدادات ✓"

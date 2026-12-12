from collections import deque

WINDOW = 300
MIN_COVER = 240
HOG_W = 3.0
COOLDOWN = 3600
MAX_PER_HOUR = 2
IGNORE = {"system", "system idle process", "registry", "dwm", "svchost", "audiodg", "msmpeng", "pythonw", "python", "powershell"}

class Saver:
    def __init__(self):
        self.samples = deque()
        self.sent = {}
        self.log = deque()

    def observe(self, t, dt, apps, fg):
        self.samples.append((t, dt, apps, fg))
        while self.samples and self.samples[0][0] < t - WINDOW:
            self.samples.popleft()

    def hogs(self):
        secs = sum(s[1] for s in self.samples)
        if secs < MIN_COVER:
            return []
        used = {s[3] for s in self.samples}
        wh = {}
        for _t, _dt, apps, _fg in self.samples:
            for name, v in apps.items():
                wh[name] = wh.get(name, 0.0) + v
        out = [(n, v * 3600.0 / secs) for n, v in wh.items() if n not in used and n.lower() not in IGNORE]
        return sorted([h for h in out if h[1] >= HOG_W], key=lambda h: -h[1])[:3]

    def tips(self, brightness=None, watts_per_percent=0.0):
        out = [{"key": "app:" + n, "text": f"«{n}» بيسحب حوالي {w:.0f} واط بالخلفية. إذا مش لازمك سكّره"} for n, w in self.hogs()]
        if brightness is not None and brightness > 70 and watts_per_percent > 0:
            gain = (brightness - 50) * watts_per_percent
            if gain >= 1:
                out.append({"key": "bright", "text": f"نزّل سطوع الشاشة لـ50% وبتوفّر تقريباً {gain:.1f} واط"})
        return out

    def due(self, now, hour, tips, quiet_from, quiet_to):
        if in_quiet(hour, quiet_from, quiet_to):
            return None
        while self.log and self.log[0] < now - 3600:
            self.log.popleft()
        if len(self.log) >= MAX_PER_HOUR:
            return None
        for tip in tips:
            if now - self.sent.get(tip["key"], -COOLDOWN) >= COOLDOWN:
                self.sent[tip["key"]] = now
                self.log.append(now)
                return tip
        return None

def in_quiet(hour, start, end):
    if start == end:
        return False
    return start <= hour < end if start < end else hour >= start or hour < end

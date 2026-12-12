MIN_SPREAD_W = 10.0
B_RANGE = (0.6, 1.6)
MAX_POINTS = 12
STATES = ("idle", "video", "load", "charge", "other")

def fit(points):
    if not points:
        return 0.0, 1.0
    n = len(points)
    xs = [p[0] for p in points]
    mx = sum(xs) / n
    my = sum(p[1] for p in points) / n
    b = 1.0
    if max(xs) - min(xs) >= MIN_SPREAD_W:
        var = sum((x - mx) ** 2 for x in xs)
        b = sum((p[0] - mx) * (p[1] - my) for p in points) / var
        b = min(B_RANGE[1], max(B_RANGE[0], b))
    return my - b * mx, b

def apply(points, watts):
    a, b = fit(points)
    return max(0.0, a + b * watts)

def error_w(points):
    if len(points) < 3:
        return None
    errs = [abs(apply(points[:i] + points[i + 1:], p[0]) - p[1]) for i, p in enumerate(points)]
    return sum(errs) / len(errs)

def add(points, model_w, meter_w, state=None):
    if state and state != "other":
        kept = [p for p in points if p[2:] != [state]]
    else:
        kept = [p for p in points if abs(p[0] - model_w) >= 3.0]
    return (kept + [[model_w, meter_w] + ([state] if state else [])])[-MAX_POINTS:]

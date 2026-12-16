namespace PowerMeter.Core.Measurement;

public sealed record CalibrationPoint(double ModelW, double MeterW, string? State = null);

/// <summary>
/// Straight-line correction fitted to readings taken from a plug-in power meter.
/// With a narrow spread of loads only the offset is fitted, so two similar readings cannot bend the line.
/// </summary>
public static class Calibration
{
    public const double MinSpreadW = 10.0;
    public const double MinSlope = 0.6;
    public const double MaxSlope = 1.6;
    public const int MaxPoints = 12;

    public static (double Offset, double Slope) Fit(IReadOnlyList<CalibrationPoint> points)
    {
        if (points.Count == 0) return (0.0, 1.0);
        double mx = points.Average(p => p.ModelW), my = points.Average(p => p.MeterW);
        double slope = 1.0;
        if (points.Max(p => p.ModelW) - points.Min(p => p.ModelW) >= MinSpreadW)
        {
            double variance = points.Sum(p => (p.ModelW - mx) * (p.ModelW - mx));
            double covariance = points.Sum(p => (p.ModelW - mx) * (p.MeterW - my));
            slope = Math.Clamp(covariance / variance, MinSlope, MaxSlope);
        }
        return (my - slope * mx, slope);
    }

    public static double Apply(IReadOnlyList<CalibrationPoint> points, double modelW)
    {
        var (offset, slope) = Fit(points);
        return Math.Max(0.0, offset + slope * modelW);
    }

    /// <summary>Leave-one-out mean absolute error in watts, or null when there are too few points to judge.</summary>
    public static double? ErrorWatts(IReadOnlyList<CalibrationPoint> points)
    {
        if (points.Count < 3) return null;
        double total = 0;
        for (int i = 0; i < points.Count; i++)
        {
            var rest = points.Where((_, j) => j != i).ToList();
            total += Math.Abs(Apply(rest, points[i].ModelW) - points[i].MeterW);
        }
        return total / points.Count;
    }

    public static IReadOnlyList<CalibrationPoint> Add(IReadOnlyList<CalibrationPoint> points, CalibrationPoint point)
    {
        var kept = !string.IsNullOrEmpty(point.State) && point.State != "other"
            ? points.Where(p => p.State != point.State)
            : points.Where(p => Math.Abs(p.ModelW - point.ModelW) >= 3.0);
        return kept.Append(point).TakeLast(MaxPoints).ToList();
    }
}

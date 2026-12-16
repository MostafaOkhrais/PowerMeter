namespace PowerMeter.Core.Measurement;

/// <summary>Shares the energy that varies with load among the programs that caused it.</summary>
public static class Attribution
{
    /// <param name="cpuDynamicWh">CPU energy above its idle level during the interval.</param>
    /// <param name="cpuTime">CPU time each program used during the interval (any consistent unit).</param>
    /// <param name="gpuWh">GPU energy above idle during the interval.</param>
    /// <param name="gpuShare">GPU utilisation each program used during the interval.</param>
    public static Dictionary<string, double> Split(double cpuDynamicWh, IReadOnlyDictionary<string, double> cpuTime,
                                                   double gpuWh, IReadOnlyDictionary<string, double> gpuShare)
    {
        var result = new Dictionary<string, double>();
        Add(result, cpuDynamicWh, cpuTime);
        Add(result, gpuWh, gpuShare);
        return result;
    }

    private static void Add(Dictionary<string, double> into, double wh, IReadOnlyDictionary<string, double> weights)
    {
        double total = weights.Values.Where(v => v > 0).Sum();
        if (wh <= 0 || total <= 0) return;
        foreach (var (name, w) in weights)
            if (w > 0) into[name] = into.GetValueOrDefault(name) + wh * w / total;
    }
}

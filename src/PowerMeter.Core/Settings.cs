namespace PowerMeter.Core;

public sealed record Settings
{
    public double PricePerKwh { get; init; } = 0.6;
    public string Currency { get; init; } = "₪";
    public double DailyBudget { get; init; }
    public double MonthlyBudget { get; init; }
    public double HighWatts { get; init; }
    public int QuietFromHour { get; init; } = 23;
    public int QuietToHour { get; init; } = 7;
    public bool Notifications { get; init; } = true;
    public bool Widget { get; init; }
    public bool Autostart { get; init; }
    public string Theme { get; init; } = "auto";

    public double Cost(double wh) => wh / 1000.0 * PricePerKwh;

    public Settings Validated() => this with
    {
        PricePerKwh = Math.Clamp(PricePerKwh, 0.0001, 1000),
        DailyBudget = Math.Clamp(DailyBudget, 0, 1e6),
        MonthlyBudget = Math.Clamp(MonthlyBudget, 0, 1e7),
        HighWatts = Math.Clamp(HighWatts, 0, 2000),
        QuietFromHour = Math.Clamp(QuietFromHour, 0, 23),
        QuietToHour = Math.Clamp(QuietToHour, 0, 23),
        Currency = string.IsNullOrWhiteSpace(Currency) ? "₪" : Currency.Trim()[..Math.Min(4, Currency.Trim().Length)],
        Theme = Theme is "light" or "dark" ? Theme : "auto",
    };
}

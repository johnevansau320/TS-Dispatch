namespace Dispatch.Core.Brain;

/// <summary>Running cost of today's model calls in USD. Resets at local midnight. Thread-safe.</summary>
public sealed class CostMeter
{
    // USD per million tokens (input, output).
    static readonly Dictionary<string, (decimal In, decimal Out)> Prices = new()
    {
        ["claude-haiku-5-5"] = (0.10m, 0.50m),
        ["claude-opus-5-5"] = (4m, 20m),
    };

    readonly object _gate = new();
    readonly Func<DateTime> _now;
    DateTime _day;
    decimal _usd;

    public CostMeter(Func<DateTime>? now = null)
    {
        _now = now ?? (() => DateTime.Now);
        _day = _now().Date;
    }

    public void Add(ModelReply r)
    {
        var (pin, pout) = Prices.TryGetValue(r.Model ?? "", out var p) ? p : Prices["claude-haiku-5-5"];
        var cost = (r.InputTokens * pin + r.OutputTokens * pout) / 1_000_000m;
        lock (_gate)
        {
            Roll();
            _usd += cost;
        }
    }

    public decimal TodayUsd
    {
        get { lock (_gate) { Roll(); return _usd; } }
    }

    void Roll()
    {
        var d = _now().Date;
        if (d != _day) { _day = d; _usd = 0m; }
    }
}

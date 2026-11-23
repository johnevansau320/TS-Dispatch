using Dispatch.Core.Events;

namespace Dispatch.Core.Calls;

/// <summary>Pending calls: highest priority first, oldest first within a priority, one per kind, expiring.</summary>
public sealed class CallQueue
{
    readonly List<DispatchEvent> _items = new();

    public int Count => _items.Count;

    public void Add(DispatchEvent e)
    {
        _items.RemoveAll(x => x.Kind == e.Kind);
        _items.Add(e);
    }

    /// <summary>Time between <paramref name="from"/> and <paramref name="to"/> (a pause) does not count toward expiry:
    /// each call's age is moved forward by the part of that span it spent queued.</summary>
    public void Hold(DateTime from, DateTime to)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            var x = _items[i];
            var start = x.RealTime > from ? x.RealTime : from;
            if (to > start) _items[i] = x with { RealTime = x.RealTime + (to - start) };
        }
    }

    public void Clear() => _items.Clear();

    public DispatchEvent? Next(DateTime now)
    {
        _items.RemoveAll(x => now - x.RealTime > CallPolicy.Expiry(x.Kind));
        if (_items.Count == 0) return null;
        var best = _items
            .OrderByDescending(x => CallPolicy.Priority(x.Kind))
            .ThenBy(x => x.RealTime)
            .First();
        _items.Remove(best);
        return best;
    }
}

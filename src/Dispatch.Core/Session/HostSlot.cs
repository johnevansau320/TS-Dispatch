namespace Dispatch.Core.Session;

/// <summary>
/// The window's running session graph and the ones still shutting down, with one settings apply at a time.
/// Used from the UI thread only (not thread-safe).
/// </summary>
public sealed class HostSlot<T> where T : class
{
    readonly List<T> _retiring = new();

    public T? Current { get; private set; }

    /// <summary>A settings apply is between <see cref="TryBeginApply"/> and <see cref="EndApply"/>.</summary>
    public bool Applying { get; private set; }

    /// <summary>Hosts taken out of service whose shutdown has not finished yet.</summary>
    public IReadOnlyList<T> Retiring => _retiring;

    /// <summary>False while another apply is in progress (the caller must then do nothing).</summary>
    public bool TryBeginApply()
    {
        if (Applying) return false;
        Applying = true;
        return true;
    }

    public void EndApply() => Applying = false;

    /// <summary>Takes the current host out of service, remembering it until <see cref="Retired"/>.</summary>
    public T? Retire()
    {
        var c = Current;
        Current = null;
        if (c != null) _retiring.Add(c);
        return c;
    }

    public void Retired(T host) => _retiring.Remove(host);

    public void Start(T host)
    {
        if (Current != null) throw new InvalidOperationException("A host is already running.");
        Current = host;
    }

    /// <summary>For closing: every host still alive (retiring ones first, then the current one); clears the slot.</summary>
    public IReadOnlyList<T> TakeAll()
    {
        var all = new List<T>(_retiring);
        if (Current != null) all.Add(Current);
        _retiring.Clear();
        Current = null;
        return all;
    }
}

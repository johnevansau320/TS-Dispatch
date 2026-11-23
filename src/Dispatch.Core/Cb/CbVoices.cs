namespace Dispatch.Core.Cb;

/// <summary>Gives each CB handle its own voice for the app session: Voicebox voices other than the dispatchers',
/// topped up with Windows voices when fewer than three are left. "" is the Windows default voice.</summary>
public sealed class CbVoices
{
    public const string VoiceboxPrefix = "Voicebox: ";
    const int Wanted = 3;

    readonly object _gate = new();
    readonly Dictionary<string, string> _byHandle = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _uses = new();

    public IReadOnlyList<string> Pool { get; }

    public CbVoices(IReadOnlyList<string> allVoices, IEnumerable<string> dispatcherVoices, string defaultVoice = "")
    {
        // A dispatcher on "" speaks with the Windows default voice, so that voice is taken too.
        var taken = new HashSet<string>(dispatcherVoices.Select(v => string.IsNullOrEmpty(v) ? defaultVoice : v)
            .Where(v => !string.IsNullOrEmpty(v)), StringComparer.OrdinalIgnoreCase);
        var pool = allVoices.Where(v => v.StartsWith(VoiceboxPrefix, StringComparison.Ordinal) && !taken.Contains(v)).ToList();
        foreach (var v in allVoices)
        {
            if (pool.Count >= Wanted) break;
            if (!v.StartsWith(VoiceboxPrefix, StringComparison.Ordinal) && !taken.Contains(v) && !pool.Contains(v)) pool.Add(v);
        }
        Pool = pool;
        foreach (var v in pool) _uses[v] = 0;
    }

    public string For(string handle)
    {
        lock (_gate)
        {
            if (_byHandle.TryGetValue(handle, out var v)) return v;
            if (Pool.Count == 0) return "";
            v = Pool.OrderBy(p => _uses[p]).First();   // stable: ties keep pool order
            _uses[v]++;
            return _byHandle[handle] = v;
        }
    }
}

using System.Text.Json;

namespace Dispatch.Core.Cb;

/// <summary>Bursts the model wrote, kept on disk (one JSON line each, a file per game) and replayed when the model cannot be used.
/// Falls back to <see cref="CbStarter"/> for a game with nothing saved. Never throws on I/O problems. Thread-safe.</summary>
public sealed class CbLibrary
{
    public const int Cap = 2000;
    public const int NoRepeat = 50;

    readonly string _dir;
    readonly Random _rng;
    readonly object _gate = new();
    readonly Dictionary<string, List<CbBurst>> _byGame = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _onDisk = new(StringComparer.OrdinalIgnoreCase);
    readonly Queue<string> _recent = new();
    readonly HashSet<string> _recentSet = new();

    readonly int _cap;

    /// <param name="cap">Bursts kept per game (<see cref="Cap"/>; smaller in tests).</param>
    public CbLibrary(string dir, Random rng, int cap = Cap) { _dir = dir; _rng = rng; _cap = Math.Max(1, cap); }

    string FileFor(string game) => Path.Combine(_dir, game.ToLowerInvariant() + ".jsonl");

    List<CbBurst> Load(string game)
    {
        if (_byGame.TryGetValue(game, out var list)) return list;
        list = new List<CbBurst>();
        int lines = 0;
        try
        {
            var f = FileFor(game);
            if (File.Exists(f))
                foreach (var s in File.ReadLines(f))
                {
                    if (string.IsNullOrWhiteSpace(s)) continue;
                    lines++;
                    try
                    {
                        var b = JsonSerializer.Deserialize<CbBurst>(s);
                        if (b?.Tags != null && b.Lines is { Count: > 0 } && b.Lines.All(l => l != null && l.Handle?.Length > 0 && l.Text?.Length > 0))
                            list.Add(b);
                    }
                    catch (JsonException) { }
                }
        }
        catch (Exception) { }
        if (list.Count > _cap) list.RemoveRange(0, list.Count - _cap);
        _onDisk[game] = lines;
        return _byGame[game] = list;
    }

    public int Count(string game) { lock (_gate) return Load(game).Count; }

    public void Save(CbBurst b)
    {
        if (b.CallsDriver || b.AnswersDriver || b.Lines.Count == 0) return;
        lock (_gate)
        {
            var game = b.Tags.Game;
            var list = Load(game);
            list.Add(b);
            if (list.Count > _cap) list.RemoveRange(0, list.Count - _cap);
            try
            {
                Directory.CreateDirectory(_dir);
                if (_onDisk[game] + 1 > _cap + _cap / 10)
                {
                    File.WriteAllLines(FileFor(game), list.Select(x => JsonSerializer.Serialize(x)));
                    _onDisk[game] = list.Count;
                }
                else
                {
                    File.AppendAllText(FileFor(game), JsonSerializer.Serialize(b) + Environment.NewLine);
                    _onDisk[game]++;
                }
            }
            catch (Exception) { }
        }
    }

    static string Key(CbBurst b) => string.Join("\n", b.Lines.Select(l => l.Handle + ": " + l.Text));

    /// <summary>A burst for <paramref name="want"/>'s game: matching time of day and rain first, then time of day, then any;
    /// none of the last <see cref="NoRepeat"/> picked unless nothing else is left.</summary>
    public CbBurst? Pick(CbTags want)
    {
        lock (_gate)
        {
            var saved = Load(want.Game);
            var fresh = saved.Where(b => !_recentSet.Contains(Key(b))).ToList();
            if (fresh.Count == 0) fresh = CbStarter.For(want.Game).Where(b => !_recentSet.Contains(Key(b))).ToList();
            if (fresh.Count == 0) fresh = saved.Count > 0 ? saved.ToList() : CbStarter.For(want.Game).ToList();
            if (fresh.Count == 0) return null;
            var tier = fresh.Where(b => b.Tags.TimeBand == want.TimeBand && b.Tags.Rain == want.Rain).ToList();
            if (tier.Count == 0) tier = fresh.Where(b => b.Tags.TimeBand == want.TimeBand).ToList();
            if (tier.Count == 0) tier = fresh;
            var pick = tier[_rng.Next(tier.Count)];
            var k = Key(pick);
            if (_recentSet.Add(k))
            {
                _recent.Enqueue(k);
                while (_recent.Count > NoRepeat) _recentSet.Remove(_recent.Dequeue());
            }
            return pick;
        }
    }
}

using System.Text.Json;

namespace Dispatch.Core.Memory;

public sealed record RadioLine(DateTime Time, string Speaker /* "dispatch" | "driver" | "chatter" | "cb" (Text "handle: line") | "cb-driver" */, string Text, string? JobKey);

/// <summary>Append-only radio log, one JSON line per entry. Thread-safe.</summary>
public sealed class RadioLog
{
    private const int MaxLines = 2000;
    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<RadioLine> _lines = new();

    public RadioLog(string path)
    {
        _path = path;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        Load();
    }

    private void Load()
    {
        if (!File.Exists(_path)) return;
        string[] raw;
        try { raw = File.ReadAllLines(_path); }
        catch (Exception) { return; }

        foreach (var s in raw)
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            try
            {
                var l = JsonSerializer.Deserialize<RadioLine>(s);
                if (l is { Speaker: not null, Text: not null }) _lines.Add(l);
            }
            catch (JsonException) { }
        }

        if (raw.Length > MaxLines || _lines.Count != raw.Length)
        {
            if (_lines.Count > MaxLines) _lines.RemoveRange(0, _lines.Count - MaxLines);
            try
            {
                var tmp = _path + ".tmp";
                File.WriteAllLines(tmp, _lines.Select(l => JsonSerializer.Serialize(l)));
                File.Move(tmp, _path, true);
            }
            catch (Exception) { }
        }
    }

    public void Add(RadioLine l)
    {
        lock (_gate)
        {
            _lines.Add(l);
            try { File.AppendAllText(_path, JsonSerializer.Serialize(l) + "\n"); }
            catch (Exception) { /* keep in memory */ }
        }
    }

    public IReadOnlyList<RadioLine> Recent(int n) => Recent(n, null);

    /// <summary>The last <paramref name="n"/> lines that pass <paramref name="where"/> (all lines when null).</summary>
    public IReadOnlyList<RadioLine> Recent(int n, Func<RadioLine, bool>? where)
    {
        lock (_gate)
        {
            if (n <= 0) return Array.Empty<RadioLine>();
            var src = where == null ? _lines : _lines.Where(where).ToList();
            return src.Skip(Math.Max(0, src.Count - n)).ToList();
        }
    }

    /// <summary>CB radio lines are not part of the dispatcher's conversation.</summary>
    public static bool IsCb(RadioLine l) => l.Speaker is "cb" or "cb-driver";

    public IReadOnlyList<RadioLine> All
    {
        get { lock (_gate) return _lines.ToList(); }
    }
}

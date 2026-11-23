using System.Text.Json;

namespace Dispatch.Core.Memory;

public sealed record JobSummary(DateTime Finished, string Game, string Text);

/// <summary>Last 50 finished jobs, stored as jobs.json. Thread-safe.</summary>
public sealed class JobHistory
{
    private const int Max = 50;
    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<JobSummary> _items = new();

    public JobHistory(string path)
    {
        _path = path;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        try
        {
            if (File.Exists(_path))
            {
                var list = JsonSerializer.Deserialize<List<JobSummary>>(File.ReadAllText(_path));
                if (list != null)
                {
                    _items.AddRange(list.Where(j => j is { Game: not null, Text: not null }));
                    if (_items.Count > Max) _items.RemoveRange(0, _items.Count - Max);
                }
            }
        }
        catch (Exception) { _items.Clear(); }
    }

    public void Add(JobSummary s)
    {
        lock (_gate)
        {
            _items.Add(s);
            if (_items.Count > Max) _items.RemoveRange(0, _items.Count - Max);
            try
            {
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_items));
                File.Move(tmp, _path, true);
            }
            catch (Exception) { /* keep in memory */ }
        }
    }

    public IReadOnlyList<JobSummary> Recent(int n)
    {
        lock (_gate)
        {
            if (n <= 0) return Array.Empty<JobSummary>();
            return _items.Skip(Math.Max(0, _items.Count - n)).ToList();
        }
    }
}

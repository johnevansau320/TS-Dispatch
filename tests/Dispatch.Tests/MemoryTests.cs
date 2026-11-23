using Dispatch.Core.Memory;

namespace Dispatch.Tests;

public class MemoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dispatch-mem-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static RadioLine Line(int i, string speaker = "dispatch", string? job = null) =>
        new(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i), speaker, "line " + i, job);

    [Fact]
    public void RadioLog_PersistsAcrossInstances()
    {
        var path = Path.Combine(_dir, "sub", "radio.jsonl");
        var a = new RadioLog(path);
        a.Add(Line(1, "driver", "job1"));
        a.Add(Line(2));
        var b = new RadioLog(path);
        Assert.Equal(2, b.All.Count);
        Assert.Equal(Line(1, "driver", "job1"), b.All[0]);
        Assert.Equal("line 2", b.All[1].Text);
        Assert.Null(b.All[1].JobKey);
    }

    [Fact]
    public void RadioLog_SkipsCorruptLine()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "radio.jsonl");
        var good = System.Text.Json.JsonSerializer.Serialize(Line(1));
        File.WriteAllText(path, good + "\n{not json\n\n" + good + "\n");
        var log = new RadioLog(path);
        Assert.Equal(2, log.All.Count);
    }

    [Fact]
    public void RadioLog_RecentReturnsNewestLast()
    {
        var log = new RadioLog(Path.Combine(_dir, "radio.jsonl"));
        for (int i = 0; i < 5; i++) log.Add(Line(i));
        var r = log.Recent(3);
        Assert.Equal(new[] { "line 2", "line 3", "line 4" }, r.Select(x => x.Text));
        Assert.Equal(5, log.Recent(100).Count);
        Assert.Empty(log.Recent(0));
    }

    [Fact]
    public void RadioLog_TrimsToLast2000OnStart()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "radio.jsonl");
        File.WriteAllLines(path, Enumerable.Range(0, 2005)
            .Select(i => System.Text.Json.JsonSerializer.Serialize(Line(i))));
        var log = new RadioLog(path);
        Assert.Equal(2000, log.All.Count);
        Assert.Equal("line 5", log.All[0].Text);
        Assert.Equal(2000, File.ReadAllLines(path).Length);
    }

    [Fact]
    public void JobHistory_KeepsLast50()
    {
        var path = Path.Combine(_dir, "jobs.json");
        var h = new JobHistory(path);
        for (int i = 0; i < 60; i++) h.Add(new JobSummary(DateTime.UtcNow, "ats", "job " + i));
        var all = h.Recent(1000);
        Assert.Equal(50, all.Count);
        Assert.Equal("job 10", all[0].Text);
        Assert.Equal("job 59", all[^1].Text);
        var again = new JobHistory(path);
        Assert.Equal(50, again.Recent(1000).Count);
        Assert.Equal("job 59", again.Recent(1)[0].Text);
    }

    [Fact]
    public void JobHistory_CorruptFileLoadsEmpty()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "jobs.json");
        File.WriteAllText(path, "{{garbage");
        var h = new JobHistory(path);
        Assert.Empty(h.Recent(10));
        h.Add(new JobSummary(DateTime.UtcNow, "ets2", "x"));
        Assert.Single(new JobHistory(path).Recent(10));
    }
}

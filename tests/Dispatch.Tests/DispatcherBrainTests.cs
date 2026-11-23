using Dispatch.Core.Brain;
using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;

namespace Dispatch.Tests;

public class DispatcherBrainTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "dispatch-brain-" + Guid.NewGuid().ToString("N"));
    readonly RadioLog _log;
    readonly JobHistory _jobs;
    static Persona Ats => Persona.For(new AppSettings(), "ATS");

    public DispatcherBrainTests()
    {
        Directory.CreateDirectory(_dir);
        _log = new RadioLog(Path.Combine(_dir, "radio.jsonl"));
        _jobs = new JobHistory(Path.Combine(_dir, "jobs.json"));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    DispatcherBrain Brain(IChatModel? m, TimeSpan? timeout = null) =>
        new(m, _log, _jobs, new CostMeter(), timeout ?? TimeSpan.FromSeconds(6), new Random(1));

    static DispatchEvent Ev(EventKind k = EventKind.CheckIn, TelemetrySnapshot? s = null) =>
        new(k, DateTime.UtcNow, s ?? TelemetrySnapshot.Offline, new Dictionary<string, string>());

    static TelemetrySnapshot WithJob() => TelemetrySnapshot.Offline with
    {
        Game = "ATS",
        Job = new JobFacts("Lumber", 12000, 1, 5000, "Reno", "A", "Boise", "B", -1f, 500, false)
    };

    [Fact]
    public async Task Event_UsesModelReply_AndLogs()
    {
        var fake = new FakeChatModel { Reply = "Mark, dispatch. All good." };
        var b = Brain(fake);
        var line = await b.LineForEventAsync(Ev(), Ats, "Mark", "mi");
        Assert.Equal("Mark, dispatch. All good.", line);
        Assert.Equal(1, fake.Calls);
        Assert.Null(b.Problem);
        var last = _log.Recent(1)[0];
        Assert.Equal("dispatch", last.Speaker);
        Assert.Equal(line, last.Text);
        Assert.NotEmpty(fake.Requests[0].System);
    }

    [Fact]
    public async Task Chatter_LoggedAsChatter_AndJobKeyFromSnapshot()
    {
        var b = Brain(new FakeChatModel());
        await b.LineForEventAsync(Ev(EventKind.Chatter), Ats, "Mark", "mi");
        Assert.Equal("chatter", _log.Recent(1)[0].Speaker);
        await b.LineForEventAsync(Ev(EventKind.CheckIn, WithJob()), Ats, "Mark", "mi");
        Assert.Equal("Reno|Boise|Lumber", _log.Recent(1)[0].JobKey);
    }

    [Fact]
    public async Task ModelFails_UsesFallbackOnce()
    {
        var fake = new FakeChatModel { Throw = new InvalidOperationException("boom") };
        var b = Brain(fake);
        for (int i = 0; i < 3; i++)
            Assert.False(string.IsNullOrWhiteSpace(await b.LineForEventAsync(Ev(), Ats, "Mark", "mi")));
        Assert.Equal(3, fake.Calls);
        Assert.Equal("AI not answering, using built-in lines", b.Problem);

        fake.Throw = null;
        await b.LineForEventAsync(Ev(), Ats, "Mark", "mi");
        Assert.Null(b.Problem);
    }

    [Fact]
    public async Task ModelSlow_TimesOutAt6s()
    {
        var fake = new FakeChatModel { Delay = TimeSpan.FromSeconds(10), IgnoreCancellation = true };
        var b = Brain(fake, TimeSpan.FromMilliseconds(200));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var line = await b.LineForEventAsync(Ev(), Ats, "Mark", "mi");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1));
        Assert.False(string.IsNullOrWhiteSpace(line));
        Assert.NotNull(b.Problem);
    }

    [Fact]
    public async Task Request_IncludesLast20LinesAndFacts()
    {
        for (int i = 0; i < 25; i++)
            _log.Add(new RadioLine(DateTime.UtcNow, i % 2 == 0 ? "dispatch" : "driver", "line" + i + ";", null));
        _jobs.Add(new JobSummary(DateTime.UtcNow, "ATS", "Hauled steel to Reno."));
        var fake = new FakeChatModel();
        await Brain(fake).LineForEventAsync(Ev(EventKind.CheckIn, WithJob()), Ats, "Mark", "mi");

        var turns = fake.Requests[0].Turns;
        Assert.Equal("user", turns[0].Role);
        Assert.Equal("user", turns[^1].Role);
        for (int i = 1; i < turns.Count; i++) Assert.NotEqual(turns[i - 1].Role, turns[i].Role);
        var all = string.Join("\n", turns.Select(t => t.Text));
        Assert.Contains("line24;", all);
        Assert.Contains("line5;", all);
        Assert.DoesNotContain("line4;", all);
        Assert.Contains("FACTS", turns[^1].Text);
        Assert.Contains("Lumber", turns[^1].Text);
        Assert.Contains("Earlier jobs:\n- Hauled steel to Reno.", turns[^1].Text);
    }

    [Fact]
    public async Task History_StartingWithAssistant_DropsLeadingAssistantTurns()
    {
        _log.Add(new RadioLine(DateTime.UtcNow, "dispatch", "first", null));
        _log.Add(new RadioLine(DateTime.UtcNow, "driver", "second", null));
        var fake = new FakeChatModel();
        await Brain(fake).LineForEventAsync(Ev(), Ats, "Mark", "mi");
        var turns = fake.Requests[0].Turns;
        Assert.Equal("user", turns[0].Role);
        Assert.DoesNotContain("first", string.Join("\n", turns.Select(t => t.Text)));
        Assert.Contains("second", turns[0].Text);
    }

    [Fact]
    public async Task Reply_LogsDriverBeforeModel_AndReplyAfter()
    {
        var fake = new FakeChatModel { Reply = "Mark, dispatch. About two hours." };
        var b = Brain(fake);
        var r = await b.ReplyToDriverAsync("how far to go", WithJob(), Ats, "Mark", "mi");
        Assert.Equal("Mark, dispatch. About two hours.", r);
        var lines = _log.Recent(2);
        Assert.Equal("driver", lines[0].Speaker);
        Assert.Equal("how far to go", lines[0].Text);
        Assert.Equal("dispatch", lines[1].Speaker);
        var all = string.Join("\n", fake.Requests[0].Turns.Select(t => t.Text));
        Assert.Equal(1, all.Split("how far to go").Length - 1);
    }

    [Fact]
    public async Task Reply_Fallback_IsNeutralAcknowledgement()
    {
        for (int seed = 0; seed < 10; seed++)
        {
            var b = new DispatcherBrain(new FakeChatModel { Throw = new Exception("x") }, _log, _jobs, new CostMeter(),
                TimeSpan.FromSeconds(6), new Random(seed));
            var r = await b.ReplyToDriverAsync("hello", TelemetrySnapshot.Offline, Ats, "Mark", "mi");
            Assert.StartsWith("Copy", r);
            Assert.Contains("Mark", r);
            Assert.DoesNotContain("say again", r, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("broke up", r);
            Assert.NotNull(b.Problem);
        }
    }

    [Fact]
    public async Task Reply_BlankInput_IsIgnored()
    {
        var fake = new FakeChatModel();
        var r = await Brain(fake).ReplyToDriverAsync("   ", WithJob(), Ats, "Mark", "mi");
        Assert.Equal("", r);
        Assert.Equal(0, fake.Calls);
        Assert.Empty(_log.All);
    }

    [Fact]
    public async Task BlankHistoryLines_AreSkipped()
    {
        _log.Add(new RadioLine(DateTime.UtcNow, "driver", "hello", null));
        _log.Add(new RadioLine(DateTime.UtcNow, "dispatch", "  ", null));
        _log.Add(new RadioLine(DateTime.UtcNow, "driver", "again", null));
        var fake = new FakeChatModel();
        await Brain(fake).LineForEventAsync(Ev(), Ats, "Mark", "mi");
        var turns = fake.Requests[0].Turns;
        Assert.Single(turns);                                   // the blank assistant line no longer splits the driver's lines
        Assert.StartsWith("hello\nagain\n", turns[0].Text);
    }

    [Fact]
    public async Task EarlierJobs_OnlyFromTheSameGame()
    {
        _jobs.Add(new JobSummary(DateTime.UtcNow, "ETS2", "Hauled cheese to Calais."));
        _jobs.Add(new JobSummary(DateTime.UtcNow, "ATS", "Hauled steel to Reno."));
        var fake = new FakeChatModel();
        await Brain(fake).LineForEventAsync(Ev(EventKind.CheckIn, WithJob()), Ats, "Mark", "mi");
        var last = fake.Requests[0].Turns[^1].Text;
        Assert.Contains("Hauled steel to Reno.", last);
        Assert.DoesNotContain("Calais", last);
    }

    [Fact]
    public async Task NoModel_AlwaysFallback()
    {
        var b = Brain(null);
        var line = await b.LineForEventAsync(Ev(), Ats, "Mark", "mi");
        Assert.False(string.IsNullOrWhiteSpace(line));
        Assert.Equal("No API key: using built-in lines", b.Problem);
        var r = await b.ReplyToDriverAsync("hi", TelemetrySnapshot.Offline, Ats, "Mark", "mi");
        Assert.StartsWith("Copy", r);
        Assert.Equal("No API key: using built-in lines", b.Problem);
    }

    [Fact]
    public async Task Summarise_StoresSummary_NoRadioLine()
    {
        _log.Add(new RadioLine(DateTime.UtcNow, "dispatch", "hello", "Reno|Boise|Lumber"));
        int before = _log.All.Count;
        var fake = new FakeChatModel { Reply = "Lumber Reno to Boise, smooth." };
        await Brain(fake).SummariseJobAsync("Reno|Boise|Lumber", WithJob(), Ats, "Mark", "mi");
        var s = Assert.Single(_jobs.Recent(5));
        Assert.Equal("Lumber Reno to Boise, smooth.", s.Text);
        Assert.Equal("ATS", s.Game);
        Assert.Equal(before, _log.All.Count);
    }

    [Fact]
    public async Task Summarise_Failure_StoresNothing()
    {
        await Brain(new FakeChatModel { Throw = new Exception("x") })
            .SummariseJobAsync("k", WithJob(), Ats, "Mark", "mi");
        await Brain(null).SummariseJobAsync("k", WithJob(), Ats, "Mark", "mi");
        Assert.Empty(_jobs.Recent(5));
    }

    [Fact]
    public void CostMeter_Haiku_PricesTokens()
    {
        var c = new CostMeter();
        c.Add(new ModelReply("x", 1_000_000, 1_000_000, "claude-haiku-5-5"));
        Assert.Equal(0.60m, c.TodayUsd);
    }

    [Fact]
    public void CostMeter_Opus_AndUnknown()
    {
        var c = new CostMeter();
        c.Add(new ModelReply("x", 1_000_000, 1_000_000, "claude-opus-5-5"));
        Assert.Equal(24m, c.TodayUsd);
        var d = new CostMeter();
        d.Add(new ModelReply("x", 1_000_000, 0, "mystery"));
        Assert.Equal(0.10m, d.TodayUsd);
    }

    [Fact]
    public void CostMeter_ResetsAtLocalMidnight()
    {
        var now = new DateTime(2026, 11, 21, 23, 0, 0);
        var c = new CostMeter(() => now);
        c.Add(new ModelReply("x", 1_000_000, 0, "claude-haiku-5-5"));
        Assert.Equal(0.10m, c.TodayUsd);
        now = now.AddHours(2);
        Assert.Equal(0m, c.TodayUsd);
        c.Add(new ModelReply("x", 1_000_000, 0, "claude-haiku-5-5"));
        Assert.Equal(0.10m, c.TodayUsd);
    }
}

using Dispatch.Core.Brain;
using Dispatch.Core.Cb;
using Dispatch.Core.Settings;
using static Dispatch.Tests.CbTestData;

namespace Dispatch.Tests;

/// <summary>A Random that always rolls the lowest value (forces the 1-in-8 call-out).</summary>
sealed class LowRandom : Random
{
    public override int Next(int maxValue) => 0;
    public override int Next(int minValue, int maxValue) => minValue;
    public override double NextDouble() => 0;
}

/// <summary>A Random that never rolls the lowest value (never a call-out).</summary>
sealed class HighRandom : Random
{
    public override int Next(int maxValue) => maxValue - 1;
    public override int Next(int minValue, int maxValue) => maxValue - 1;
    public override double NextDouble() => 0.999;
}

public class CbRadioTests : IDisposable
{
    const string TwoLines = "[{\"handle\":\"Dusty\",\"text\":\"Coop is closed.\"},{\"handle\":\"Owl\",\"text\":\"Ten-four.\"}]";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "cbradio-" + Guid.NewGuid().ToString("N"));
    readonly FakeClock _clock = new();
    readonly CostMeter _cost = new();
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    CbRadio Radio(IChatModel? model, Random? rng = null, TimeSpan? timeout = null, CbLibrary? lib = null)
    {
        rng ??= new HighRandom();
        return new CbRadio(model, _cost, lib ?? new CbLibrary(_dir, new Random(1)), new CbVoices(Array.Empty<string>(), Array.Empty<string>()),
            new CbScheduler(() => ChatLevel.Normal, new Random(1)), _clock, rng, timeout);
    }

    [Fact]
    public async Task Background_ValidJson_ReturnsAndSavesBurst()
    {
        var lib = new CbLibrary(_dir, new Random(1));
        var r = Radio(new FakeChatModel { Reply = TwoLines }, lib: lib);
        var b = (await r.BackgroundAsync(Snap(), default))!;
        Assert.Equal("Coop is closed.", b.Lines[0].Text);
        Assert.Equal(1, lib.Count("ATS"));
        Assert.Null(r.Problem);
        Assert.True(_cost.TodayUsd > 0);
    }

    [Fact]
    public async Task Background_Junk_UsesLibrary_WithoutBackingOff()
    {
        var model = new FakeChatModel { Reply = "I can't do JSON today" };
        var r = Radio(model);
        Assert.Contains(await r.BackgroundAsync(Snap(), default), CbStarter.For("ATS"));
        model.Reply = TwoLines;
        var b = (await r.BackgroundAsync(Snap(), default))!;
        Assert.Equal(2, model.Calls);
        Assert.Equal("Coop is closed.", b.Lines[0].Text);
    }

    [Fact]
    public async Task Reply_IgnoresBackoff()
    {
        var model = new FakeChatModel { Throw = new HttpRequestException("blip") };
        var r = Radio(model);
        await r.BackgroundAsync(Snap(), default);                  // outage: background backs off
        model.Throw = null; model.Reply = TwoLines;
        var b = await r.ReplyAsync("anyone on?", Snap(), default);
        Assert.Equal("Coop is closed.", b.Lines[0].Text);
    }

    [Fact]
    public async Task Background_Outage_UsesLibrary_AndBacksOffFiveMinutes()
    {
        var model = new FakeChatModel { Throw = new HttpRequestException("down") };
        var r = Radio(model);
        var b = await r.BackgroundAsync(Snap(), default);
        Assert.Contains(b, CbStarter.For("ATS"));
        Assert.NotNull(r.Problem);
        _clock.Advance(TimeSpan.FromMinutes(4));
        await r.BackgroundAsync(Snap(), default);
        Assert.Equal(1, model.Calls);
        _clock.Advance(TimeSpan.FromMinutes(1.1));
        model.Throw = null; model.Reply = TwoLines;
        await r.BackgroundAsync(Snap(), default);
        Assert.Equal(2, model.Calls);
        Assert.Null(r.Problem);
    }

    [Fact]
    public async Task Background_ModelThrows_UsesLibrary()
    {
        var r = Radio(new FakeChatModel { Throw = new HttpRequestException("down") });
        Assert.Contains(await r.BackgroundAsync(Snap(game: "ETS2"), default), CbStarter.For("ETS2"));
    }

    [Fact]
    public async Task Background_Timeout_UsesLibrary()
    {
        var r = Radio(new FakeChatModel { Reply = TwoLines, Delay = TimeSpan.FromSeconds(20) }, timeout: TimeSpan.FromMilliseconds(100));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Contains(await r.BackgroundAsync(Snap(), default), CbStarter.For("ATS"));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NoModel_UsesLibrary()
    {
        var r = Radio(null);
        Assert.Contains(await r.BackgroundAsync(Snap(), default), CbStarter.For("ATS"));
    }

    [Fact]
    public async Task CallOut_MentionsTruck_AndIsNotSaved()
    {
        var model = new FakeChatModel { Reply = TwoLines };
        var lib = new CbLibrary(_dir, new Random(1));
        var r = Radio(model, new LowRandom(), lib: lib);
        var b = (await r.BackgroundAsync(Snap(make: "Volvo"), default))!;
        Assert.True(b.CallsDriver);
        Assert.Contains("Volvo", model.Requests[0].Turns[^1].Text);
        Assert.Equal(0, lib.Count("ATS"));
    }

    [Fact]
    public async Task NoCallOut_WithoutTruckMake()
    {
        var model = new FakeChatModel { Reply = TwoLines };
        var b = (await Radio(model, new LowRandom()).BackgroundAsync(Snap(make: ""), default))!;
        Assert.False(b.CallsDriver);
    }

    [Fact]
    public async Task Reply_UsesModel_AndKeepsConversationActiveTwoMinutes()
    {
        var model = new FakeChatModel { Reply = TwoLines };
        var r = Radio(model);
        var b = await r.ReplyAsync("anybody got a twenty on the scales?", Snap(), default);
        Assert.True(b.AnswersDriver);
        Assert.Equal(2, b.Lines.Count);
        Assert.Contains("anybody got a twenty on the scales?", model.Requests[0].Turns[^1].Text);
        Assert.True(r.ConversationActive);
        _clock.Advance(TimeSpan.FromMinutes(2.1));
        Assert.False(r.ConversationActive);
    }

    [Fact]
    public async Task NoCallOut_DuringConversation()
    {
        var model = new FakeChatModel { Reply = TwoLines };
        var r = Radio(model, new LowRandom());
        await r.ReplyAsync("hello", Snap(make: "Volvo"), default);
        var b = (await r.BackgroundAsync(Snap(make: "Volvo"), default))!;
        Assert.False(b.CallsDriver);
    }

    [Theory]
    [InlineData("ATS", "Trucker", "Come again, driver, you're breaking up.")]
    [InlineData("ETS2", "Lorry Driver", "Say again, driver, you're very faint.")]
    public async Task Reply_ModelFails_GivesBuiltInLine(string game, string handle, string text)
    {
        var b = await Radio(new FakeChatModel { Throw = new Exception("x") }).ReplyAsync("hello", Snap(game: game), default);
        Assert.Equal(new[] { new CbLine(handle, text) }, b.Lines);
        Assert.True(b.AnswersDriver);
    }

    [Fact]
    public async Task Reply_NoModel_GivesBuiltInLine()
    {
        var b = await Radio(null).ReplyAsync("", Snap(), default);
        Assert.Single(b.Lines);
    }

    [Fact]
    public async Task Reply_EmptyWords_AsksForHello()
    {
        var model = new FakeChatModel { Reply = TwoLines };
        await Radio(model).ReplyAsync("", Snap(), default);
        Assert.Contains("hello", model.Requests[0].Turns[^1].Text);
    }

    [Fact]
    public async Task HeardLines_AreSentAsRecent_LastTenOnly()
    {
        var model = new FakeChatModel { Reply = TwoLines };
        var r = Radio(model);
        for (int i = 0; i < 12; i++) r.Heard(new CbLine("H" + i, "line " + i));
        await r.BackgroundAsync(Snap(), default);
        var req = model.Requests[0].Turns[^1].Text;
        Assert.DoesNotContain("line 1\n", req);
        Assert.Contains("H11: line 11", req);
        Assert.Contains("H2: line 2", req);
    }

    [Fact]
    public async Task System_IsPerGame()
    {
        var model = new FakeChatModel { Reply = TwoLines };
        await Radio(model).BackgroundAsync(Snap(game: "ETS2"), default);
        Assert.Equal(CbPrompt.System("ETS2"), model.Requests[0].System);
    }
}

public class CbRadioVarietyTests : IDisposable
{
    const string TwoLines = "[{\"handle\":\"Dusty\",\"text\":\"Coop is closed.\"},{\"handle\":\"Owl\",\"text\":\"Ten-four.\"}]";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "cbvar-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    CbRadio Radio(IChatModel model) => new(model, new CostMeter(), new CbLibrary(_dir, new Random(1)),
        new CbVoices(Array.Empty<string>(), Array.Empty<string>()), new CbScheduler(() => ChatLevel.Normal, new Random(1)),
        new FakeClock(), new Random(3));

    static string Topic(string req) => req.Split('\n').First(l => l.StartsWith("SUBJECT: "));

    [Fact]
    public async Task Background_EachBurstGetsADifferentTopic()
    {
        var model = new FakeChatModel { Reply = TwoLines };
        var r = Radio(model);
        for (int i = 0; i < 6; i++) await r.BackgroundAsync(Snap(), default);
        var topics = model.Requests.Select(q => Topic(q.Turns[^1].Text)).ToList();
        Assert.Equal(topics.Count, topics.Distinct().Count());
    }

    [Fact]
    public async Task Background_HandlesHeardEarlier_AreOffLimits_EvenAfterTheyLeaveRecentLines()
    {
        var model = new FakeChatModel { Reply = TwoLines };
        var r = Radio(model);
        r.Heard(new CbLine("Gravel Gus", "Howdy."));
        for (int i = 0; i < 12; i++) r.Heard(new CbLine("H" + i, "line " + i));
        await r.BackgroundAsync(Snap(), default);
        var req = model.Requests[0].Turns[^1].Text;
        Assert.DoesNotContain("Gravel Gus: Howdy.", req);
        Assert.Contains("Gravel Gus", req);
    }
}

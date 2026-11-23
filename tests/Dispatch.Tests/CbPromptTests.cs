using Dispatch.Core.Cb;
using static Dispatch.Tests.CbTestData;

namespace Dispatch.Tests;

public class CbPromptTests
{
    [Theory]
    [InlineData(100f, "night")]
    [InlineData(400f, "morning")]
    [InlineData(800f, "day")]
    [InlineData(1200f, "evening")]
    [InlineData(-1f, "day")]
    [InlineData(1500f, "night")]
    public void TagsFor_TimeBands(float min, string band) => Assert.Equal(band, CbPrompt.TagsFor(Snap(gameMin: min)).TimeBand);

    [Fact]
    public void TagsFor_RainAndJob()
    {
        var t = CbPrompt.TagsFor(Snap(game: "ETS2", wipers: true, job: Job()));
        Assert.Equal(new CbTags("ETS2", "day", true, true), t);
        Assert.False(CbPrompt.TagsFor(Snap(job: Job(selected: true))).OnJob);   // taken, not picked up yet
    }

    [Fact]
    public void Parse_ValidJson()
    {
        var l = CbPrompt.Parse("[{\"handle\":\"Night Owl\",\"text\":\"Bear at the 214.\"},{\"handle\":\"Dusty\",\"text\":\"Ten-four.\"}]", 5)!;
        Assert.Equal(new[] { new CbLine("Night Owl", "Bear at the 214."), new CbLine("Dusty", "Ten-four.") }, l);
    }

    [Fact]
    public void Parse_JsonInsideProse()
    {
        var l = CbPrompt.Parse("Sure! [{\"handle\":\"Dusty\",\"text\":\"Hammer down.\"}] hope that helps", 5)!;
        Assert.Single(l);
    }

    [Theory]
    [InlineData("no json here")]
    [InlineData("[]")]
    [InlineData("[{\"handle\":\"\",\"text\":\"x\"}]")]
    [InlineData("[{\"handle\":\"A\"}]")]
    [InlineData("[not json]")]
    [InlineData("")]
    public void Parse_Junk_ReturnsNull(string text) => Assert.Null(CbPrompt.Parse(text, 5));

    [Fact]
    public void Parse_CapsLinesAndLength()
    {
        var one = "{\"handle\":\"A\",\"text\":\"" + new string('x', 500) + "\"}";
        var l = CbPrompt.Parse("[" + string.Join(",", Enumerable.Repeat(one, 8)) + "]", 5)!;
        Assert.Equal(5, l.Count);
        Assert.All(l, x => Assert.True(x.Text.Length <= 300));
    }

    [Fact]
    public void System_DiffersByGame()
    {
        Assert.Contains("CB", CbPrompt.System("ATS"));
        Assert.Contains("European", CbPrompt.System("ETS2"));
        Assert.NotEqual(CbPrompt.System("ATS"), CbPrompt.System("ETS2"));
    }

    [Fact]
    public void Request_TruckOnlyForCallOutOrReply()
    {
        var s = Snap(make: "Volvo");
        Assert.DoesNotContain("Volvo", CbPrompt.Request(s, Array.Empty<CbLine>(), null, false));
        Assert.Contains("Volvo", CbPrompt.Request(s, Array.Empty<CbLine>(), null, true));
        Assert.Contains("Volvo", CbPrompt.Request(s, Array.Empty<CbLine>(), "anyone out there?", false));
    }

    [Fact]
    public void Request_IncludesRecentLinesAndDriverWords()
    {
        var r = CbPrompt.Request(Snap(), new[] { new CbLine("Dusty", "Scales are open.") }, "thanks for the heads up", false);
        Assert.Contains("Dusty: Scales are open.", r);
        Assert.Contains("thanks for the heads up", r);
    }
}

public class CbPromptVarietyTests
{
    static readonly CbLine[] Said = { new("Gravel Gus", "Wipers on high and coffee's cold.") };

    [Fact]
    public void Request_Background_GivesTheTopic()
        => Assert.Contains("a breakdown story", CbPrompt.Request(Snap(), Said, null, false, "a breakdown story"));

    [Fact]
    public void Request_Background_TreatsRecentLinesAsOffLimits_NotAsAConversationToContinue()
    {
        var r = CbPrompt.Request(Snap(), Said, null, false, "food");
        Assert.Contains("new conversation", r);
        Assert.Contains("Gravel Gus: Wipers on high", r);
    }

    [Fact]
    public void Request_Reply_StillGetsTheConversation()
        => Assert.Contains("RECENT ON THE CHANNEL", CbPrompt.Request(Snap(), Said, "hello there", false));

    [Fact]
    public void Request_ListsUsedHandles_AsOffLimits()
    {
        var r = CbPrompt.Request(Snap(), Said, null, false, "food", new[] { "Gravel Gus", "Mud Flap Mabel" });
        Assert.Contains("Gravel Gus, Mud Flap Mabel", r);
        Assert.Contains("handles", r);
    }

    [Theory]
    [InlineData("ATS", "miles")]
    [InlineData("ETS2", "kilometres")]
    public void Request_Units_FollowTheGame(string game, string units)
        => Assert.Contains("units: " + units, CbPrompt.Request(Snap(game: game), Array.Empty<CbLine>(), null, false, "food"));

    [Fact]
    public void Request_Rain_IsBackgroundNotTheSubject()
        => Assert.Contains("only if it fits", CbPrompt.Request(Snap(wipers: true), Array.Empty<CbLine>(), null, false, "food"));

    [Fact]
    public void System_Ats_UsesSlangSparingly()
    {
        var s = CbPrompt.System("ATS");
        Assert.Contains("sparingly", s);
        Assert.Contains("ten-four", s);
    }
}

using Dispatch.Core.Cb;

namespace Dispatch.Tests;

public class CbTopicsTests
{
    [Theory]
    [InlineData("ATS")]
    [InlineData("ETS2")]
    public void Next_NeverRepeatsWithinTheLastFew(string game)
    {
        var t = new CbTopics(new Random(7));
        var seen = new List<string>();
        for (int i = 0; i < 200; i++) seen.Add(t.Next(game));
        for (int i = CbTopics.NoRepeat; i < seen.Count; i++)
            Assert.DoesNotContain(seen[i], seen.Skip(i - CbTopics.NoRepeat).Take(CbTopics.NoRepeat));
        Assert.True(seen.Distinct().Count() >= 20);
    }

    [Fact]
    public void Lists_AreLargeAndDifferPerGame()
    {
        Assert.True(CbTopics.For("ATS").Count >= 25);
        Assert.True(CbTopics.For("ETS2").Count >= 25);
        Assert.NotEqual(CbTopics.For("ATS"), CbTopics.For("ETS2"));
    }

    [Fact]
    public void Weather_IsOnlyOneTopicAmongMany()
    {
        Assert.Single(CbTopics.For("ATS"), x => x.Contains("weather", StringComparison.OrdinalIgnoreCase));
    }
}

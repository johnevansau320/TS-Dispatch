using Dispatch.Core.Cb;

namespace Dispatch.Tests;

public class CbLibraryTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "cblib-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static CbTags Day(string game = "ATS", string band = "day", bool rain = false) => new(game, band, rain, true);
    static CbBurst B(int n, CbTags? t = null) => new(t ?? Day(), new[] { new CbLine("Dusty", "Line " + n), new CbLine("Owl", "Reply " + n) });

    [Fact]
    public void SaveThenPick_RoundTrips_AcrossInstances()
    {
        new CbLibrary(_dir, new Random(1)).Save(B(1));
        var lib = new CbLibrary(_dir, new Random(1));
        Assert.Equal(1, lib.Count("ATS"));
        Assert.Equal("Line 1", lib.Pick(Day())!.Lines[0].Text);
    }

    [Fact]
    public void CallOutsAndAnswers_AreNotSaved()
    {
        var lib = new CbLibrary(_dir, new Random(1));
        lib.Save(B(1) with { CallsDriver = true });
        lib.Save(B(2) with { AnswersDriver = true });
        Assert.Equal(0, lib.Count("ATS"));
    }

    [Fact]
    public void Cap_DropsOldest()
    {
        const int cap = 20;
        var lib = new CbLibrary(_dir, new Random(1), cap);
        for (int i = 0; i < cap + 5; i++) lib.Save(B(i));   // passes the rewrite point (cap + 10 %) on disk too
        Assert.Equal(cap, lib.Count("ATS"));
        Assert.Equal(cap, new CbLibrary(_dir, new Random(1), cap).Count("ATS"));
        Assert.True(File.ReadAllLines(Path.Combine(_dir, "ats.jsonl")).Length <= cap + cap / 10);
        var texts = Enumerable.Range(0, cap).Select(_ => lib.Pick(Day())!.Lines[0].Text).ToList();
        Assert.DoesNotContain("Line 0", texts);
    }

    [Fact]
    public void NoRepeatWithinFifty()
    {
        var lib = new CbLibrary(_dir, new Random(3));
        for (int i = 0; i < 60; i++) lib.Save(B(i));
        var picked = Enumerable.Range(0, CbLibrary.NoRepeat).Select(_ => lib.Pick(Day())!.Lines[0].Text).ToList();
        Assert.Equal(picked.Count, picked.Distinct().Count());
    }

    [Fact]
    public void PrefersMatchingBandAndRain()
    {
        var lib = new CbLibrary(_dir, new Random(2));
        for (int i = 0; i < 10; i++) lib.Save(B(i, Day(band: "day")));
        lib.Save(B(99, Day(band: "night", rain: true)));
        Assert.Equal("Line 99", lib.Pick(Day(band: "night", rain: true))!.Lines[0].Text);
    }

    [Fact]
    public void OtherGamesBurstsAreNeverPicked()
    {
        var lib = new CbLibrary(_dir, new Random(2));
        lib.Save(B(1, Day(game: "ETS2")));
        var b = lib.Pick(Day(game: "ATS"))!;
        Assert.Equal("ATS", b.Tags.Game);
        Assert.Contains(b, CbStarter.For("ATS"));
    }

    [Fact]
    public void EmptyLibrary_GivesStarterBurst()
    {
        var b = new CbLibrary(_dir, new Random(1)).Pick(Day(game: "ETS2"))!;
        Assert.Contains(b, CbStarter.For("ETS2"));
    }

    [Theory]
    [InlineData("ATS")]
    [InlineData("ETS2")]
    public void StarterSets_AreWellFormed(string game)
    {
        var set = CbStarter.For(game);
        Assert.Equal(20, set.Count);
        Assert.All(set, b =>
        {
            Assert.Equal(game, b.Tags.Game);
            Assert.InRange(b.Lines.Count, 2, 4);
            Assert.All(b.Lines, l => { Assert.False(string.IsNullOrWhiteSpace(l.Handle)); Assert.False(string.IsNullOrWhiteSpace(l.Text)); });
        });
        Assert.Equal(20, set.Select(b => b.Lines[0].Text).Distinct().Count());
    }

    [Fact]
    public void CorruptLine_IsSkipped()
    {
        new CbLibrary(_dir, new Random(1)).Save(B(1));
        File.AppendAllText(Path.Combine(_dir, "ats.jsonl"), "{not json\n");
        var lib = new CbLibrary(_dir, new Random(1));
        Assert.Equal(1, lib.Count("ATS"));
    }

    [Fact]
    public void UnwritableFolder_DoesNotThrow()
    {
        var file = Path.Combine(Path.GetTempPath(), "cblib-file-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, "x");   // a file where the folder should be
        try
        {
            var lib = new CbLibrary(file, new Random(1));
            lib.Save(B(1));
            Assert.NotNull(lib.Pick(Day()));
        }
        finally { File.Delete(file); }
    }
}

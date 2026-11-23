using Dispatch.Core.Brain;
using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;

namespace Dispatch.Tests;

public class PromptBuilderTests
{
    static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    static readonly DateTime T0 = new(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);
    static Persona Ats => Persona.For(new AppSettings(), "ATS");
    static Persona Ets2 => Persona.For(new AppSettings(), "ETS2");

    static readonly EventKind[] Normal =
    {
        EventKind.JobTaken, EventKind.Loaded, EventKind.RunningTight, EventKind.RunningLate, EventKind.Damage,
        EventKind.LowFuel, EventKind.NearlyThere, EventKind.Delivered, EventKind.Cancelled, EventKind.Fined,
        EventKind.Refuelled, EventKind.Ferry, EventKind.Train, EventKind.StoppedLong, EventKind.CheckIn,
        EventKind.RestSoon, EventKind.Chatter
    };

    [Fact]
    public void System_ContainsDriverNameAndNoInventRule()
    {
        var text = PromptBuilder.System(Ats, "Mark");
        Assert.Contains("Mark", text);
        Assert.Contains("never invent", text);
        Assert.Contains("Mike", text);
        Assert.True(text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 260);
    }

    [Fact]
    public void EmptyDriverName_UsesDriver()
    {
        var text = PromptBuilder.System(Ats, "");
        Assert.Contains("driver, dispatch.", text);
    }

    [Fact]
    public void Persona_Defaults()
    {
        var s = new AppSettings();
        s.Ets2Dispatcher.Name = ""; s.Ets2Dispatcher.Region = "";
        var p = Persona.For(s, "ETS2");
        Assert.Equal("Dispatch", p.Name);
        Assert.Equal("", p.Region);
        Assert.Equal("Mike", Persona.For(s, "").Name);
        Assert.DoesNotContain("()", PromptBuilder.System(p, "Mark"));
    }

    [Fact]
    public void Facts_ContainsOnlyKnownFields()
    {
        var facts = PromptBuilder.Facts(TelemetryParser.Parse(Fixture("telemetry_idle.json")), "mi");
        Assert.Contains("no load", facts);
        Assert.DoesNotContain("deadline", facts);
        Assert.DoesNotContain("-1", facts);
    }

    [Fact]
    public void SelectedJobIdsArePrettified()
    {
        var facts = PromptBuilder.Facts(TelemetryParser.Parse(Fixture("telemetry_selected.json")), "mi");
        Assert.Contains("Tub grinder", facts);
        Assert.Contains("Phoenix", facts);
        Assert.DoesNotContain("tub_grinder", facts);
    }

    [Fact]
    public void Facts_AtsInMiles_Ets2InKm()
    {
        var s = TelemetryParser.Parse(Fixture("telemetry_onjob.json"));
        var mi = PromptBuilder.Facts(s with { Game = "ATS" }, "mi");
        var km = PromptBuilder.Facts(s with { Game = "ETS2" }, "km");
        Assert.Contains("mi", mi);
        Assert.Contains("lb", mi);
        Assert.Contains("$", mi);
        Assert.Contains("km", km);
        Assert.Contains(" t", km);
        Assert.Contains("€", km);
        Assert.DoesNotContain("$", km);
    }

    [Fact]
    public void Facts_Timing()
    {
        // RemainingGameMin is relative: 400 game minutes left until the deadline, whatever the clock says.
        var job = new JobFacts("Logs", 10000f, 1, 5000, "A", "X", "B", "Y", 400f, 100, false);
        var s = TelemetrySnapshot.Offline with
        {
            Connected = true, Game = "ATS", GameTimeMin = 5000f, Job = job, NavEtaGameMin = 500f, NavDistanceKm = 50f
        };
        var late = PromptBuilder.Facts(s, "km");
        Assert.Contains("timing: late", late);
        Assert.Contains("deadline: 6 h 40 min left", late);
        Assert.Contains("timing: tight", PromptBuilder.Facts(s with { NavEtaGameMin = 380f }, "km"));
        Assert.Contains("timing: on time", PromptBuilder.Facts(s with { NavEtaGameMin = 100f }, "km"));
        Assert.DoesNotContain("past", PromptBuilder.Facts(s with { NavEtaGameMin = 100f }, "km"));
    }

    [Fact]
    public void Facts_Timing_FixtureMatchesDetector()
    {
        // 5 h 20 min remaining, ETA 5 h 05 min: 15 min margin, tight.
        var s = TelemetryParser.Parse(Fixture("telemetry_onjob.json"));
        var facts = PromptBuilder.Facts(s, "mi");
        Assert.Contains("deadline: 5 h 20 min left", facts);
        Assert.Contains("timing: tight", facts);
        var d = new EventDetector(() => "mi", new Random(1));
        var e = d.Update(s, T0);
        Assert.Contains(e, x => x.Kind == EventKind.RunningTight);
        Assert.DoesNotContain(e, x => x.Kind == EventKind.RunningLate);
    }

    static DispatchEvent Ev(EventKind k, params (string, string)[] facts) =>
        new(k, T0, TelemetrySnapshot.Offline, facts.ToDictionary(f => f.Item1, f => f.Item2));

    [Fact]
    public void Fallback_EveryQuietAndNormalKind_HasLine()
    {
        var facts = new[]
        {
            ("cargo", "Logs"), ("from", "Reno"), ("to", "Boise"), ("to_company", "Bolt"), ("revenue", "1,200"),
            ("cargo_damage", "3%"), ("penalty", "500"), ("fine", "300"), ("offence", "speeding"), ("litres", "200"),
            ("late_by", "20 min"), ("margin", "10 min"), ("distance", "9 mi"), ("fuel_pct", "12%"),
            ("range", "80 mi"), ("trailer_wear", "5%"), ("rest_in", "40 min")
        };
        foreach (var persona in new[] { Ats, Ets2 })
            foreach (var kind in Normal)
                foreach (var withFacts in new[] { true, false })
                    for (int seed = 0; seed < 20; seed++)
                    {
                        var e = withFacts ? Ev(kind, facts) : Ev(kind);
                        var line = FallbackLines.For(e, persona, "Mark", new Random(seed));
                        Assert.False(string.IsNullOrWhiteSpace(line), kind.ToString());
                        Assert.StartsWith("Mark, dispatch.", line);
                        Assert.DoesNotContain("{", line);
                    }
    }

    [Fact]
    public void Fallback_HasAtLeastThreeVariants_AndUsesFacts()
    {
        foreach (var kind in Normal)
        {
            var set = Enumerable.Range(0, 100)
                .Select(i => FallbackLines.For(Ev(kind), Ats, "Mark", new Random(i))).ToHashSet();
            Assert.True(set.Count >= 3, kind.ToString());
        }
        var d = Enumerable.Range(0, 60).Select(i =>
            FallbackLines.For(Ev(EventKind.Delivered, ("revenue", "1,200")), Ats, "", new Random(i))).ToList();
        Assert.Contains(d, l => l.Contains("1,200"));
        Assert.All(d, l => Assert.StartsWith("driver, dispatch.", l));
    }

    [Fact]
    public void Fallback_Refuelled_UsesGallonsWhenGiven()
    {
        for (int i = 0; i < 40; i++)
        {
            var l = FallbackLines.For(Ev(EventKind.Refuelled, ("litres", "400"), ("gallons", "106")), Ats, "Mark", new Random(i));
            Assert.DoesNotContain("litres", l);
        }
        Assert.Contains(Enumerable.Range(0, 40).Select(i =>
            FallbackLines.For(Ev(EventKind.Refuelled, ("litres", "400"), ("gallons", "106")), Ats, "Mark", new Random(i))),
            l => l.Contains("106 gallons"));
    }

    [Fact]
    public void Fallback_MoneyIsNotDoublePrefixed()
    {
        for (int i = 0; i < 40; i++)
        {
            var l = FallbackLines.For(Ev(EventKind.Delivered, ("revenue", "$1,200")), Ats, "Mark", new Random(i));
            Assert.DoesNotContain("$$", l);
        }
    }

    [Theory]
    [InlineData("let the customer know")]
    [InlineData("hit something")]
    [InlineData("didn't look good")]
    [InlineData("getting tired")]
    [InlineData("all good over there")]
    public void Fallback_DoesNotStateWhatTheDataDoesNotSay(string phrase)
    {
        var facts = new[] { ("late_by", "20 min"), ("trailer_wear", "5%"), ("rest_in", "40 min") };
        foreach (var kind in Normal)
            for (int seed = 0; seed < 60; seed++)
            {
                Assert.DoesNotContain(phrase, FallbackLines.For(Ev(kind, facts), Ats, "Mark", new Random(seed)), StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(phrase, FallbackLines.For(Ev(kind), Ats, "Mark", new Random(seed)), StringComparison.OrdinalIgnoreCase);
            }
    }

    [Fact]
    public void Fallback_ConnectionKindsAreSilent()
    {
        Assert.Equal("", FallbackLines.For(Ev(EventKind.Connected), Ats, "Mark", new Random(1)));
        Assert.Equal("", FallbackLines.For(Ev(EventKind.Disconnected), Ats, "Mark", new Random(1)));
    }

    [Fact]
    public void Requests_AreShapedAsSpecified()
    {
        var facts = PromptBuilder.Facts(TelemetrySnapshot.Offline, "km");
        var e = PromptBuilder.EventRequest(Ev(EventKind.Delivered, ("revenue", "1,200")), facts);
        Assert.Contains("delivered", e);
        Assert.Contains("revenue: 1,200", e);
        Assert.Contains("Write the radio call.", e);
        var c = PromptBuilder.EventRequest(Ev(EventKind.Chatter), facts);
        Assert.Contains("fictional", c);
        Assert.Contains("not", c);
        var d = PromptBuilder.DriverRequest("how far to go", facts);
        Assert.Contains("The driver said: \"how far to go\"", d);
        Assert.Contains("Answer on the radio.", d);
        var s = PromptBuilder.SummaryRequest(new[] { new RadioLine(T0, "driver", "tyre blew", null) }, facts);
        Assert.Contains("tyre blew", s);
        Assert.Contains("not a radio call", s);
    }
}

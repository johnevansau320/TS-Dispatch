using System.Text.Json;
using Dispatch.Core.Tablet;
using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;
using Dispatch.Ui;

namespace Dispatch.Tests;

public class TabletJsonTests
{
    static TelemetrySnapshot Snap(float nav = 212f, float eta = -1f, float remaining = 100f, float gameTime = 600f, int planned = 400, long income = 14200) =>
        TelemetrySnapshot.Offline with
        {
            Connected = true, Game = "ATS", GameTimeMin = gameTime, NavDistanceKm = nav, NavEtaGameMin = eta,
            Job = new JobFacts("Lumber", 18000f, 1, income, "Reno", "Acme", "Boise", "Beta", remaining, planned, false),
        };

    static TabletState State(LoadCard? load, IReadOnlyList<TabletLine>? log = null) =>
        new("1.0", 7, "Sam", "Dana", "Nevada", "Connected", "ATS", load, "idle", "", null, log ?? new List<TabletLine>());

    [Fact]
    public void FullStateHasExactKeys()
    {
        var json = State(LoadCard.From(Snap(eta: 80f), "mi"),
            new[] { new TabletLine("12:00", "dispatch", "Dana", "hi") }).ToJson();
        using var doc = JsonDocument.Parse(json);
        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(new[] { "version", "seq", "driver", "dispatcher", "region", "connection", "game", "load", "ptt", "hold", "problem", "log", "cb" }, names);
        Assert.DoesNotContain(names, n => n.Contains("cost", StringComparison.OrdinalIgnoreCase) || n.Contains("key", StringComparison.OrdinalIgnoreCase));
        var load = doc.RootElement.GetProperty("load");
        Assert.Equal(new[] { "cargo", "massPay", "from", "to", "progress", "distance", "due", "dueState" },
            load.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public void LoadNullWhenNoJob()
    {
        Assert.Null(LoadCard.From(TelemetrySnapshot.Offline, "km"));
        Assert.Contains("\"load\":null", State(null).ToJson());
    }

    [Theory]
    [InlineData(120f, "late")]
    [InlineData(80f, "tight")]
    [InlineData(50f, "on time")]
    [InlineData(-1f, "")]
    public void DueStateRule(float eta, string expected)
    {
        var card = LoadCard.From(Snap(eta: eta, remaining: 100f, gameTime: 600f), "km")!;
        Assert.Equal(expected, card.DueState);
        Assert.Equal("Due 11:40", card.Due);
    }

    [Fact]
    public void ImperialStrings()
    {
        var card = LoadCard.From(Snap(nav: 212f), "mi")!;
        Assert.Equal("39,683 lb · $14,200", card.MassPay);
        Assert.Equal("132 mi left", card.DistanceLeft);
        Assert.Equal(1 - 212.0 / 400, card.Progress!.Value, 6);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ProgressNeverNonFinite(float nav)
    {
        var p = LoadCard.From(Snap(nav: nav), "km")!.Progress;
        Assert.True(p == null || double.IsFinite(p.Value));
    }

    [Fact]
    public void ProgressNullWithoutPlannedKm_AndEmptyDistanceWhenUnknown()
    {
        var card = LoadCard.From(Snap(nav: -1f, planned: 0), "km")!;
        Assert.Null(card.Progress);
        Assert.Equal("", card.DistanceLeft);
    }

    [Fact]
    public void LogCappedAt60()
    {
        var log = Enumerable.Range(1, 75).Select(i => new TabletLine("12:00", "driver", "You", "line " + i)).ToList();
        using var doc = JsonDocument.Parse(State(null, log).ToJson());
        var arr = doc.RootElement.GetProperty("log");
        Assert.Equal(60, arr.GetArrayLength());
        Assert.Equal("line 16", arr[0].GetProperty("text").GetString());
        Assert.Equal("line 75", arr[59].GetProperty("text").GetString());
    }

    [Fact]
    public void NotRunningStateSerialises()
    {
        var s = new TabletState("1.0", 0, "", "", "", "Applying settings…", "", null, "idle", "", null, Array.Empty<TabletLine>());
        using var doc = JsonDocument.Parse(s.ToJson());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("load").ValueKind);
        Assert.Equal(0, doc.RootElement.GetProperty("log").GetArrayLength());
        Assert.Equal("Applying settings…", doc.RootElement.GetProperty("connection").GetString());
    }

    [Fact]
    public void EscapesAndUnicodeRoundTrip()
    {
        const string text = "He said \"go\"\nKraków 🚚";
        var json = State(null, new[] { new TabletLine("12:00", "dispatch", "Dana", text) }).ToJson();
        Assert.Contains("Kraków", json);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(text, doc.RootElement.GetProperty("log")[0].GetProperty("text").GetString());
    }

    static ViewState View(PttState ptt = PttState.Idle, decimal cost = 0m) =>
        new(Snap(), "mi", "Connected to ATS", true, false, ptt, "Hold X", null, cost);

    [Fact]
    public void FromViewState()
    {
        var settings = new AppSettings { DriverName = " Sam " };
        var json = MainWindow.ToTablet(View(PttState.Talking, 1.23m), settings, Array.Empty<TabletLine>(), 3, "1.0.0").ToJson();
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        Assert.Equal("Mike", r.GetProperty("dispatcher").GetString());
        Assert.Equal("West Coast Operations", r.GetProperty("region").GetString());
        Assert.Equal("talking", r.GetProperty("ptt").GetString());
        Assert.Equal("Sam", r.GetProperty("driver").GetString());
        Assert.Equal(3, r.GetProperty("seq").GetInt64());
        Assert.Equal("Lumber", r.GetProperty("load").GetProperty("cargo").GetString());
        Assert.DoesNotContain("1.23", json);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CarriesCbSetting(bool on)
    {
        var settings = new AppSettings { CbEnabled = on };
        var json = MainWindow.ToTablet(View(), settings, Array.Empty<TabletLine>(), 1, "1.0.0").ToJson();
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(on, doc.RootElement.GetProperty("cb").GetBoolean());
    }

    [Fact]
    public void IdenticalStateDoesNotBumpSeq()
    {
        var settings = new AppSettings();
        string Build(long seq) => MainWindow.ToTablet(View(), settings, Array.Empty<TabletLine>(), seq, "1.0.0").ToJson();
        var (j1, s1) = MainWindow.Stamp(0, null, Build);
        var (j2, s2) = MainWindow.Stamp(s1, j1, Build);
        Assert.Equal(1, s1);
        Assert.Equal(1, s2);
        Assert.Equal(j1, j2);
        string Build2(long seq) => MainWindow.ToTablet(View(PttState.Speaking), settings, Array.Empty<TabletLine>(), seq, "1.0.0").ToJson();
        var (_, s3) = MainWindow.Stamp(s2, j2, Build2);
        Assert.Equal(2, s3);
    }
}

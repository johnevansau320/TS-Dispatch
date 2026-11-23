using System.Text.Json.Nodes;
using Dispatch.Core.Telemetry;

namespace Dispatch.Tests;

public class TelemetryParserTests
{
    static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void SelectedAndRunningJob_SameKeyFromIds()
    {
        var sel = TelemetryParser.Parse(Fixture("telemetry_selected.json")).Job!;
        var run = TelemetryParser.Parse(Fixture("telemetry_onjob.json")).Job!;
        Assert.Equal("los_angeles", run.ToCityId);
        Assert.Equal("tub_grinder", sel.CargoId);
        Assert.Equal(sel.Key, run.Key);
    }

    [Fact]
    public void OnJob_ParsesJobAndTruck()
    {
        var json = Fixture("telemetry_onjob.json");
        var s = TelemetryParser.Parse(json);
        var metres = JsonNode.Parse(json)!["navigation"]!["estimatedDistance"]!.GetValue<double>();

        Assert.True(s.Connected);
        Assert.Equal("ATS", s.Game);
        Assert.NotNull(s.Job);
        Assert.False(s.Job!.Selected);
        Assert.Equal("Los Angeles", s.Job.ToCity);
        Assert.Equal("Phoenix", s.Job.FromCity);
        Assert.Equal(14200, s.Job.Income);
        Assert.Equal(18000f, s.Job.MassKg);
        Assert.Equal(320f, s.Job.RemainingGameMin);
        Assert.True(s.TrailerAttached);
        Assert.Equal(10f, s.TrailerWearPct, 0.01f);
        Assert.InRange(s.NavDistanceKm, metres / 1000.0 - 0.1, metres / 1000.0 + 0.1);
        Assert.Equal(305f, s.NavEtaGameMin);
        Assert.Equal(465f, s.NextRestGameMin);
        Assert.Equal(3 * 1440 + 9 * 60 + 30, s.GameTimeMin);
        Assert.Equal(105, s.SpeedLimitKmh);
        Assert.True(s.Gameplay.OnJob);
    }

    // MultiDrop runs: the game's flag says "not attached" while the trailer moves along 7.7 m behind the truck.
    static string WithTrailer(bool flag, string? id, double? dx, double? dz)
    {
        var n = JsonNode.Parse(Fixture("telemetry_onjob.json"))!;
        n["truck"]!["placement"] = new JsonObject { ["x"] = -80820.5, ["y"] = 22.4, ["z"] = -59015.1 };
        var t = n["trailers"]![0]!;
        t["attached"] = flag;
        if (id != null) t["id"] = id;
        if (dx != null) t["placement"] = new JsonObject { ["x"] = -80820.5 + dx, ["y"] = 22.4, ["z"] = -59015.1 + dz };
        return n.ToJsonString();
    }

    [Fact]
    public void FlagOff_TrailerRightBehindTruck_CountsAsAttached()
    {
        var s = TelemetryParser.Parse(WithTrailer(false, "vehicle.scs.flatbed", 3.5, -6.8));
        Assert.True(s.TrailerAttached);
        Assert.Equal(10f, s.TrailerWearPct, 0.01f);
    }

    [Theory]
    [InlineData("vehicle.scs.flatbed", 300.0, 40.0)]   // dropped and driven away
    [InlineData("vehicle.scs.flatbed", null, null)]    // no position reported
    [InlineData("", 3.5, -6.8)]                        // empty trailer slot
    public void FlagOff_OtherwiseNotAttached(string id, double? dx, double? dz)
    {
        Assert.False(TelemetryParser.Parse(WithTrailer(false, id, dx, dz)).TrailerAttached);
    }

    [Fact]
    public void Selected_PrettifiesIds()
    {
        var s = TelemetryParser.Parse(Fixture("telemetry_selected.json"));

        Assert.NotNull(s.Job);
        Assert.True(s.Job!.Selected);
        Assert.Equal("Tub grinder", s.Job.Cargo);
        Assert.Equal("Phoenix", s.Job.FromCity);
        Assert.Equal("Los Angeles", s.Job.ToCity);
        Assert.Equal("Tradeaux", s.Job.FromCompany);
        Assert.Equal(0, s.Job.Income);
        Assert.Equal(-1f, s.Job.RemainingGameMin);
        Assert.Equal(620, s.Job.PlannedKm);
    }

    [Fact]
    public void Idle_NoJob_UnknownTimesAreMinusOne()
    {
        var s = TelemetryParser.Parse(Fixture("telemetry_idle.json"));

        Assert.Null(s.Job);
        Assert.Equal(-1f, s.NextRestGameMin);
        Assert.Equal(-1f, s.NavEtaGameMin);
        Assert.Equal(-1f, s.GameTimeMin);
        Assert.Equal("", s.Game);
        Assert.False(s.Connected);
        Assert.False(s.TrailerAttached);
    }

    [Fact]
    public void Gameplay_FinedDetails()
    {
        var root = JsonNode.Parse(Fixture("telemetry_onjob.json"))!;
        root["gameplay"]!["fined"] = true;
        root["gameplay"]!["finedDetails"] = new JsonObject { ["amount"] = 500, ["offence"] = "speeding" };

        var s = TelemetryParser.Parse(root.ToJsonString());

        Assert.True(s.Gameplay.Fined);
        Assert.Equal(500, s.Gameplay.FineAmount);
        Assert.Equal("speeding", s.Gameplay.FineOffence);
    }

    [Fact]
    public void Garbage_ReturnsOffline()
    {
        var s = TelemetryParser.Parse("{");
        Assert.Same(TelemetrySnapshot.Offline, s);
        Assert.False(s.Connected);
    }

    [Fact]
    public void Parses_TruckMakeModelLightsWipers()
    {
        var n = JsonNode.Parse(Fixture("telemetry_onjob.json"))!;
        var t = n["truck"]!;
        t["make"] = "Volvo"; t["model"] = "FH16"; t["lightsBeamLowOn"] = true; t["wipersOn"] = true;
        var s = TelemetryParser.Parse(n.ToJsonString());
        Assert.Equal("Volvo", s.TruckMake);
        Assert.Equal("FH16", s.TruckModel);
        Assert.True(s.LowBeam);
        Assert.True(s.Wipers);
    }

    [Fact]
    public void Missing_TruckFields_AreEmptyOrFalse()
    {
        var s = TelemetryParser.Parse(Fixture("telemetry_idle.json"));
        Assert.Equal("", s.TruckMake);
        Assert.Equal("", s.TruckModel);
        Assert.False(s.LowBeam);
        Assert.False(s.Wipers);
    }
}

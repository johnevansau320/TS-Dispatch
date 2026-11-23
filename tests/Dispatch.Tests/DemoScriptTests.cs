using Dispatch.Core.Demo;
using Dispatch.Core.Events;

namespace Dispatch.Tests;

public class DemoScriptTests
{
    static List<DispatchEvent> Run(int seed)
    {
        var detector = new EventDetector(() => "mi", new Random(seed));
        var start = new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);
        var events = new List<DispatchEvent>();
        var step = TimeSpan.FromMilliseconds(250);
        for (var t = TimeSpan.Zero; t <= DemoScript.Duration + TimeSpan.FromSeconds(10); t += step)
            events.AddRange(detector.Update(DemoScript.At(t), start + t));
        return events;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    public void Script_ThroughRealDetector_YieldsTheJobInOrder(int seed)
    {
        var kinds = Run(seed).Select(e => e.Kind).ToList();
        Assert.Equal(new[] { EventKind.JobTaken, EventKind.Loaded, EventKind.Fined, EventKind.NearlyThere, EventKind.Delivered }, kinds);
    }

    [Fact]
    public void Script_EventsCarryTheScriptedFacts()
    {
        var events = Run(7);
        Assert.Equal("Heavy machinery", events[0].Facts["cargo"]);
        Assert.Equal("Los Angeles", events[0].Facts["to"]);
        var fine = events.Single(e => e.Kind == EventKind.Fined);
        Assert.Equal("$500", fine.Facts["fine"]);
        Assert.Equal("speeding", fine.Facts["offence"]);
        var delivered = events.Single(e => e.Kind == EventKind.Delivered);
        Assert.Equal("$14,200", delivered.Facts["revenue"]);
        Assert.Equal("1%", delivered.Facts["cargo_damage"]);
    }

    [Fact]
    public void DrivingMoment_IsOnTheRoad_OnTime()
    {
        var s = DemoScript.At(DemoScript.DrivingMoment);
        Assert.True(s.Gameplay.OnJob);
        Assert.Equal(90f, s.SpeedKmh);
        Assert.InRange(s.NavDistanceKm, 15f, DemoScript.PlannedKm);
        Assert.True(s.Job!.RemainingGameMin - s.NavEtaGameMin >= 60);
    }

    [Fact]
    public void EventFor_UsesTheSnapshotsJob()
    {
        var s = DemoScript.At(DemoScript.DrivingMoment);
        var e = DemoScript.EventFor(EventKind.CheckIn, s, DateTime.UtcNow);
        Assert.Equal(EventKind.CheckIn, e.Kind);
        Assert.Equal("Phoenix", e.Facts["from"]);
        Assert.Same(s, e.Snapshot);
    }

    [Theory]
    [InlineData(18000f, "mi", "39,683 lb")]
    [InlineData(18000f, "km", "18 t")]
    [InlineData(12500f, "km", "12.5 t")]
    public void LoadCard_MassFollowsUnits(float kg, string units, string expected) =>
        Assert.Equal(expected, Dispatch.Ui.MainWindow.Mass(kg, units));
}

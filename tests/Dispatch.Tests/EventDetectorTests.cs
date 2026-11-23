using Dispatch.Core.Events;
using Dispatch.Core.Telemetry;

namespace Dispatch.Tests;

public class EventDetectorTests
{
    static readonly DateTime T0 = new(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);

    static JobFacts Job(bool selected = false, float due = -1, string from = "Phoenix", string to = "Los Angeles", string cargo = "Tub grinder") =>
        new(cargo, 18000f, 1, 14200, from, "Acme", to, "Bolt Co", due, 600, selected);

    static TelemetrySnapshot Snap(bool connected = true, bool paused = false, float speed = 0f, bool engine = true,
        float fuel = 300f, float cap = 400f, bool trailer = true, float wear = 0f, float nav = -1f, float eta = -1f,
        float rest = -1f, JobFacts? job = null, GameplayFlags? gp = null) =>
        new(connected, paused, "ATS", 1000f, speed, engine, fuel, cap, 800f, trailer, wear, nav, eta, rest, 100, job,
            gp ?? GameplayFlags.None);

    static GameplayFlags OnJob => GameplayFlags.None with { OnJob = true };

    static EventDetector New(string units = "km", int seed = 1) => new(() => units, new Random(seed));

    /// <summary>The first two connected snapshots only set the baseline.</summary>
    static DateTime Warm(EventDetector d, Func<TelemetrySnapshot> snap)
    {
        d.Update(snap(), T0);
        d.Update(snap(), T0.AddSeconds(1));
        return T0.AddSeconds(1);
    }

    static List<EventKind> Kinds(IEnumerable<DispatchEvent> e) => e.Select(x => x.Kind).ToList();

    [Fact]
    public void SelectedThenOnJob_FiresJobTakenThenLoaded()
    {
        var d = New();
        var t = Warm(d, () => Snap());

        var e1 = d.Update(Snap(job: Job(selected: true), trailer: false), t.AddSeconds(1));
        Assert.Equal(new[] { EventKind.JobTaken }, Kinds(e1));
        Assert.Equal("Tub grinder", e1[0].Facts["cargo"]);
        Assert.Equal("Phoenix", e1[0].Facts["from"]);
        Assert.Equal("Los Angeles", e1[0].Facts["to"]);
        Assert.Equal("Bolt Co", e1[0].Facts["to_company"]);

        var e2 = d.Update(Snap(job: Job(), gp: OnJob), t.AddSeconds(2));
        Assert.Equal(new[] { EventKind.Loaded }, Kinds(e2));
        Assert.Empty(d.Update(Snap(job: Job(), gp: OnJob), t.AddSeconds(3)));
    }

    [Fact]
    public void Delivered_FiresOnceOnEdge_WithRevenueFact()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob));
        var done = OnJob with { Delivered = true, Revenue = 14200, CargoDamage = 0.031f };

        var e = d.Update(Snap(job: Job(), gp: done), t.AddSeconds(1));
        var delivered = Assert.Single(e, x => x.Kind == EventKind.Delivered);
        Assert.Equal("$14,200", delivered.Facts["revenue"]);
        Assert.Equal("3%", delivered.Facts["cargo_damage"]);
        Assert.Empty(d.Update(Snap(job: Job(), gp: done), t.AddSeconds(2)));
    }

    [Fact]
    public void Reconnect_DoesNotFireJobEvents()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob));
        var first = d.Update(Snap(connected: false), t.AddSeconds(1));
        Assert.Equal(new[] { EventKind.Disconnected }, Kinds(first));
        d.Update(Snap(connected: false), t.AddSeconds(2));
        d.Update(Snap(connected: false), t.AddSeconds(3));

        var back = OnJob with { Delivered = true, Revenue = 100 };
        var e1 = d.Update(Snap(job: Job(), gp: back), t.AddSeconds(4));
        var e2 = d.Update(Snap(job: Job(), gp: back), t.AddSeconds(5));
        var e3 = d.Update(Snap(job: Job(), gp: back), t.AddSeconds(6));

        Assert.Equal(new[] { EventKind.Connected }, Kinds(e1));
        Assert.Empty(e2);
        Assert.Empty(e3);
    }

    [Fact]
    public void ClockJump_FiresAtMostOneLateCall()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(due: 400), gp: OnJob, eta: 100));
        var all = new List<DispatchEvent>();
        for (int i = 1; i <= 10; i++)
            all.AddRange(d.Update(Snap(job: Job(due: 50), gp: OnJob, eta: 100), t.AddSeconds(i)));

        Assert.Single(all, x => x.Kind == EventKind.RunningLate);
        Assert.DoesNotContain(all, x => x.Kind == EventKind.RunningTight);
        Assert.Equal("50 min", all.Single(x => x.Kind == EventKind.RunningLate).Facts["late_by"]);
    }

    [Fact]
    public void Tight_ThenLate_ThenRecovered_Rearms()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(due: 400), gp: OnJob, eta: 100));
        int i = 0;
        List<EventKind> Step(float margin) =>
            Kinds(d.Update(Snap(job: Job(due: 100 + margin), gp: OnJob, eta: 100), t.AddSeconds(++i)));

        Assert.Empty(Step(100));
        var tight = d.Update(Snap(job: Job(due: 120), gp: OnJob, eta: 100), t.AddSeconds(++i));
        Assert.Equal(new[] { EventKind.RunningTight }, Kinds(tight));
        Assert.Equal("20 min", tight[0].Facts["margin"]);
        Assert.Empty(Step(10));
        Assert.Equal(new[] { EventKind.RunningLate }, Step(-5));
        Assert.Empty(Step(10));      // back to tight, already announced
        Assert.Empty(Step(40));
        Assert.Empty(Step(59));      // not yet re-armed
        Assert.Empty(Step(60));      // re-arms here
        Assert.Equal(new[] { EventKind.RunningTight }, Step(20));
    }

    [Fact]
    public void Damage_TwoPointStep()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob, wear: 10f));
        Assert.Empty(d.Update(Snap(job: Job(), gp: OnJob, wear: 11.5f), t.AddSeconds(1)));
        var e = d.Update(Snap(job: Job(), gp: OnJob, wear: 12.1f), t.AddSeconds(2));
        Assert.Equal(new[] { EventKind.Damage }, Kinds(e));
        Assert.Equal("12%", e[0].Facts["trailer_wear"]);
        Assert.Empty(d.Update(Snap(job: Job(), gp: OnJob, wear: 13f), t.AddSeconds(3)));
    }

    [Fact]
    public void LowFuel_OncePerTank()
    {
        var d = New();
        var t = Warm(d, () => Snap(fuel: 200f));
        int i = 0;
        List<DispatchEvent> Fuel(float l) => d.Update(Snap(fuel: l), t.AddSeconds(++i)).ToList();

        Assert.Empty(Fuel(150f));
        var e = Fuel(56f);   // 14%
        Assert.Equal(EventKind.LowFuel, Assert.Single(e).Kind);
        Assert.Equal("14%", e[0].Facts["fuel_pct"]);
        Assert.Equal("800 km", e[0].Facts["range"]);
        Assert.Empty(Fuel(40f));
        Assert.Empty(Fuel(120f)); // 30%: not above 0.30
        Assert.Empty(Fuel(200f)); // re-armed
        Assert.Single(Fuel(40f));
    }

    [Fact]
    public void NearlyThere_OncePerJob_UsesMilesInAts()
    {
        var d = New("mi");
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob, nav: 40f));
        Assert.Empty(d.Update(Snap(job: Job(), gp: OnJob, nav: 30f), t.AddSeconds(1)));
        var e = d.Update(Snap(job: Job(), gp: OnJob, nav: 14.5f), t.AddSeconds(2));
        Assert.Equal(new[] { EventKind.NearlyThere }, Kinds(e));
        Assert.Equal("9 mi", e[0].Facts["distance"]);
        Assert.Empty(d.Update(Snap(job: Job(), gp: OnJob, nav: 10f), t.AddSeconds(3)));

        var other = Job(to: "Las Vegas");
        var e2 = d.Update(Snap(job: other, gp: OnJob, nav: 14f), t.AddSeconds(4));
        Assert.Contains(EventKind.NearlyThere, Kinds(e2));
    }

    [Fact]
    public void NearlyThere_UnknownDistanceNeverFires()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob, nav: 0f));
        Assert.Empty(d.Update(Snap(job: Job(), gp: OnJob, nav: 0f), t.AddSeconds(1)));
    }

    [Fact]
    public void StoppedLong_After20Minutes_NotNearDestination()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob, nav: 50f));
        var all = new List<(int min, DispatchEvent e)>();
        for (int m = 1; m <= 25; m++)
            foreach (var e in d.Update(Snap(job: Job(), gp: OnJob, nav: 50f), t.AddMinutes(m)))
                all.Add((m, e));
        var stopped = Assert.Single(all, x => x.e.Kind == EventKind.StoppedLong);
        Assert.InRange(stopped.min, 20, 21);

        // Near the destination it never fires; an unknown distance (0) counts as not near.
        var near = New();
        var t2 = Warm(near, () => Snap(job: Job(), gp: OnJob, nav: 1.5f));
        for (int m = 1; m <= 30; m++)
            Assert.DoesNotContain(EventKind.StoppedLong, Kinds(near.Update(Snap(job: Job(), gp: OnJob, nav: 1.5f), t2.AddMinutes(m))));

        var unknown = New();
        var t3 = Warm(unknown, () => Snap(job: Job(), gp: OnJob, nav: 0f));
        var fired = false;
        for (int m = 1; m <= 25; m++)
            fired |= Kinds(unknown.Update(Snap(job: Job(), gp: OnJob, nav: 0f), t3.AddMinutes(m))).Contains(EventKind.StoppedLong);
        Assert.True(fired);
    }

    [Fact]
    public void CheckIn_Between60And90DrivingMinutes()
    {
        var d = New(seed: 1);
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob, speed: 80f, nav: 900f));
        int? first = null;
        for (int m = 1; m <= 120 && first is null; m++)
            if (Kinds(d.Update(Snap(job: Job(), gp: OnJob, speed: 80f, nav: 900f), t.AddMinutes(m))).Contains(EventKind.CheckIn))
                first = m;
        Assert.NotNull(first);
        Assert.InRange(first!.Value, 60, 90);
    }

    [Fact]
    public void RestSoon_OnceThenRearmsAbove120()
    {
        var d = New();
        var t = Warm(d, () => Snap(rest: 300f));
        int i = 0;
        List<EventKind> Rest(float r) => Kinds(d.Update(Snap(rest: r), t.AddSeconds(++i)));
        Assert.Empty(Rest(-1f));
        Assert.Equal(new[] { EventKind.RestSoon }, Rest(55f));
        Assert.Empty(Rest(40f));
        Assert.Empty(Rest(100f));
        Assert.Empty(Rest(130f));
        Assert.Equal(new[] { EventKind.RestSoon }, Rest(50f));
    }

    [Fact]
    public void Chatter_FiresBetween10And20RealMinutes()
    {
        var d = New(seed: 3);
        var t = Warm(d, () => Snap());
        int? first = null;
        for (int m = 1; m <= 30 && first is null; m++)
            if (Kinds(d.Update(Snap(), t.AddMinutes(m))).Contains(EventKind.Chatter)) first = m;
        Assert.NotNull(first);
        Assert.InRange(first!.Value, 10, 21);
    }

    [Fact]
    public void Paused_FiresEdgeEventsOnly_AndNotAgainOnResume()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob));
        var flags = OnJob with { Delivered = true, Fined = true, FineAmount = 500, FineOffence = "speeding" };
        var e = d.Update(Snap(paused: true, job: Job(), gp: flags, fuel: 10f, rest: 10f), t.AddMinutes(30));
        Assert.Equal(new[] { EventKind.Delivered, EventKind.Fined }, Kinds(e));   // no low fuel or rest while paused
        Assert.Empty(d.Update(Snap(paused: true, job: Job(), gp: flags, fuel: 10f, rest: 10f), t.AddMinutes(31)));
        var resumed = Kinds(d.Update(Snap(job: Job(), gp: flags, fuel: 10f, rest: 10f), t.AddMinutes(32)));
        Assert.DoesNotContain(EventKind.Delivered, resumed);
        Assert.DoesNotContain(EventKind.Fined, resumed);
        Assert.Contains(EventKind.LowFuel, resumed);
    }

    [Fact]
    public void StartWhilePaused_WithRunningJob_NoJobTakenOrLoadedOnResume()
    {
        var d = New();
        var all = new List<EventKind>();
        for (int i = 0; i < 3; i++)
            all.AddRange(Kinds(d.Update(Snap(paused: true, job: Job(), gp: OnJob), T0.AddSeconds(i))));
        for (int i = 3; i < 5; i++)
            all.AddRange(Kinds(d.Update(Snap(job: Job(), gp: OnJob), T0.AddSeconds(i))));
        all.AddRange(Kinds(d.Update(Snap(job: Job(), gp: OnJob), T0.AddSeconds(5))));
        Assert.DoesNotContain(EventKind.JobTaken, all);
        Assert.DoesNotContain(EventKind.Loaded, all);
    }

    [Fact]
    public void Paused_AtBaseline_OnlyBaselines()
    {
        var d = New();
        var flags = OnJob with { Delivered = true };
        Assert.Empty(d.Update(Snap(paused: true, job: Job(), gp: flags), T0));
        Assert.Empty(d.Update(Snap(job: Job(), gp: flags), T0.AddSeconds(1)));
        Assert.Empty(d.Update(Snap(job: Job(), gp: flags), T0.AddSeconds(2)));
    }

    [Fact]
    public void Fined_CarriesFineAndOffence()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob));
        var e = d.Update(Snap(job: Job(), gp: OnJob with { Fined = true, FineAmount = 500, FineOffence = "Speeding_Camera" }), t.AddSeconds(1));
        var fined = Assert.Single(e, x => x.Kind == EventKind.Fined);
        Assert.Equal("$500", fined.Facts["fine"]);
        Assert.Equal("speeding camera", fined.Facts["offence"]);
    }

    [Fact]
    public void Money_CarriesTheGamesCurrency()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob) with { Game = "ETS2" });
        var e = d.Update(Snap(job: Job(), gp: OnJob with { Cancelled = true, Penalty = 1200 }) with { Game = "ETS2" }, t.AddSeconds(1));
        Assert.Equal("€1,200", Assert.Single(e, x => x.Kind == EventKind.Cancelled).Facts["penalty"]);
    }

    [Fact]
    public void Refuelled_InMiles_AlsoGivesGallons()
    {
        var mi = New("mi");
        var t = Warm(mi, () => Snap());
        var e = mi.Update(Snap(gp: GameplayFlags.None with { RefuelPaid = true, RefuelLitres = 400f }), t.AddSeconds(1));
        var r = Assert.Single(e, x => x.Kind == EventKind.Refuelled);
        Assert.Equal("400", r.Facts["litres"]);
        Assert.Equal("106", r.Facts["gallons"]);

        var km = New("km");
        var t2 = Warm(km, () => Snap());
        var e2 = km.Update(Snap(gp: GameplayFlags.None with { RefuelPaid = true, RefuelLitres = 400f }), t2.AddSeconds(1));
        Assert.DoesNotContain("gallons", Assert.Single(e2, x => x.Kind == EventKind.Refuelled).Facts.Keys);
    }

    [Fact]
    public void DurationFormat_HoursAndMinutes()
    {
        var d = New("km");
        var t = Warm(d, () => Snap(job: Job(due: 400), gp: OnJob, eta: 100));
        var e = d.Update(Snap(job: Job(due: 100), gp: OnJob, eta: 230), t.AddSeconds(1));
        Assert.Equal("2 h 10 min", Assert.Single(e, x => x.Kind == EventKind.RunningLate).Facts["late_by"]);
    }

    [Fact]
    public void Loaded_OncePerJob_NotAgainOnReattach()
    {
        var d = New();
        var t = Warm(d, () => Snap());
        d.Update(Snap(job: Job(selected: true), trailer: false), t.AddSeconds(1));
        Assert.Equal(new[] { EventKind.Loaded }, Kinds(d.Update(Snap(job: Job(), gp: OnJob), t.AddSeconds(2))));
        Assert.Empty(d.Update(Snap(job: Job(), gp: OnJob, trailer: false), t.AddSeconds(3)));
        Assert.Empty(d.Update(Snap(job: Job(), gp: OnJob), t.AddSeconds(4)));
    }

    [Fact]
    public void LaterEvents_DoNotCarryOldJobFacts()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob, fuel: 300f));
        var done = OnJob with { Delivered = true, Revenue = 1 };
        var e = d.Update(Snap(job: Job(), gp: done), t.AddSeconds(1));
        Assert.Equal("Tub grinder", Assert.Single(e, x => x.Kind == EventKind.Delivered).Facts["cargo"]);

        // job gone, then a low fuel call and chatter hours later
        d.Update(Snap(fuel: 300f), t.AddSeconds(2));
        var low = Assert.Single(d.Update(Snap(fuel: 40f), t.AddSeconds(3)), x => x.Kind == EventKind.LowFuel);
        Assert.DoesNotContain("cargo", low.Facts.Keys);
        Assert.DoesNotContain("to", low.Facts.Keys);
        var later = d.Update(Snap(fuel: 40f), t.AddHours(3));
        var chat = Assert.Single(later, x => x.Kind == EventKind.Chatter);
        Assert.DoesNotContain("cargo", chat.Facts.Keys);
    }

    [Fact]
    public void Delivered_WhenJobAlreadyGone_StillCarriesJobFacts()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob));
        var e = d.Update(Snap(gp: GameplayFlags.None with { Delivered = true, Revenue = 5 }), t.AddSeconds(1));
        Assert.Equal("Los Angeles", Assert.Single(e, x => x.Kind == EventKind.Delivered).Facts["to"]);
    }

    [Fact]
    public void EdgeEvents_ComeBeforeLevelEvents()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob, fuel: 300f, rest: 300f));
        var flags = OnJob with { Delivered = true, Fined = true, FineAmount = 5, FineOffence = "x" };
        var e = d.Update(Snap(job: Job(), gp: flags, fuel: 40f, rest: 30f), t.AddSeconds(1));
        Assert.Equal(new[] { EventKind.Delivered, EventKind.Fined, EventKind.LowFuel, EventKind.RestSoon }, Kinds(e));
    }

    [Fact]
    public void Delivered_OneSnapshotAfterJobVanished_StillCarriesJobFacts()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob));
        Assert.Empty(d.Update(Snap(), t.AddSeconds(1)));
        var e = d.Update(Snap(gp: GameplayFlags.None with { Delivered = true, Revenue = 5 }), t.AddSeconds(2));
        var delivered = Assert.Single(e, x => x.Kind == EventKind.Delivered);
        Assert.Equal("Tub grinder", delivered.Facts["cargo"]);
        Assert.Equal("Los Angeles", delivered.Facts["to"]);
    }

    [Fact]
    public void JobFacts_ForgottenAfterGracePeriod()
    {
        var d = New();
        var t = Warm(d, () => Snap(job: Job(), gp: OnJob, fuel: 300f));
        for (int i = 1; i <= 10; i++) d.Update(Snap(fuel: 300f), t.AddSeconds(i));
        var low = Assert.Single(d.Update(Snap(fuel: 40f), t.AddSeconds(11)), x => x.Kind == EventKind.LowFuel);
        Assert.DoesNotContain("cargo", low.Facts.Keys);
    }

    static JobFacts IdJob(bool selected, string cargo, string from, string fromCo, string to, string toCo) =>
        new(cargo, 18000f, 1, 14200, from, fromCo, to, toCo, -1f, 600, selected,
            CargoId: "tub_grinder", FromCityId: "krakow", FromCompanyId: "tradeaux", ToCityId: "wroclaw", ToCompanyId: "sellgoods");

    [Fact]
    public void SelectedThenRunning_WithDifferentDisplayNames_SameIds_OneJobTakenOneLoaded()
    {
        var d = New();
        var t = Warm(d, () => Snap());
        var all = new List<EventKind>();
        // selectedJob: prettified ids; running job: the game's display names.
        all.AddRange(Kinds(d.Update(Snap(job: IdJob(true, "Tub grinder", "Krakow", "Tradeaux", "Wroclaw", "Sellgoods"), trailer: false), t.AddSeconds(1))));
        for (int i = 2; i <= 5; i++)
            all.AddRange(Kinds(d.Update(Snap(job: IdJob(false, "Tub Grinder", "Kraków", "Tradeaux Sp.", "Wrocław", "Sell Goods"), gp: OnJob), t.AddSeconds(i))));
        Assert.Equal(1, all.Count(k => k == EventKind.JobTaken));
        Assert.Equal(1, all.Count(k => k == EventKind.Loaded));
    }

    [Fact]
    public void OneNoJobGlitch_MidJob_NoSecondJobTakenOrNearlyThere()
    {
        var d = New();
        var t = Warm(d, () => Snap());
        var all = new List<EventKind>();
        int i = 0;
        all.AddRange(Kinds(d.Update(Snap(job: Job(selected: true), trailer: false), t.AddSeconds(++i))));
        all.AddRange(Kinds(d.Update(Snap(job: Job(), gp: OnJob, nav: 12f), t.AddSeconds(++i))));
        all.AddRange(Kinds(d.Update(Snap(), t.AddSeconds(++i))));                         // one glitch: no job, not on job
        for (int k = 0; k < 3; k++)
            all.AddRange(Kinds(d.Update(Snap(job: Job(), gp: OnJob, nav: 11f), t.AddSeconds(++i))));
        Assert.Equal(1, all.Count(k => k == EventKind.JobTaken));
        Assert.Equal(1, all.Count(k => k == EventKind.Loaded));
        Assert.Equal(1, all.Count(k => k == EventKind.NearlyThere));
    }

    [Fact]
    public void JobGoneForEightSnapshots_SameJobAgain_IsNewJob()
    {
        var d = New();
        var t = Warm(d, () => Snap());
        int i = 0;
        Assert.Contains(EventKind.JobTaken, Kinds(d.Update(Snap(job: Job(), gp: OnJob), t.AddSeconds(++i))));
        for (int k = 0; k < 8; k++) d.Update(Snap(), t.AddSeconds(++i));
        Assert.Contains(EventKind.JobTaken, Kinds(d.Update(Snap(job: Job(), gp: OnJob), t.AddSeconds(++i))));
    }
}

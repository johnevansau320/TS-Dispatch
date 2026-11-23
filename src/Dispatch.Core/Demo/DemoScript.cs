using Dispatch.Core.Events;
using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Demo;

/// <summary>
/// The scripted ATS job behind --demo and --snapshot, as a pure function of elapsed real time (about 3 minutes):
/// job taken (Phoenix to Los Angeles, heavy machinery, 18 t, $14,200), loaded, driving at 90 km/h, a $500 speeding fine,
/// nearly there, delivered (revenue $14,200, 1 % cargo damage). The game clock runs 2 game minutes per real second and
/// the script is far shorter than the check-in and chatter intervals, so neither happens.
/// </summary>
public static class DemoScript
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(180);

    /// <summary>The "driving" moment shown by --snapshot.</summary>
    public static readonly TimeSpan DrivingMoment = TimeSpan.FromSeconds(100);

    public const string Cargo = "Heavy machinery";
    public const int PlannedKm = 595;
    public const long Pay = 14_200;

    const float StartGameMin = 8 * 60;     // 08:00 on day 1
    const float DeadlineGameMin = 17 * 60; // due 17:00
    const float GameMinPerSecond = 2f;
    const float CruiseKmh = 90f;

    // Script times in seconds.
    const double TakenAt = 4, LoadedAt = 20, RollingAt = 26, FinedAt = 80, FineEndsAt = 84,
        NearlyThereAt = 140, ArrivedAt = 165, DeliveredAt = 170, GoneAt = 176;

    const float NearKm = 15f, ParkedKm = 0.3f;

    public static TelemetrySnapshot At(TimeSpan elapsed)
    {
        double t = Math.Clamp(elapsed.TotalSeconds, 0, Duration.TotalSeconds);
        float game = StartGameMin + (float)t * GameMinPerSecond;
        bool hasJob = t >= TakenAt && t < GoneAt;
        bool selected = t >= TakenAt && t < LoadedAt;
        bool onJob = t >= LoadedAt && t < GoneAt;
        bool fined = t >= FinedAt && t < FineEndsAt;
        bool delivered = t >= DeliveredAt && t < GoneAt;
        float distance = onJob ? DistanceKm(t) : -1f;

        var job = hasJob
            ? new JobFacts(Cargo, 18_000f, 1, Pay, "Phoenix", "Sunbelt Equipment", "Los Angeles", "Harbor Construction",
                selected ? -1f : DeadlineGameMin - game, PlannedKm, selected)
            : null;
        var gameplay = new GameplayFlags(onJob, delivered, false, delivered, fined, false, false, false, false,
            delivered ? Pay : 0, delivered ? 0.01f : 0f, 0, fined ? 500 : 0, fined ? "speeding" : "", 0f);

        return new TelemetrySnapshot(
            Connected: true, Paused: false, Game: "ATS", GameTimeMin: game,
            SpeedKmh: SpeedKmh(t), EngineOn: true, FuelL: 410f, FuelCapL: 568f, FuelRangeKm: 1200f,
            TrailerAttached: onJob, TrailerWearPct: 0.4f,
            NavDistanceKm: distance, NavEtaGameMin: distance > 0 ? distance / CruiseKmh * 60f : -1f,
            NextRestGameMin: 600f - (float)t * GameMinPerSecond, SpeedLimitKmh: 88, Job: job, Gameplay: gameplay);
    }

    static float DistanceKm(double t)
    {
        if (t < RollingAt) return PlannedKm;
        if (t < NearlyThereAt) return Lerp(PlannedKm, NearKm, (t - RollingAt) / (NearlyThereAt - RollingAt));
        if (t < ArrivedAt) return Lerp(NearKm, ParkedKm, (t - NearlyThereAt) / (ArrivedAt - NearlyThereAt));
        return ParkedKm;
    }

    static float SpeedKmh(double t)
    {
        if (t < RollingAt || t >= ArrivedAt) return 0f;
        if (t < NearlyThereAt) return CruiseKmh;
        return Lerp(50f, 5f, (t - NearlyThereAt) / (ArrivedAt - NearlyThereAt));
    }

    static float Lerp(float a, float b, double f) => (float)(a + (b - a) * Math.Clamp(f, 0, 1));

    /// <summary>A synthetic event of <paramref name="kind"/> for the given snapshot (--event): the job's facts only, so the
    /// built-in lines use their fact-free variants where a kind needs more.</summary>
    public static DispatchEvent EventFor(EventKind kind, TelemetrySnapshot s, DateTime realNow)
    {
        var facts = new Dictionary<string, string>();
        if (s.Job is { } j)
        {
            facts["cargo"] = j.Cargo;
            facts["from"] = j.FromCity;
            facts["to"] = j.ToCity;
            facts["to_company"] = j.ToCompany;
        }
        return new DispatchEvent(kind, realNow, s, facts, s.Job);
    }
}

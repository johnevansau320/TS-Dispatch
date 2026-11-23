namespace Dispatch.Core.Telemetry;

/// <summary>The job the driver has taken. Selected = taken but not picked up yet.
/// The *Id members are the game's ids (empty when the server does not give them); <see cref="Key"/> is built from them.</summary>
public sealed record JobFacts(
    string Cargo, float MassKg, int Units, long Income,
    string FromCity, string FromCompany, string ToCity, string ToCompany,
    float RemainingGameMin /* game minutes left to the deadline (job.remainingTime), -1 unknown */, int PlannedKm, bool Selected,
    string CargoId = "", string FromCityId = "", string FromCompanyId = "", string ToCityId = "", string ToCompanyId = "")
{
    /// <summary>Identity of the job. From the ids, so the taken (selectedJob, ids only) and the running job
    /// (display names such as "Kraków") give the same key; from the display names only when there are no ids.</summary>
    public string Key =>
        FromCityId.Length > 0 || ToCityId.Length > 0 || CargoId.Length > 0
            ? $"{FromCityId}|{FromCompanyId}|{ToCityId}|{ToCompanyId}|{CargoId}".ToLowerInvariant()
            : $"{FromCity}|{ToCity}|{Cargo}";
}

public sealed record GameplayFlags(
    bool OnJob, bool Delivered, bool Cancelled, bool Finished, bool Fined, bool Refuel, bool RefuelPaid, bool Ferry, bool Train,
    long Revenue, float CargoDamage, long Penalty, long FineAmount, string FineOffence, float RefuelLitres)
{
    public static readonly GameplayFlags None = new(false, false, false, false, false, false, false, false, false, 0, 0f, 0, 0, "", 0f);
}

public sealed record TelemetrySnapshot(
    bool Connected, bool Paused,
    string Game /* "ATS" | "ETS2" | "" */,
    float GameTimeMin /* minutes since day 1 00:00, -1 unknown */,
    float SpeedKmh, bool EngineOn, float FuelL, float FuelCapL, float FuelRangeKm,
    bool TrailerAttached,
    float TrailerWearPct /* max of chassis, wheels, body; 0-100 */,
    float NavDistanceKm /* -1 unknown */,
    float NavEtaGameMin /* -1 unknown */,
    float NextRestGameMin /* -1 unknown */,
    int SpeedLimitKmh, JobFacts? Job, GameplayFlags Gameplay,
    string TruckMake = "", string TruckModel = "", bool LowBeam = false, bool Wipers = false)
{
    public static TelemetrySnapshot Offline { get; } =
        new(false, false, "", -1f, 0f, false, 0f, 0f, 0f, false, 0f, -1f, -1f, -1f, 0, null, GameplayFlags.None);
}

using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dispatch.Core.Telemetry;

/// <summary>Turns the TruckSim GPS telemetry server's JSON into a TelemetrySnapshot. Never throws.</summary>
public static class TelemetryParser
{
    static readonly Regex DurationRx = new(@"^\d{4}-\d{2}-(\d{2})T(\d{2}):(\d{2})", RegexOptions.Compiled);
    static readonly Regex ClockRx = new(@"^\d{4}-(\d{2})-(\d{2})T(\d{2}):(\d{2})", RegexOptions.Compiled);
    const string Unknown = "0001-01-01T00:00";

    /// <summary>"0001-01-01T05:20:00" (a duration encoded as a date) to minutes; all-zero or unparsable gives -1.</summary>
    public static float DurationMinutes(string t)
    {
        t ??= "";
        var m = DurationRx.Match(t);
        if (!m.Success || t.StartsWith(Unknown, StringComparison.Ordinal)) return -1f;
        return (int.Parse(m.Groups[1].Value) - 1) * 1440 + int.Parse(m.Groups[2].Value) * 60 + int.Parse(m.Groups[3].Value);
    }

    /// <summary>"0001-05-05T23:49:00" to minutes since 0001-01-01 00:00; all-zero or unparsable gives -1.</summary>
    public static float ClockMinutes(string t)
    {
        t ??= "";
        var m = ClockRx.Match(t);
        if (!m.Success || t.StartsWith(Unknown, StringComparison.Ordinal)) return -1f;
        int[] cum = { 0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334 };
        int mo = Math.Clamp(int.Parse(m.Groups[1].Value) - 1, 0, 11);
        return (cum[mo] + int.Parse(m.Groups[2].Value) - 1) * 1440 + int.Parse(m.Groups[3].Value) * 60 + int.Parse(m.Groups[4].Value);
    }

    /// <summary>"tub_grinder" to "Tub grinder".</summary>
    public static string SentenceCase(string id)
    {
        var s = id.Replace('_', ' ').Trim();
        return s.Length == 0 ? "" : char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <summary>"los_angeles" to "Los Angeles".</summary>
    public static string TitleCase(string id) =>
        string.Join(' ', id.Split(new[] { '_', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    static JsonElement? Obj(JsonElement? e, string name) =>
        e is JsonElement el && el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) ? v : null;

    static string Str(JsonElement? o, string key) =>
        Obj(o, key) is JsonElement e
            ? e.ValueKind == JsonValueKind.String ? (e.GetString() ?? "").Trim()
              : e.ValueKind == JsonValueKind.Number ? e.GetRawText() : ""
            : "";

    static double Num(JsonElement? o, string key) =>
        Obj(o, key) is JsonElement e && e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 0.0;

    /// <summary>With MultiDrop the game can report a coupled trailer as not attached. A real trailer (it has an id) whose
    /// position is within <see cref="CoupledMetres"/> of the truck's counts as attached: one that was really dropped is
    /// left behind as soon as the truck drives off.</summary>
    const double CoupledMetres = 20;

    static bool RidesWithTruck(JsonElement? trailer, JsonElement? truck)
    {
        if (Str(trailer, "id").Length == 0) return false;
        var tp = Obj(trailer, "placement"); var kp = Obj(truck, "placement");
        if (tp is null || kp is null) return false;
        double dx = Num(tp, "x") - Num(kp, "x"), dz = Num(tp, "z") - Num(kp, "z");
        return dx * dx + dz * dz <= CoupledMetres * CoupledMetres;
    }

    static bool Bool(JsonElement? o, string key) => Obj(o, key) is JsonElement e && e.ValueKind == JsonValueKind.True;

    public static TelemetrySnapshot Parse(string json)
    {
        try { return ParseCore(json); }
        catch (Exception) { return TelemetrySnapshot.Offline; }
    }

    static TelemetrySnapshot ParseCore(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return TelemetrySnapshot.Offline;
        JsonElement? root = doc.RootElement;

        var game = Obj(root, "game"); var truck = Obj(root, "truck");
        var nav = Obj(root, "navigation"); var job = Obj(root, "job"); var gp = Obj(root, "gameplay");

        bool attached = false; float wear = 0f;
        if (Obj(root, "trailers") is JsonElement ta && ta.ValueKind == JsonValueKind.Array && ta.GetArrayLength() > 0)
        {
            JsonElement? tr = ta[0];
            attached = Bool(tr, "attached") || RidesWithTruck(tr, truck);
            if (attached)
                wear = (float)(Math.Max(Num(tr, "wearChassis"), Math.Max(Num(tr, "wearWheels"), Num(tr, "wearBody"))) * 100);
        }

        string gameName = Str(game, "gameName");
        string g = gameName.Contains("ATS", StringComparison.OrdinalIgnoreCase) ? "ATS"
                 : gameName.Contains("ETS", StringComparison.OrdinalIgnoreCase) ? "ETS2" : "";

        JobFacts? facts = null;
        if (Str(job, "destinationCity").Length > 0 || Str(job, "destinationCityId").Length > 0)
        {
            facts = new JobFacts(
                Str(job, "cargo"), (float)Num(job, "cargoMass"), Math.Max(1, (int)Math.Round(Num(job, "unitCount"))), (long)Num(job, "income"),
                Str(job, "sourceCity"), Str(job, "sourceCompany"), Str(job, "destinationCity"), Str(job, "destinationCompany"),
                DurationMinutes(Str(job, "remainingTime")), (int)Math.Round(Num(job, "plannedDistanceKm")), false,
                Str(job, "cargoId"), Str(job, "sourceCityId"), Str(job, "sourceCompanyId"),
                Str(job, "destinationCityId"), Str(job, "destinationCompanyId"));
        }
        else if (Obj(root, "selectedJob") is JsonElement sj && sj.ValueKind == JsonValueKind.Object
                 && (Str(sj, "sourceCityId").Length > 0 || Str(sj, "destinationCityId").Length > 0))
        {
            facts = new JobFacts(
                SentenceCase(Str(sj, "cargoId")), 0f, Math.Max(1, (int)Math.Round(Num(sj, "unitCount"))), 0,
                TitleCase(Str(sj, "sourceCityId")), TitleCase(Str(sj, "sourceCompanyId")),
                TitleCase(Str(sj, "destinationCityId")), TitleCase(Str(sj, "destinationCompanyId")),
                -1f, (int)Math.Round(Num(sj, "plannedDistanceKm")), true,
                Str(sj, "cargoId"), Str(sj, "sourceCityId"), Str(sj, "sourceCompanyId"),
                Str(sj, "destinationCityId"), Str(sj, "destinationCompanyId"));
        }

        var delivered = Obj(gp, "jobDeliveredDetails"); var cancelled = Obj(gp, "jobCancelledDetails");
        var fined = Obj(gp, "finedDetails"); var refuel = Obj(gp, "refuelDetails");
        var flags = new GameplayFlags(
            Bool(gp, "onJob"), Bool(gp, "jobDelivered"), Bool(gp, "jobCancelled"), Bool(gp, "jobFinished"), Bool(gp, "fined"),
            Bool(gp, "refuel"), Bool(gp, "refuelPayed"), Bool(gp, "ferry"), Bool(gp, "train"),
            (long)Num(delivered, "revenue"), (float)Num(delivered, "cargoDamage"), (long)Num(cancelled, "penalty"),
            (long)Num(fined, "amount"), Str(fined, "offence"), (float)Num(refuel, "amount"));

        float navKm = Obj(nav, "estimatedDistance") is null ? -1f : (float)(Num(nav, "estimatedDistance") / 1000.0);
        return new TelemetrySnapshot(
            Bool(game, "connected"), Bool(game, "paused"), g, ClockMinutes(Str(game, "time")),
            (float)Num(truck, "speed"), Bool(truck, "engineOn"), (float)Num(truck, "fuel"), (float)Num(truck, "fuelCapacity"), (float)Num(truck, "fuelRange"),
            attached, wear, navKm,
            DurationMinutes(Str(nav, "estimatedTime")), DurationMinutes(Str(game, "nextRestStopTime")),
            (int)Math.Round(Num(nav, "speedLimit")), facts, flags,
            Str(truck, "make"), Str(truck, "model"), Bool(truck, "lightsBeamLowOn"), Bool(truck, "wipersOn"));
    }
}

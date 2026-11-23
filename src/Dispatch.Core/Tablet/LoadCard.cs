using System.Globalization;
using System.Text.Json.Serialization;
using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Tablet;

/// <summary>The load card as text: what the Windows window and the tablet both show. One place for the wording.
/// C# cannot have both a static From() and a From property (nor Distance()), so those two properties are
/// FromCity and DistanceLeft here; the JSON names stay "from" and "distance".</summary>
public sealed record LoadCard(
    string Cargo, string MassPay,
    [property: JsonPropertyName("from")] string FromCity,
    string To,
    double? Progress /* 0-1, null when the planned distance is unknown */,
    [property: JsonPropertyName("distance")] string DistanceLeft /* "" when not shown */,
    string Due /* "" when not shown */,
    string DueState /* "on time" | "tight" | "late" | "" */)
{
    const double KmToMi = 0.621371, KgToLb = 2.20462;

    public static LoadCard? From(TelemetrySnapshot s, string units)
    {
        var j = s.Job;
        if (j == null) return null;

        var parts = new List<string>();
        if (j.MassKg > 0) parts.Add(Mass(j.MassKg, units));
        if (j.Income > 0) parts.Add((s.Game == "ETS2" ? "€" : "$") + j.Income.ToString("N0", CultureInfo.InvariantCulture));
        string massPay = parts.Count > 0 ? string.Join(" · ", parts) : j.Selected ? "Not picked up yet" : "";

        double? progress = j.PlannedKm > 0
            ? s.NavDistanceKm > 0 ? Math.Clamp(1 - s.NavDistanceKm / j.PlannedKm, 0, 1) : 0
            : null;
        if (progress is { } pr && !double.IsFinite(pr)) progress = null;

        string distance = s.NavDistanceKm > 0 ? Distance(s.NavDistanceKm, units) + " left" : "";

        string due = "", dueState = "";
        if (j.RemainingGameMin >= 0)
        {
            due = s.GameTimeMin >= 0
                ? "Due " + Clock(s.GameTimeMin + j.RemainingGameMin)
                : "Due in " + Duration(j.RemainingGameMin);
            if (s.NavEtaGameMin >= 0)
            {
                float margin = j.RemainingGameMin - s.NavEtaGameMin;
                dueState = margin < 0 ? "late" : margin < 30 ? "tight" : "on time";
            }
        }

        return new LoadCard(
            string.IsNullOrWhiteSpace(j.Cargo) ? "Cargo" : j.Cargo, massPay,
            j.FromCity, j.ToCity, progress, distance, due, dueState);
    }

    /// <summary>Pounds for "mi" (no decimals), tonnes otherwise, like the prompt.</summary>
    public static string Mass(float kg, string units) =>
        units == "mi"
            ? Math.Round(kg * KgToLb).ToString("N0", CultureInfo.InvariantCulture) + " lb"
            : (kg / 1000f).ToString("0.#", CultureInfo.InvariantCulture) + " t";

    public static string Distance(float km, string units) =>
        units == "mi"
            ? Math.Round(km * KmToMi).ToString("N0", CultureInfo.InvariantCulture) + " mi"
            : Math.Round(km).ToString("N0", CultureInfo.InvariantCulture) + " km";

    /// <summary>Game minutes since day 1 00:00 as HH:mm.</summary>
    public static string Clock(float gameMin)
    {
        int m = ((int)Math.Round(gameMin) % 1440 + 1440) % 1440;
        return $"{m / 60:00}:{m % 60:00}";
    }

    public static string Duration(float minutes)
    {
        int total = (int)Math.Round(minutes);
        return total >= 60 ? $"{total / 60} h {total % 60:00} min" : $"{total} min";
    }
}

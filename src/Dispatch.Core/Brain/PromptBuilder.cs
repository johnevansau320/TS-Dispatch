using System.Globalization;
using System.Text;
using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Brain;

/// <summary>Builds the text sent to the model. Everything in the FACTS block comes from the snapshot.</summary>
public static class PromptBuilder
{
    const double KmToMi = 0.621371, KgToLb = 2.20462;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] Days = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };

    public static string System(Persona p, string driverName)
    {
        var driver = string.IsNullOrWhiteSpace(driverName) ? "driver" : driverName.Trim();
        var who = p.Name + (p.Region.Length > 0 ? " at " + p.Region : "");
        var place = p.Game == "ETS2"
            ? "Use British trucking phrasing and kilometres."
            : "Use American trucking phrasing and miles.";
        return
            $"You are {who}, a truck dispatcher on the company radio, talking to your driver {driver}. Your manner is {p.Manner}. " +
            $"Reply in one to three short sentences of plain speech. Address the driver by name and open like \"{driver}, dispatch.\" " +
            "Use only the facts in the FACTS block and what was said in the conversation. " +
            "You must never invent places, times, money, traffic, road works, customers or instructions. " +
            "If asked something the facts do not cover, say you will check or that you do not know. " +
            place + " " +
            "No emoji, no stage directions, no quotation marks, no lists. " +
            "For chatter requests you may make up other fictional fleet drivers and their loads, but never mention the driver's own job.";
    }

    public static string Facts(TelemetrySnapshot s, string units)
    {
        bool mi = units == "mi";
        var sb = new StringBuilder("FACTS\n");
        void Line(string k, string v) => sb.Append(k).Append(": ").Append(v).Append('\n');

        if (!string.IsNullOrEmpty(s.Game)) Line("game", s.Game);
        if (s.GameTimeMin >= 0)
        {
            int total = (int)s.GameTimeMin;
            int day = total / 1440, mins = total % 1440;
            Line("game clock", $"{Days[day % 7]} {mins / 60:00}:{mins % 60:00}");
        }
        Line("connection", !s.Connected ? "game not connected" : s.Paused ? "game paused" : "game running");

        var j = s.Job;
        if (j == null) Line("load", "no load");
        else
        {
            string cur = s.Game == "ETS2" ? "€" : "$";
            Line("cargo", j.Cargo);
            if (j.MassKg > 0)
                Line("mass", mi
                    ? Math.Round(j.MassKg * KgToLb).ToString("N0", Inv) + " lb"
                    : Math.Round(j.MassKg / 1000.0).ToString("N0", Inv) + " t");
            if (j.Units > 1) Line("units", j.Units.ToString(Inv));
            if (j.Income > 0) Line("pay", cur + j.Income.ToString("N0", Inv));
            Line("from", Place(j.FromCity, j.FromCompany));
            Line("to", Place(j.ToCity, j.ToCompany));
            Line("job state", j.Selected ? "taken, not yet picked up" : "on the road");
            if (s.NavDistanceKm > 0) Line("distance left", Dist(s.NavDistanceKm, mi));
            if (s.NavEtaGameMin >= 0) Line("ETA", Dur(s.NavEtaGameMin) + " from now (game time)");
            if (j.RemainingGameMin >= 0)
            {
                // RemainingGameMin is the game time left until the deadline (job.remainingTime), not a clock time.
                float left = j.RemainingGameMin;
                Line("deadline", Dur(left) + " left (game time)");
                if (s.NavEtaGameMin >= 0)
                {
                    float margin = left - s.NavEtaGameMin;
                    Line("timing", margin < 0 ? "late" : margin < 30 ? "tight" : "on time");
                }
            }
            Line("trailer attached", s.TrailerAttached ? "yes" : "no");
        }
        if (s.FuelCapL > 0) Line("fuel", Math.Round(s.FuelL / s.FuelCapL * 100).ToString(Inv) + "%");
        if (s.FuelRangeKm > 0) Line("range", Dist(s.FuelRangeKm, mi));
        if (s.NextRestGameMin >= 0) Line("next rest", "in " + Dur(s.NextRestGameMin));
        return sb.ToString().TrimEnd('\n');
    }

    public static string EventRequest(DispatchEvent e, string facts)
    {
        var sb = new StringBuilder();
        if (e.Kind == EventKind.Chatter)
        {
            sb.Append("Nothing has happened. Write a short one-way radio call from dispatch to a fictional fleet driver ")
              .Append("(make up a name or unit number and a made-up load). It is not an exchange and does not need a reply. ")
              .Append("Do not mention the player's own job or the driver you normally talk to.\n");
            return sb.ToString();
        }
        sb.Append(Describe(e.Kind)).Append('\n');
        foreach (var kv in e.Facts) sb.Append(kv.Key).Append(": ").Append(kv.Value).Append('\n');
        sb.Append('\n').Append(facts).Append("\n\nWrite the radio call.");
        return sb.ToString();
    }

    public static string DriverRequest(string heard, string facts) =>
        $"The driver said: \"{heard}\"\n\n{facts}\n\nAnswer on the radio.";

    public static string SummaryRequest(IReadOnlyList<RadioLine> jobLines, string facts)
    {
        var sb = new StringBuilder("The job is finished. Radio log for it:\n");
        foreach (var l in jobLines) sb.Append(l.Speaker).Append(": ").Append(l.Text).Append('\n');
        sb.Append('\n').Append(facts)
          .Append("\n\nWrite a plain summary in one or two sentences for dispatch's own memory: the cargo, the route, ")
          .Append("how it went, and anything the driver said worth remembering. This is not a radio call.");
        return sb.ToString();
    }

    static string Describe(EventKind k) => k switch
    {
        EventKind.JobTaken => "The driver just took a job.",
        EventKind.Loaded => "The driver just picked up the load.",
        EventKind.RunningTight => "The driver is running tight on the deadline.",
        EventKind.RunningLate => "The driver is now running late for the deadline.",
        EventKind.Damage => "The trailer has just taken damage.",
        EventKind.LowFuel => "The driver is low on fuel.",
        EventKind.NearlyThere => "The driver is nearly at the destination.",
        EventKind.Delivered => "The driver's job was just delivered.",
        EventKind.Cancelled => "The driver's job was just cancelled.",
        EventKind.Fined => "The driver was just fined.",
        EventKind.Refuelled => "The driver just refuelled.",
        EventKind.Ferry => "The driver just took a ferry.",
        EventKind.Train => "The driver just took a train.",
        EventKind.StoppedLong => "The driver has been stopped for a long while mid-job.",
        EventKind.CheckIn => "Time for a routine check-in with the driver.",
        EventKind.RestSoon => "The driver will need a rest soon.",
        EventKind.Connected => "The driver just started driving.",
        EventKind.Disconnected => "The driver just left the game.",
        _ => "Something happened."
    };

    static string Place(string city, string company) =>
        city.Length > 0 && company.Length > 0 ? $"{city} ({company})" : city.Length > 0 ? city : company;

    static string Dist(float km, bool mi) =>
        mi ? Math.Round(km * KmToMi).ToString("N0", Inv) + " mi" : Math.Round(km).ToString("N0", Inv) + " km";

    static string Dur(float minutes)
    {
        long t = (long)Math.Round(minutes), h = t / 60, m = t % 60;
        return h == 0 ? $"{m} min" : m == 0 ? $"{h} h" : $"{h} h {m} min";
    }
}

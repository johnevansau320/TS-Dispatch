using System.Text;
using System.Text.Json;
using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Cb;

/// <summary>What the model is told for CB chatter, and how its JSON answer is read.</summary>
public static class CbPrompt
{
    public const int MaxTextLength = 300;

    public static CbTags TagsFor(TelemetrySnapshot s)
    {
        string band = "day";
        if (s.GameTimeMin >= 0)
        {
            int m = (int)(s.GameTimeMin % 1440);
            band = m < 360 ? "night" : m < 720 ? "morning" : m < 1080 ? "day" : "evening";
        }
        return new CbTags(s.Game, band, s.Wipers, s.Job is { Selected: false });
    }

    const string Common =
        "You write short CB radio exchanges between made-up truck drivers, heard in the background by a driver playing a trucking game. " +
        "Every speaker uses an invented CB handle (never a real person's name). Each line is one or two short spoken sentences. " +
        "It is banter and company: never give the listening driver instructions or directions, never sound like a dispatcher or a GPS, " +
        "and never present traffic, police or road news as fact about the listener's road beyond casual talk. " +
        "Never mention a truck colour or which way the listener is heading; you do not know them. " +
        "Talk about the subject you are given; do not drift to coffee, rain or police unless that is the subject. " +
        "Start lines in varied ways, and invent new handles that sound different from each other. " +
        "No emoji, no stage directions, no sound effects in brackets, no narration. " +
        "Answer with only a JSON array, nothing before or after it: [{\"handle\":\"...\",\"text\":\"...\"}].";

    public static string System(string game) => game == "ETS2"
        ? "Setting: European roads, on a CB channel shared by lorry drivers from many countries, all speaking English, some with a " +
          "little of their own phrasing. Talk of tolls, ferries and the Channel crossing, lorry parks, weekend driving bans, " +
          "tachograph hours, border queues, weather, coffee and home. Use kilometres. A dry, understated, friendly style; " +
          "no American CB slang. " + Common
        : "Setting: American highways, a classic CB radio channel nineteen. American trucker CB slang is welcome but use it sparingly, " +
          "the way real drivers do: at most one or two terms in a whole burst, and many bursts need none. Terms you may draw on: " +
          "bears and smokeys, chicken coops, alligators, four-wheelers, hammer down, come on back, what's your twenty, back door, " +
          "front door, yardsticks, breaker one-nine. Do not end every burst with ten-four. Use miles. Warm, joking, laid-back. " + Common;

    /// <summary>The user turn: the scene, the recent lines, then what to write.</summary>
    /// <param name="topic">What a background burst is about (<see cref="CbTopics"/>); ignored for replies to the driver.</param>
    /// <param name="usedHandles">Handles heard recently, which new speakers must not reuse.</param>
    public static string Request(TelemetrySnapshot s, IReadOnlyList<CbLine> recent, string? driverSaid, bool callOut,
        string? topic = null, IReadOnlyCollection<string>? usedHandles = null)
    {
        bool reply = driverSaid != null;
        var t = TagsFor(s);
        var sb = new StringBuilder("SCENE\n");
        sb.Append("game: ").Append(s.Game).Append('\n');
        sb.Append("time of day: ").Append(t.TimeBand).Append('\n');
        sb.Append("listener's speed: ").Append(s.SpeedKmh < 5 ? "parked" : s.SpeedKmh < 50 ? "slow" : "cruising").Append('\n');
        if (s.Job is { Selected: false } j && j.FromCity.Length > 0 && j.ToCity.Length > 0)
            sb.Append("region: somewhere between ").Append(j.FromCity).Append(" and ").Append(j.ToCity).Append('\n');
        if (s.LowBeam) sb.Append("headlights are on\n");
        if (s.Wipers) sb.Append("it is raining (mention it only if it fits the subject)\n");
        bool truck = (callOut || driverSaid != null) && s.TruckMake.Length > 0;
        if (truck) sb.Append("listener's truck: ").Append(s.TruckMake).Append(s.TruckModel.Length > 0 ? " " + s.TruckModel : "").Append('\n');
        // the drivers on the channel talk like locals: miles in America, kilometres in Europe, whatever the player's own units
        sb.Append("units: ").Append(s.Game == "ETS2" ? "kilometres" : "miles").Append('\n');

        if (recent.Count > 0)
        {
            sb.Append(reply
                ? "\nRECENT ON THE CHANNEL (do not repeat these)\n"
                : "\nALREADY SAID ON THE CHANNEL. Start a new conversation: do not continue this, and do not reuse its subjects, phrases or jokes.\n");
            foreach (var l in recent) sb.Append(l.Handle).Append(": ").Append(l.Text).Append('\n');
        }
        var used = (usedHandles ?? Array.Empty<string>()).Where(h => h != "You").Distinct().ToList();
        if (used.Count > 0)
            sb.Append(reply ? "\nHandles already on the channel: " : "\nHandles already used (new speakers need different handles): ")
              .Append(string.Join(", ", used)).Append('\n');
        if (!reply && topic != null) sb.Append("\nSUBJECT: ").Append(topic).Append('\n');

        sb.Append('\n');
        if (driverSaid != null)
            sb.Append(driverSaid.Length == 0
                    ? "The listener just keyed up and said hello on the CB."
                    : "The listener just said on the CB: \"" + driverSaid + "\"")
              .Append(" Write 1 to 3 replies from drivers already on the channel (or new ones if nobody is), talking to the listener as \"driver\"")
              .Append(truck ? " or by their truck make" : "").Append(".");
        else if (callOut)
            sb.Append("Write a burst of 2 to 4 lines from 2 or 3 drivers in which one line calls out to the listener as \"the driver in the ")
              .Append(s.TruckMake).Append("\", friendly, with no instructions.");
        else
            sb.Append("Write a burst of 2 to 5 lines from 2 or 3 drivers chatting among themselves.");
        return sb.ToString();
    }

    /// <summary>The lines in the model's answer, or null when there are none usable.</summary>
    public static IReadOnlyList<CbLine>? Parse(string modelText, int maxLines)
    {
        if (string.IsNullOrEmpty(modelText)) return null;
        int a = modelText.IndexOf('['), b = modelText.LastIndexOf(']');
        if (a < 0 || b <= a) return null;
        try
        {
            using var doc = JsonDocument.Parse(modelText[a..(b + 1)]);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var list = new List<CbLine>();
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (list.Count >= maxLines) break;
                if (e.ValueKind != JsonValueKind.Object) continue;
                string h = e.TryGetProperty("handle", out var hv) && hv.ValueKind == JsonValueKind.String ? hv.GetString()!.Trim() : "";
                string x = e.TryGetProperty("text", out var tv) && tv.ValueKind == JsonValueKind.String ? tv.GetString()!.Trim() : "";
                if (h.Length == 0 || x.Length == 0) continue;
                if (x.Length > MaxTextLength) x = x[..MaxTextLength];
                list.Add(new CbLine(h, x));
            }
            return list.Count > 0 ? list : null;
        }
        catch (JsonException) { return null; }
    }
}

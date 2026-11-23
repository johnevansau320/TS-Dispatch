using System.Text.Encodings.Web;
using System.Text.Json;

namespace Dispatch.Core.Tablet;

/// <summary>One radio-log line for the tablet. Who is "dispatch" | "driver" | "chatter"; Time is local HH:mm.</summary>
public sealed record TabletLine(string Time, string Who, string Name, string Text);

/// <summary>Everything the tablet shows, as one JSON document (the /state body). Never carries cost or the API key.
/// Ptt is "idle" | "talking" | "speaking". Cb is true when CB chatter is switched on in Settings.</summary>
public sealed record TabletState(
    string Version, long Seq, string Driver, string Dispatcher, string Region, string Connection, string Game,
    LoadCard? Load, string Ptt, string Hold, string? Problem, IReadOnlyList<TabletLine> Log, bool Cb = false)
{
    public const int MaxLogLines = 60;

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string ToJson()
    {
        var log = Log.Count > MaxLogLines ? Log.Skip(Log.Count - MaxLogLines).ToList() : Log;
        return JsonSerializer.Serialize(this with { Log = log }, Options);
    }
}

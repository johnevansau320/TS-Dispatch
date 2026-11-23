namespace Dispatch.Core.Cb;

/// <summary>What each background burst is about, so the chatter keeps changing subject instead of circling the same few
/// (rain, coffee, bears). A topic is not picked again until <see cref="NoRepeat"/> others have been. Thread-safe.</summary>
public sealed class CbTopics
{
    public const int NoRepeat = 10;

    static readonly IReadOnlyList<string> Ats = new[]
    {
        "a favourite truck stop meal, or a terrible one", "family or a pet waiting back home", "somebody's bad parking job at the last truck stop",
        "a radio station or song that came on", "an old truck one of them used to drive", "a funny or difficult customer at a delivery",
        "the scenery on this stretch", "last night's ball game", "a breakdown story from years ago", "a four-wheeler doing something silly",
        "plans for their days off", "a new driver one of them is training", "the price of diesel", "a weird load one of them once hauled",
        "fishing or hunting", "a scale house or inspection story", "a bear (police) spotted somewhere, in passing", "a long wait at a shipper's dock",
        "sleeping in the bunk with a noisy reefer parked next door", "a wildlife sighting by the road", "their dog that rides along",
        "a road trip story from when they were a kid", "a mechanic who fixed or ruined something", "a small town diner they swear by",
        "the weather on their end", "how many miles they have left today", "an argument about which truck brand is best",
        "a joke one of them heard at the fuel desk", "a birthday or anniversary they are trying to get home for", "a gadget in the cab, like a new coffee maker",
        "getting lost once because of a bad GPS", "a rookie mistake one of them made backing in",
    };

    static readonly IReadOnlyList<string> Ets2 = new[]
    {
        "the food at a motorway services, good or bad", "family or a pet waiting back home", "a lorry parked badly across two bays",
        "a radio station or song that came on", "an old lorry one of them used to drive", "a difficult warehouse or forklift driver at a delivery",
        "the scenery on this stretch", "last night's football", "a breakdown story from years ago", "a car driver doing something silly",
        "plans for the weekend", "a new driver one of them is helping", "fuel prices in different countries", "a strange load one of them once carried",
        "learning a few words of another language", "a roadside check story", "the tachograph and running out of hours", "a long queue at a border or a ferry",
        "sleeping in the cab next to a noisy fridge unit", "a castle, lake or mountain they drove past", "a cat or dog that rides along",
        "a holiday they are saving for", "a mechanic who fixed or ruined something", "a small café they swear by",
        "the weather on their end", "how far they have left today", "an argument about which lorry brand is best",
        "a joke one of them heard at the fuel station", "a birthday they are trying to get home for", "a gadget in the cab, like a new coffee machine",
        "getting lost once because of the sat nav", "a narrow village street they should never have tried",
    };

    public static IReadOnlyList<string> For(string game) => game == "ETS2" ? Ets2 : Ats;

    readonly Random _rng;
    readonly object _gate = new();
    readonly Queue<string> _recent = new();

    public CbTopics(Random rng) { _rng = rng; }

    public string Next(string game)
    {
        lock (_gate)
        {
            var fresh = For(game).Where(t => !_recent.Contains(t)).ToList();
            var pick = fresh[_rng.Next(fresh.Count)];
            _recent.Enqueue(pick);
            while (_recent.Count > NoRepeat) _recent.Dequeue();
            return pick;
        }
    }
}

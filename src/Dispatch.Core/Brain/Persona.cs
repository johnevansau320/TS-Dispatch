using Dispatch.Core.Settings;

namespace Dispatch.Core.Brain;

/// <summary>The dispatcher's identity for one game. Game is "ATS" or "ETS2".</summary>
public sealed record Persona(string Name, string Region, string Manner, string Game)
{
    public static Persona For(AppSettings s, string game)
    {
        bool ets2 = game == "ETS2";
        var p = ets2 ? s.Ets2Dispatcher : s.AtsDispatcher;
        var name = string.IsNullOrWhiteSpace(p.Name) ? "Dispatch" : p.Name.Trim();
        var manner = string.IsNullOrWhiteSpace(p.Manner) ? "friendly" : p.Manner.Trim();
        return new Persona(name, (p.Region ?? "").Trim(), manner, ets2 ? "ETS2" : "ATS");
    }
}

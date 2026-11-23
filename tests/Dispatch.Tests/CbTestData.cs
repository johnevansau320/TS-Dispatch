using Dispatch.Core.Telemetry;

namespace Dispatch.Tests;

/// <summary>Snapshots for the CB tests.</summary>
public static class CbTestData
{
    public static TelemetrySnapshot Snap(string game = "ATS", float gameMin = 800, float speed = 90, bool paused = false,
        bool connected = true, string make = "", bool wipers = false, JobFacts? job = null) =>
        TelemetrySnapshot.Offline with
        {
            Connected = connected, Paused = paused, Game = game, GameTimeMin = gameMin, SpeedKmh = speed, EngineOn = true,
            Job = job, TruckMake = make, TruckModel = make.Length > 0 ? "FH16" : "", Wipers = wipers,
        };

    public static JobFacts Job(bool selected = false) =>
        new("Apples", 12000, 1, 5000, "Barstow", "Fresh Co", "Las Vegas", "Market", 300, 250, selected);
}

using Dispatch.Core.Events;
using Dispatch.Core.Settings;

namespace Dispatch.Core.Calls;

/// <summary>Which events the dispatcher may speak at each chat level, and how urgent they are.</summary>
public static class CallPolicy
{
    static readonly HashSet<EventKind> QuietSet = new()
    {
        EventKind.JobTaken, EventKind.Loaded, EventKind.RunningTight, EventKind.RunningLate, EventKind.Damage,
        EventKind.LowFuel, EventKind.NearlyThere, EventKind.Delivered, EventKind.Cancelled
    };

    static readonly HashSet<EventKind> NormalSet = new(QuietSet)
    {
        EventKind.Fined, EventKind.Refuelled, EventKind.Ferry, EventKind.Train, EventKind.StoppedLong,
        EventKind.CheckIn, EventKind.RestSoon
    };

    static readonly HashSet<EventKind> BusySet = new(NormalSet) { EventKind.Chatter };

    public static bool Allowed(EventKind k, ChatLevel level) => level switch
    {
        ChatLevel.Quiet => QuietSet.Contains(k),
        ChatLevel.Normal => NormalSet.Contains(k),
        ChatLevel.Busy => BusySet.Contains(k),
        _ => false
    };

    public static int Priority(EventKind k) => k switch
    {
        EventKind.Connected or EventKind.Disconnected => 0,
        EventKind.Delivered or EventKind.Cancelled => 100,
        EventKind.RunningLate => 90,
        EventKind.Damage => 85,
        EventKind.LowFuel => 80,
        EventKind.NearlyThere => 75,
        EventKind.JobTaken or EventKind.Loaded => 70,
        EventKind.Fined => 60,
        EventKind.RunningTight => 55,
        EventKind.Chatter => 10,
        _ => 30
    };

    /// <summary>How long a call may wait in the queue (game time running; the session does not count paused time).
    /// Delivered and Cancelled never expire: the end of a job is always reported.</summary>
    public static TimeSpan Expiry(EventKind k) =>
        k is EventKind.Delivered or EventKind.Cancelled ? TimeSpan.MaxValue
        : k == EventKind.Chatter ? TimeSpan.FromMinutes(1)
        : Priority(k) >= 55 ? TimeSpan.FromMinutes(10)
        : TimeSpan.FromMinutes(3);
}

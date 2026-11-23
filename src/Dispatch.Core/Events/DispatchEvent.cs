using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Events;

public enum EventKind
{
    JobTaken, Loaded, RunningTight, RunningLate, Damage, LowFuel, NearlyThere, Delivered, Cancelled, Fined,
    Refuelled, Ferry, Train, StoppedLong, CheckIn, RestSoon, Chatter, Connected, Disconnected
}

/// <summary>One thing worth telling the driver about. Facts are already formatted in the session's units.
/// Job is the job the facts are about (for Delivered/Cancelled it may be the job that just left the snapshot).</summary>
public sealed record DispatchEvent(
    EventKind Kind, DateTime RealTime, TelemetrySnapshot Snapshot, IReadOnlyDictionary<string, string> Facts,
    JobFacts? Job = null);

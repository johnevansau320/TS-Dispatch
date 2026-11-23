namespace Dispatch.Core.Session;

/// <summary>Real time for the session; the detector and the call queue are given the same values.</summary>
public interface IClock
{
    DateTime Now { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime Now => DateTime.UtcNow;
}

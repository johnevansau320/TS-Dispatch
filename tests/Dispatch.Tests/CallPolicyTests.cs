using Dispatch.Core.Calls;
using Dispatch.Core.Events;
using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;

namespace Dispatch.Tests;

public class CallPolicyTests
{
    static readonly DateTime T0 = new(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);

    static DispatchEvent Ev(EventKind k, DateTime? t = null) =>
        new(k, t ?? T0, TelemetrySnapshot.Offline, new Dictionary<string, string>());

    [Fact]
    public void Quiet_DropsCheckInAndFines()
    {
        Assert.False(CallPolicy.Allowed(EventKind.CheckIn, ChatLevel.Quiet));
        Assert.False(CallPolicy.Allowed(EventKind.Fined, ChatLevel.Quiet));
        Assert.True(CallPolicy.Allowed(EventKind.Delivered, ChatLevel.Quiet));
        Assert.True(CallPolicy.Allowed(EventKind.LowFuel, ChatLevel.Quiet));
    }

    [Fact]
    public void Busy_AllowsChatter() => Assert.True(CallPolicy.Allowed(EventKind.Chatter, ChatLevel.Busy));

    [Fact]
    public void Normal_DisallowsChatter()
    {
        Assert.False(CallPolicy.Allowed(EventKind.Chatter, ChatLevel.Normal));
        Assert.True(CallPolicy.Allowed(EventKind.CheckIn, ChatLevel.Normal));
        Assert.True(CallPolicy.Allowed(EventKind.Fined, ChatLevel.Normal));
    }

    [Fact]
    public void ConnectionEvents_NeverSpoken()
    {
        foreach (var l in Enum.GetValues<ChatLevel>())
        {
            Assert.False(CallPolicy.Allowed(EventKind.Connected, l));
            Assert.False(CallPolicy.Allowed(EventKind.Disconnected, l));
        }
        Assert.Equal(0, CallPolicy.Priority(EventKind.Connected));
    }

    [Fact]
    public void PriorityAndExpiry()
    {
        Assert.Equal(100, CallPolicy.Priority(EventKind.Delivered));
        Assert.Equal(55, CallPolicy.Priority(EventKind.RunningTight));
        Assert.Equal(30, CallPolicy.Priority(EventKind.CheckIn));
        Assert.Equal(10, CallPolicy.Priority(EventKind.Chatter));
        Assert.Equal(TimeSpan.FromMinutes(10), CallPolicy.Expiry(EventKind.RunningTight));
        Assert.Equal(TimeSpan.FromMinutes(3), CallPolicy.Expiry(EventKind.CheckIn));
        Assert.Equal(TimeSpan.FromMinutes(1), CallPolicy.Expiry(EventKind.Chatter));
        Assert.Equal(TimeSpan.MaxValue, CallPolicy.Expiry(EventKind.Delivered));
        Assert.Equal(TimeSpan.MaxValue, CallPolicy.Expiry(EventKind.Cancelled));
    }

    [Fact]
    public void Queue_HighestPriorityFirst()
    {
        var q = new CallQueue();
        q.Add(Ev(EventKind.CheckIn));
        q.Add(Ev(EventKind.Delivered));
        q.Add(Ev(EventKind.Damage));
        Assert.Equal(EventKind.Delivered, q.Next(T0)!.Kind);
        Assert.Equal(EventKind.Damage, q.Next(T0)!.Kind);
        Assert.Equal(EventKind.CheckIn, q.Next(T0)!.Kind);
        Assert.Null(q.Next(T0));
    }

    [Fact]
    public void Queue_OldestFirstWithinPriority()
    {
        var q = new CallQueue();
        q.Add(Ev(EventKind.JobTaken, T0.AddSeconds(5)));
        q.Add(Ev(EventKind.Loaded, T0));
        Assert.Equal(EventKind.Loaded, q.Next(T0.AddSeconds(10))!.Kind);
    }

    [Fact]
    public void Queue_DropsExpired()
    {
        var q = new CallQueue();
        q.Add(Ev(EventKind.CheckIn));
        Assert.Null(q.Next(T0.AddMinutes(4)));
        Assert.Equal(0, q.Count);
    }

    [Fact]
    public void Queue_OnePerKind()
    {
        var q = new CallQueue();
        q.Add(Ev(EventKind.LowFuel, T0));
        q.Add(Ev(EventKind.LowFuel, T0.AddSeconds(30)));
        Assert.Equal(1, q.Count);
        Assert.Equal(T0.AddSeconds(30), q.Next(T0.AddMinutes(1))!.RealTime);
    }
}

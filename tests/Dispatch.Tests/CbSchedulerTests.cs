using Dispatch.Core.Cb;
using Dispatch.Core.Settings;
using static Dispatch.Tests.CbTestData;

namespace Dispatch.Tests;

public class CbSchedulerTests
{
    static readonly DateTime T0 = new(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);

    static void Drive(CbScheduler s, DateTime from, TimeSpan length, float speed = 90, bool paused = false)
    {
        for (var t = TimeSpan.Zero; t <= length; t += TimeSpan.FromSeconds(1)) s.Observe(Snap(speed: speed, paused: paused), from + t);
    }

    [Theory]
    [InlineData(ChatLevel.Quiet, 8, 15)]
    [InlineData(ChatLevel.Normal, 3, 6)]
    [InlineData(ChatLevel.Busy, 1.5, 3)]
    public void Intervals(ChatLevel level, double min, double max)
    {
        var (lo, hi) = CbScheduler.Interval(level);
        Assert.Equal(TimeSpan.FromMinutes(min), lo);
        Assert.Equal(TimeSpan.FromMinutes(max), hi);
    }

    [Fact]
    public void Normal_DueBetweenThreeAndSixMinutesOfDriving()
    {
        for (int seed = 0; seed < 30; seed++)
        {
            var s = new CbScheduler(() => ChatLevel.Normal, new Random(seed));
            Drive(s, T0, TimeSpan.FromMinutes(3) - TimeSpan.FromSeconds(2));
            Assert.False(s.Due(T0 + TimeSpan.FromMinutes(3)));
            Drive(s, T0 + TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(1));
            Assert.True(s.Due(T0 + TimeSpan.FromMinutes(6)));
        }
    }

    [Fact]
    public void NotDue_WhilePaused()
    {
        var s = new CbScheduler(() => ChatLevel.Busy, new Random(1));
        Drive(s, T0, TimeSpan.FromMinutes(10), paused: true);
        Assert.False(s.Due(T0 + TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void NotDue_WhenDisconnected()
    {
        var s = new CbScheduler(() => ChatLevel.Busy, new Random(1));
        for (int i = 0; i <= 600; i++) s.Observe(Snap() with { Connected = false }, T0 + TimeSpan.FromSeconds(i));
        Assert.False(s.Due(T0 + TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void Parked_StopsCountingAfterTwoMinutes()
    {
        var s = new CbScheduler(() => ChatLevel.Normal, new Random(1));  // due after 3 to 6 minutes of counted time
        Drive(s, T0, TimeSpan.FromMinutes(30), speed: 0);
        Assert.False(s.Due(T0 + TimeSpan.FromMinutes(30)));            // only the first 2 parked minutes counted
        Drive(s, T0 + TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(4));
        Assert.True(s.Due(T0 + TimeSpan.FromMinutes(34)));
    }

    [Fact]
    public void Played_StartsANewInterval()
    {
        var s = new CbScheduler(() => ChatLevel.Normal, new Random(1));
        Drive(s, T0, TimeSpan.FromMinutes(7));
        Assert.True(s.Due(T0 + TimeSpan.FromMinutes(7)));
        s.Played(T0 + TimeSpan.FromMinutes(7));
        Assert.False(s.Due(T0 + TimeSpan.FromMinutes(7)));
    }

    [Fact]
    public void BlockedSixtySeconds_DropsTheBurst()
    {
        var s = new CbScheduler(() => ChatLevel.Normal, new Random(1));
        Drive(s, T0, TimeSpan.FromMinutes(7));
        var t = T0 + TimeSpan.FromMinutes(7);
        s.Blocked(t);
        s.Blocked(t + TimeSpan.FromSeconds(59));
        Assert.True(s.Due(t + TimeSpan.FromSeconds(59)));
        s.Blocked(t + TimeSpan.FromSeconds(60));
        Assert.False(s.Due(t + TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public void BlockedThenPlayed_ResetsTheBlockTimer()
    {
        var s = new CbScheduler(() => ChatLevel.Busy, new Random(1));
        Drive(s, T0, TimeSpan.FromMinutes(4));
        s.Blocked(T0 + TimeSpan.FromMinutes(4));
        s.Played(T0 + TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(30));
        Drive(s, T0 + TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(4));
        var t = T0 + TimeSpan.FromMinutes(9);
        s.Blocked(t);                                                   // a fresh block, not the old one
        Assert.True(s.Due(t + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void LevelChange_TakesEffectAtNextDraw()
    {
        var level = ChatLevel.Quiet;
        var s = new CbScheduler(() => level, new Random(1));
        level = ChatLevel.Busy;
        Drive(s, T0, TimeSpan.FromMinutes(4));
        Assert.False(s.Due(T0 + TimeSpan.FromMinutes(4)));              // still the Quiet interval (8+ minutes)
        Drive(s, T0 + TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(12));
        s.Played(T0 + TimeSpan.FromMinutes(16));
        Drive(s, T0 + TimeSpan.FromMinutes(16), TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(1));
        Assert.True(s.Due(T0 + TimeSpan.FromMinutes(19)));
    }
}

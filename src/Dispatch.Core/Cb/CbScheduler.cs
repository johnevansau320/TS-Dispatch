using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Cb;

/// <summary>When the next background burst is due. Counts only connected, unpaused time while moving (or parked under 2 minutes),
/// so a long stop or a paused game never piles up chatter. Not thread-safe: the session calls it under its own lock.</summary>
public sealed class CbScheduler
{
    static readonly TimeSpan ParkedLimit = TimeSpan.FromMinutes(2);
    static readonly TimeSpan BlockedLimit = TimeSpan.FromSeconds(60);
    const float MovingKmh = 5f;

    readonly Func<ChatLevel> _level;
    readonly Random _rng;
    TimeSpan _counted, _interval;
    DateTime? _lastSeen, _parkedSince, _blockedSince;

    public CbScheduler(Func<ChatLevel> level, Random rng)
    {
        _level = level; _rng = rng;
        _interval = Draw();
    }

    public static (TimeSpan Min, TimeSpan Max) Interval(ChatLevel l) => l switch
    {
        ChatLevel.Quiet => (TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(15)),
        ChatLevel.Busy => (TimeSpan.FromMinutes(1.5), TimeSpan.FromMinutes(3)),
        _ => (TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(6)),
    };

    TimeSpan Draw()
    {
        var (lo, hi) = Interval(_level());
        return lo + (hi - lo) * _rng.NextDouble();
    }

    public void Observe(TelemetrySnapshot s, DateTime now)
    {
        var since = _lastSeen;
        _lastSeen = now;
        if (!s.Connected || s.Paused) return;
        if (s.SpeedKmh >= MovingKmh) _parkedSince = null;
        else _parkedSince ??= since ?? now;
        if (since is not { } prev || now <= prev) return;
        var step = now - prev;
        if (_parkedSince is { } p)
        {
            // parked: only the part of this step before the 2-minute limit counts
            var limit = p + ParkedLimit;
            if (prev >= limit) return;
            if (now > limit) step = limit - prev;
        }
        _counted += step;
    }

    public bool Due(DateTime now) => _counted >= _interval;

    public void Played(DateTime now)
    {
        _counted = TimeSpan.Zero;
        _interval = Draw();
        _blockedSince = null;
    }

    /// <summary>The burst is due but may not be spoken now; after 60 s of this it is dropped.</summary>
    public void Blocked(DateTime now)
    {
        _blockedSince ??= now;
        if (now - _blockedSince.Value >= BlockedLimit) Played(now);
    }
}

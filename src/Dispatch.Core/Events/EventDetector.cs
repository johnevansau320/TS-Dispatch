using System.Globalization;
using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Events;

/// <summary>
/// Turns a stream of telemetry snapshots into dispatch events. One small private method per rule;
/// <see cref="Update"/> returns the events in the order the rules are declared.
/// </summary>
public sealed class EventDetector
{
    const double KmToMi = 0.621371, LitresToUsGallons = 0.264172;
    static readonly TimeSpan MaxDrivingStep = TimeSpan.FromMinutes(2);
    static readonly TimeSpan StoppedLongAfter = TimeSpan.FromMinutes(20);

    /// <summary>Edge and job-state events that the first two connected snapshots only baseline.</summary>
    static readonly HashSet<EventKind> BaselineSuppressed = new()
    {
        EventKind.JobTaken, EventKind.Loaded, EventKind.Delivered, EventKind.Cancelled, EventKind.Fined,
        EventKind.Refuelled, EventKind.Ferry, EventKind.Train
    };

    readonly Func<string> _units;
    readonly Random _rng;

    // Connection
    bool? _lastConnected;
    int _connectedSeen;               // processed connected snapshots since the last (re)connect
    DateTime? _lastRealNow;
    GameplayFlags _prevGameplay = GameplayFlags.None;
    JobFacts? _lastJob;               // only for Delivered/Cancelled arriving just after the job vanished
    int _noJobSnapshots;              // consecutive connected snapshots without a job
    /// <summary>A job must be missing for this many snapshots (about 2 s), or end with a Delivered/Cancelled
    /// edge, before it is forgotten, so a one-off glitch snapshot does not make it a "new" job.</summary>
    const int LastJobGraceSnapshots = 8;

    // Job identity / per-job state
    string? _knownJobKey;             // job already announced (or present at baseline)
    string? _scopeKey;                // job the per-job state below belongs to
    bool _prevLoaded;
    bool _loadedDone;                 // Loaded announced for the current job
    int _announcedTiming;             // 0 none, 1 tight, 2 late
    bool _nearlyThereDone;
    float? _wearBaseline;

    // Level triggers
    bool _lowFuelArmed = true;
    bool _restSoonArmed = true;

    // Real-time timers
    DateTime? _stopSince;
    bool _stopFired;
    TimeSpan _driving;
    double _checkInMin;
    DateTime? _chatterDue;

    public EventDetector(Func<string> units, Random rng)
    {
        _units = units;
        _rng = rng;
        _checkInMin = NextCheckInMinutes();
    }

    public IReadOnlyList<DispatchEvent> Update(TelemetrySnapshot s, DateTime realNow)
    {
        var events = new List<DispatchEvent>();
        bool changed = _lastConnected.HasValue && _lastConnected.Value != s.Connected;
        _lastConnected = s.Connected;

        if (!s.Connected)
        {
            ResetConnection();
            if (changed) events.Add(Make(EventKind.Disconnected, s, realNow));
            return events;
        }
        if (changed) events.Add(Make(EventKind.Connected, s, realNow));

        // Only running (unpaused) snapshots complete the baseline: the paused branch skips the job rules,
        // so a job already running when the app starts must be baselined by the first unpaused snapshots.
        bool baseline = _connectedSeen < 2;
        if (s.Job != null) _lastJob = s.Job;

        if (s.Paused)
        {
            // The game's own edges (a delivery on the paused results screen, a fine, a ferry) still count;
            // level and timer rules wait for the game to run again.
            _lastRealNow = null; _stopSince = null; _chatterDue = null;
            var edges = new List<DispatchEvent>();
            EdgeEvents(s, realNow, edges);
            _prevGameplay = s.Gameplay;
            if (!baseline) events.AddRange(edges);
            return events;
        }
        _connectedSeen++;

        UpdateScope(s, JobEnded(s));
        var found = new List<DispatchEvent>();
        EdgeEvents(s, realNow, found);
        JobTaken(s, realNow, found);
        Loaded(s, realNow, found);
        Timing(s, realNow, found);
        Damage(s, realNow, found);
        LowFuel(s, realNow, found);
        NearlyThere(s, realNow, found);
        StoppedLong(s, realNow, found);
        CheckIn(s, realNow, found);
        RestSoon(s, realNow, found);
        Chatter(s, realNow, found);

        _prevGameplay = s.Gameplay;
        _lastRealNow = realNow;
        ExpireLastJob(s);
        events.AddRange(baseline ? found.Where(e => !BaselineSuppressed.Contains(e.Kind)) : found);
        return events;
    }

    // ---- connection / scope bookkeeping ----

    void ResetConnection()
    {
        _connectedSeen = 0;
        _lastRealNow = null; _stopSince = null; _chatterDue = null;
        _prevGameplay = GameplayFlags.None;
        _prevLoaded = false;
    }

    static string? JobKey(JobFacts? j) => j?.Key;

    /// <summary>A Delivered or Cancelled edge in this snapshot.</summary>
    bool JobEnded(TelemetrySnapshot s) =>
        (s.Gameplay.Delivered && !_prevGameplay.Delivered) || (s.Gameplay.Cancelled && !_prevGameplay.Cancelled);

    /// <summary>Per-job state (timing, nearly there, damage baseline) resets when the job changes. A missing job
    /// only counts as a change after <see cref="LastJobGraceSnapshots"/> snapshots in a row, or on a job-ended edge.</summary>
    void UpdateScope(TelemetrySnapshot s, bool jobEnded)
    {
        var key = JobKey(s.Job);
        if (key == _scopeKey) return;
        if (key == null && !jobEnded && _noJobSnapshots + 1 < LastJobGraceSnapshots) return;
        _scopeKey = key;
        _announcedTiming = 0;
        _nearlyThereDone = false;
        _loadedDone = false;
        _wearBaseline = null;
        _driving = TimeSpan.Zero;
        _checkInMin = NextCheckInMinutes();
        if (key == null) _knownJobKey = null;
    }

    /// <summary>Drops the remembered job after a short grace period without a job (about 2 s of snapshots).</summary>
    void ExpireLastJob(TelemetrySnapshot s)
    {
        if (s.Job != null) { _noJobSnapshots = 0; return; }
        if (++_noJobSnapshots >= LastJobGraceSnapshots) _lastJob = null;
    }

    // ---- rules, in output order ----

    void JobTaken(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        var key = JobKey(s.Job);
        if (key == null || !(s.Job!.Selected || s.Gameplay.OnJob) || key == _knownJobKey) return;
        _knownJobKey = key;
        found.Add(Make(EventKind.JobTaken, s, now));
    }

    void Loaded(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        bool loaded = s.Gameplay.OnJob && s.TrailerAttached;
        if (loaded && !_prevLoaded && !_loadedDone)
        {
            _loadedDone = true;
            found.Add(Make(EventKind.Loaded, s, now));
        }
        _prevLoaded = loaded;
    }

    void Timing(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        if (s.Job == null || !s.Gameplay.OnJob || s.Job.RemainingGameMin < 0 || s.NavEtaGameMin < 0) return;
        float margin = s.Job.RemainingGameMin - s.NavEtaGameMin;
        if (margin >= 60) { _announcedTiming = 0; return; }

        if (margin < 0 && _announcedTiming < 2)
        {
            _announcedTiming = 2;
            found.Add(Make(EventKind.RunningLate, s, now, ("late_by", Duration(-margin))));
        }
        else if (margin >= 0 && margin < 30 && _announcedTiming < 1)
        {
            _announcedTiming = 1;
            found.Add(Make(EventKind.RunningTight, s, now, ("margin", Duration(margin))));
        }
    }

    void Damage(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        if (!s.TrailerAttached) { _wearBaseline = null; return; }
        if (_wearBaseline == null || s.TrailerWearPct < _wearBaseline) { _wearBaseline = s.TrailerWearPct; return; }
        if (s.TrailerWearPct - _wearBaseline < 2f) return;
        _wearBaseline = s.TrailerWearPct;
        found.Add(Make(EventKind.Damage, s, now, ("trailer_wear", Percent(s.TrailerWearPct))));
    }

    void LowFuel(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        if (s.FuelCapL <= 0) return;
        float ratio = s.FuelL / s.FuelCapL;
        if (ratio > 0.30f) _lowFuelArmed = true;
        if (ratio > 0.15f || !_lowFuelArmed) return;
        _lowFuelArmed = false;
        found.Add(Make(EventKind.LowFuel, s, now,
            ("fuel_pct", Percent(ratio * 100f)), ("range", Distance(s.FuelRangeKm))));
    }

    void NearlyThere(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        if (_nearlyThereDone || s.Job == null || !s.Gameplay.OnJob) return;
        if (s.NavDistanceKm <= 0 || s.NavDistanceKm > 15f) return;   // <= 0 means no route
        _nearlyThereDone = true;
        found.Add(Make(EventKind.NearlyThere, s, now, ("distance", Distance(s.NavDistanceKm))));
    }

    void EdgeEvents(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        var g = s.Gameplay;
        var p = _prevGameplay;
        bool usedLastJob = false;
        if (g.Delivered && !p.Delivered)
        {
            usedLastJob = true;
            found.Add(Make(EventKind.Delivered, s, now, s.Job ?? _lastJob,
                ("revenue", Money(g.Revenue, s.Game)), ("cargo_damage", Percent(g.CargoDamage * 100f))));
        }
        if (g.Cancelled && !p.Cancelled)
        {
            usedLastJob = true;
            found.Add(Make(EventKind.Cancelled, s, now, s.Job ?? _lastJob, ("penalty", Money(g.Penalty, s.Game))));
        }
        if (g.Fined && !p.Fined)
            found.Add(Make(EventKind.Fined, s, now,
                ("fine", Money(g.FineAmount, s.Game)),
                ("offence", (g.FineOffence ?? "").Replace('_', ' ').ToLowerInvariant())));
        if (g.RefuelPaid && !p.RefuelPaid)
            found.Add(_units() == "mi"
                ? Make(EventKind.Refuelled, s, now, ("litres", Whole(g.RefuelLitres)), ("gallons", Whole(g.RefuelLitres * LitresToUsGallons)))
                : Make(EventKind.Refuelled, s, now, ("litres", Whole(g.RefuelLitres))));
        if (g.Ferry && !p.Ferry) found.Add(Make(EventKind.Ferry, s, now));
        if (g.Train && !p.Train) found.Add(Make(EventKind.Train, s, now));
        if (usedLastJob && s.Job == null) _lastJob = null;   // the late edge has been served
    }

    void StoppedLong(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        bool stopped = s.Gameplay.OnJob && s.EngineOn && s.SpeedKmh < 1f;
        if (!stopped) { _stopSince = null; _stopFired = false; return; }
        _stopSince ??= now;
        if (_stopFired || now - _stopSince.Value < StoppedLongAfter) return;
        if (s.NavDistanceKm > 0 && s.NavDistanceKm <= 2f) return;   // unknown (<= 0) counts as not near
        _stopFired = true;
        found.Add(Make(EventKind.StoppedLong, s, now));
    }

    void CheckIn(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        if (!s.Gameplay.OnJob) return;
        if (s.SpeedKmh > 5f && _lastRealNow != null)
        {
            var step = now - _lastRealNow.Value;
            if (step > MaxDrivingStep) step = MaxDrivingStep;
            if (step > TimeSpan.Zero) _driving += step;
        }
        if (_driving.TotalMinutes < _checkInMin) return;
        _driving = TimeSpan.Zero;
        _checkInMin = NextCheckInMinutes();
        found.Add(Make(EventKind.CheckIn, s, now));
    }

    void RestSoon(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        if (s.NextRestGameMin < 0) return;   // unknown
        if (s.NextRestGameMin > 120f) _restSoonArmed = true;
        if (s.NextRestGameMin >= 60f || !_restSoonArmed) return;
        _restSoonArmed = false;
        found.Add(Make(EventKind.RestSoon, s, now, ("rest_in", Duration(s.NextRestGameMin))));
    }

    void Chatter(TelemetrySnapshot s, DateTime now, List<DispatchEvent> found)
    {
        _chatterDue ??= now + NextChatterInterval();
        if (now < _chatterDue.Value) return;
        _chatterDue = now + NextChatterInterval();
        found.Add(Make(EventKind.Chatter, s, now));
    }

    // ---- random intervals ----

    double NextCheckInMinutes() => 60 + _rng.NextDouble() * 30;
    TimeSpan NextChatterInterval() => TimeSpan.FromMinutes(10 + _rng.NextDouble() * 10);

    // ---- facts and formatting ----

    DispatchEvent Make(EventKind kind, TelemetrySnapshot s, DateTime now, params (string Key, string Value)[] extra) =>
        Make(kind, s, now, s.Job, extra);

    /// <summary>Job facts come from <paramref name="job"/>; only Delivered/Cancelled may pass the just-ended job.</summary>
    DispatchEvent Make(EventKind kind, TelemetrySnapshot s, DateTime now, JobFacts? job, params (string Key, string Value)[] extra)
    {
        var facts = new Dictionary<string, string>();
        if (job != null)
        {
            facts["cargo"] = job.Cargo;
            facts["from"] = job.FromCity;
            facts["to"] = job.ToCity;
            facts["to_company"] = job.ToCompany;
        }
        foreach (var (k, v) in extra) facts[k] = v;
        return new DispatchEvent(kind, now, s, facts, job);
    }

    static string Whole(double v) =>
        ((long)Math.Round(v, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);

    /// <summary>"$14,200" in ATS, "€14,200" in ETS2 (no symbol when the game is unknown).</summary>
    static string Money(long v, string game) =>
        (game == "ETS2" ? "€" : game == "ATS" ? "$" : "") + v.ToString("N0", CultureInfo.InvariantCulture);

    static string Percent(float v) => Whole(v) + "%";

    string Distance(float km) =>
        _units() == "mi" ? Whole(km * KmToMi) + " mi" : Whole(km) + " km";

    static string Duration(float minutes)
    {
        long total = (long)Math.Round(minutes, MidpointRounding.AwayFromZero);
        long h = total / 60, m = total % 60;
        if (h == 0) return $"{m} min";
        return m == 0 ? $"{h} h" : $"{h} h {m} min";
    }
}

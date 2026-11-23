using Dispatch.Core.Brain;
using Dispatch.Core.Calls;
using Dispatch.Core.Cb;
using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Session;

/// <summary>
/// Wires telemetry, the event detector, the call queue, the brain, speech out, push to talk and speech to text together.
/// <see cref="OnTelemetry"/>, <see cref="OnPtt"/> and <see cref="PumpAsync"/> may be called from different threads.
/// The detector is built by the caller; give it <c>() => session.Units</c> so distances follow the session's units.
/// </summary>
public sealed class DispatchSession
{
    public const string SttNotReadyProblem = "Speech to text is not ready (download the speech model in Settings)";
    public const string NoMicrophoneProblem = "No microphone";
    public const string MicrophoneFailedProblem = "Microphone could not be opened";

    static readonly TimeSpan MinPress = TimeSpan.FromSeconds(0.5);
    /// <summary>Recordings quieter than this (RMS, full scale 1.0) are silence: Whisper turns near-silence into "Thank you."</summary>
    public const float SilenceRms = 0.005f;
    static readonly TimeSpan PumpInterval = TimeSpan.FromMilliseconds(100);

    readonly AppSettings _settings;
    readonly EventDetector _detector;
    readonly CallQueue _queue;
    readonly DispatcherBrain _brain;
    readonly ISpeaker _speaker;
    readonly ITranscriber _transcriber;
    readonly Func<IRecorder> _recorderFactory;
    readonly IClock _clock;

    readonly object _gate = new();              // detector, queue and the flags below
    readonly object _pttGate = new();           // serialises OnPtt (recorder start/stop)
    readonly SemaphoreSlim _brainGate = new(1, 1); // one logging brain call at a time, so the new log lines are exactly ours
    readonly object _stateGate = new();

    volatile TelemetrySnapshot _last = TelemetrySnapshot.Offline;
    bool _pttDown;
    DateTime _pttSince;
    int _repliesPending;
    int _speakingCount;
    bool _pumpBusy;
    IRecorder? _recorder;
    string? _recorderError;
    Task _replyTask = Task.CompletedTask;
    StateKey? _lastState;
    DateTime? _pausedSince;                     // paused time does not age queued or held calls
    HeldLine? _held;                            // a line written while the driver was busy, spoken once they are idle

    // CB radio: its own speaker; never counted in _speakingCount, always gives way to the dispatcher and push to talk.
    readonly CbRadio? _cb;
    readonly ISpeaker? _cbSpeaker;
    CancellationTokenSource? _cbBurst;          // the burst being written or spoken (cancelled to cut it)
    bool _cbBusy;
    volatile bool _cbRetired;                   // StopCb was called: this session never speaks on the CB again
    Task _cbTask = Task.CompletedTask;

    sealed record HeldLine(DispatchEvent Event, string Text, string Game);

    readonly record struct StateKey(bool Connected, bool Paused, string? Job, bool Ptt, bool Speaking, string? Problem);

    public DispatchSession(AppSettings settings, EventDetector detector, CallQueue queue, DispatcherBrain brain,
        ISpeaker speaker, ITranscriber transcriber, Func<IRecorder> recorder, IClock clock,
        CbRadio? cb = null, ISpeaker? cbSpeaker = null)
    {
        _settings = settings; _detector = detector; _queue = queue; _brain = brain;
        _speaker = speaker; _transcriber = transcriber; _recorderFactory = recorder; _clock = clock;
        _cb = cb; _cbSpeaker = cbSpeaker;
    }

    /// <summary>The CB burst in progress (completed when none). For tests and orderly shutdown.</summary>
    public Task CbTask { get { lock (_gate) return _cbTask; } }

    bool CbOn => _cb != null && _cbSpeaker != null && _settings.CbEnabled && !_cbRetired;

    /// <summary>Every line the brain logged (driver, dispatch, chatter), in log order.</summary>
    public event Action<RadioLine>? LineAdded;

    /// <summary>Connection, pause, job, push to talk, speaking or Problem changed.</summary>
    public event Action? StateChanged;

    public TelemetrySnapshot Last => _last;

    /// <summary>"km" or "mi": the Units setting, or by game under "game" (ATS miles, ETS2 km).</summary>
    public string Units => ResolveUnits(_settings.Units, _last.Game);

    public bool PttDown { get { lock (_gate) return _pttDown; } }

    public bool Speaking { get { lock (_gate) return _speakingCount > 0; } }

    /// <summary>The latest driver-reply work (completed when idle). For tests and orderly shutdown.</summary>
    public Task ReplyTask { get { lock (_gate) return _replyTask; } }

    /// <summary>The most important problem: speech to text, then the microphone, then the AI (built-in lines still work).</summary>
    public string? Problem
    {
        get
        {
            if (!_transcriber.Ready) return SttNotReadyProblem;
            var stt = _transcriber.Problem;
            if (stt != null) return stt;
            string? rec;
            lock (_gate) rec = _recorderError ?? _recorder?.Problem;
            if (rec != null) return rec;
            return _brain.Problem;
        }
    }

    public static string ResolveUnits(string setting, string game) => setting switch
    {
        "metric" => "km",
        "imperial" => "mi",
        _ => game == "ATS" ? "mi" : "km"
    };

    // ---- telemetry ----

    public void OnTelemetry(TelemetrySnapshot s)
    {
        bool cbCut;
        lock (_gate)
        {
            var now = _clock.Now;
            if (s.Connected && s.Paused) _pausedSince ??= now;
            else if (_pausedSince is { } since)
            {
                _queue.Hold(since, now);
                if (_held != null && now > since)
                {
                    var at = _held.Event.RealTime;
                    _held = _held with { Event = _held.Event with { RealTime = at + (now - Max(at, since)) } };
                }
                _pausedSince = null;
            }
            // Calls belong to one connection to one game: a delivery must not be announced hours later or in the other game.
            var prev = _last;
            cbCut = (prev.Connected && !s.Connected) || (s.Paused && !prev.Paused);
            if ((prev.Connected && !s.Connected)
                || (s.Connected && prev.Game.Length > 0 && s.Game.Length > 0 && s.Game != prev.Game))
            {
                _queue.Clear();
                _held = null;
            }
            _last = s;
            if (CbOn) _cb!.Scheduler.Observe(s, now);
            var events = _detector.Update(s, now);
            var level = _settings.Level;   // read now, so a settings change applies immediately
            foreach (var e in events)
                if (CallPolicy.Allowed(e.Kind, level)) _queue.Add(e);
        }
        if (cbCut) CutCb();   // only on the change, so a "Radio..." asked while paused still gets its answer
        CheckState();
    }

    /// <summary>Queues one event directly, bypassing the detector and the chat level (test hook for --event).</summary>
    public void Enqueue(DispatchEvent e)
    {
        lock (_gate) _queue.Add(e);
    }

    /// <summary>Stops and drops the recorder (disposing it when it is disposable), so a retired session stops capturing.</summary>
    public void ReleaseRecorder()
    {
        IRecorder? rec;
        lock (_pttGate)
        {
            lock (_gate) { rec = _recorder; _recorder = null; }
        }
        if (rec == null) return;
        try { rec.Stop(); } catch (Exception) { }
        try { (rec as IDisposable)?.Dispose(); } catch (Exception) { }
    }

    // ---- push to talk ----

    public void OnPtt(bool down)
    {
        lock (_pttGate)
        {
            if (down) PttDown_(); else PttUp_();
        }
        CheckState();
    }

    void PttDown_()
    {
        lock (_gate)
        {
            if (_pttDown) return;
            _pttDown = true;
            _pttSince = _clock.Now;
        }
        try { _speaker.Stop(); } catch (Exception) { }
        CutCb();

        IRecorder? rec, broken = null;
        lock (_gate)
        {
            if (_recorder?.Problem != null)
            {
                // A recorder that failed (device unplugged, could not open) is replaced, so a fixed microphone works again.
                broken = _recorder;
                _recorder = null;
            }
        }
        if (broken != null) try { (broken as IDisposable)?.Dispose(); } catch (Exception) { }
        lock (_gate)
        {
            if (_recorder == null)
            {
                try { _recorder = _recorderFactory(); _recorderError = null; }
                catch (Exception) { _recorderError = NoMicrophoneProblem; }
            }
            rec = _recorder;
        }
        if (rec == null) return;
        try
        {
            rec.Start();
            lock (_gate) _recorderError = null;
        }
        catch (Exception) { lock (_gate) _recorderError = MicrophoneFailedProblem; }
    }

    void PttUp_()
    {
        DateTime since;
        IRecorder? rec;
        lock (_gate)
        {
            if (!_pttDown) return;
            _pttDown = false;
            since = _pttSince;
            rec = _recorder;
        }

        float[] samples = Array.Empty<float>();
        if (rec != null)
        {
            try { samples = rec.Stop() ?? Array.Empty<float>(); }
            catch (Exception) { lock (_gate) _recorderError = MicrophoneFailedProblem; }
        }
        if (_clock.Now - since < MinPress) return;   // too short: discard
        if (samples.Length == 0) return;              // nothing recorded (no microphone)

        lock (_gate)
        {
            _repliesPending++;
            _replyTask = Task.Run(() => ReplyAsync(samples));
        }
    }

    /// <summary>Root mean square of the samples (0 for none).</summary>
    public static float Rms(float[] samples)
    {
        if (samples.Length == 0) return 0f;
        double sum = 0;
        foreach (var x in samples) sum += x * x;
        return (float)Math.Sqrt(sum / samples.Length);
    }

    async Task ReplyAsync(float[] samples)
    {
        try
        {
            if (!_transcriber.Ready) return;   // shown as a problem in the window
            string text = "";
            if (Rms(samples) >= SilenceRms)
            {
                try { text = (await _transcriber.TranscribeAsync(samples, CancellationToken.None).ConfigureAwait(false))?.Trim() ?? ""; }
                catch (Exception) { text = ""; }
            }

            var snap = _last;
            if (text.Length == 0)
            {
                // Nothing understood: a built-in "say again" (no model call), so the driver is never left in silence.
                var (again, said) = await LoggedAsync(() =>
                    Task.FromResult(_brain.SayAgain(snap, _settings.DriverName))).ConfigureAwait(false);
                Raise(said);
                if (!PttDown) await SpeakAsync(again, VoiceFor(snap.Game), CancellationToken.None).ConfigureAwait(false);
                return;
            }

            if (CbOn && CbKeyword.TrySplit(text, out var cbWords))
            {
                await CbReplyAsync(cbWords, snap).ConfigureAwait(false);
                return;
            }

            var persona = Persona.For(_settings, snap.Game);
            var (reply, lines) = await LoggedAsync(() =>
                _brain.ReplyToDriverAsync(text, snap, persona, _settings.DriverName, Units)).ConfigureAwait(false);
            Raise(lines);
            if (!PttDown) await SpeakAsync(reply, VoiceFor(snap.Game), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception) { }
        finally
        {
            lock (_gate) _repliesPending--;
            CheckState();
        }
    }

    // ---- queued calls ----

    /// <summary>Speaks queued calls about every 100 ms until cancelled.</summary>
    public async Task PumpAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try { await PumpOnceAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception) { }
                await Task.Delay(PumpInterval, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    /// <summary>One pump iteration: when connected, not paused, PTT up, no reply in progress and not speaking,
    /// takes the next queued call, asks the brain and speaks it. Returns whether a line was spoken.</summary>
    public async Task<bool> PumpOnceAsync(CancellationToken ct = default)
    {
        var snap = _last;
        DispatchEvent? e;
        HeldLine? held = null;
        lock (_gate)
        {
            if (!snap.Connected || snap.Paused) return false;
            if (_pttDown || _repliesPending > 0 || _speakingCount > 0 || _pumpBusy || _speaker.Speaking)
            {
                if (CbDueLocked()) _cb!.Scheduler.Blocked(_clock.Now);
                return false;
            }
            if (_held != null)
            {
                held = _held;
                _held = null;
                if (_clock.Now - held.Event.RealTime > CallPolicy.Expiry(held.Event.Kind)) held = null;   // too old now
            }
            e = held == null ? _queue.Next(_clock.Now) : null;
            if (e == null && held == null)
            {
                // Nothing for the dispatcher: the CB may talk. It runs beside the pump, so a dispatcher call can still cut it.
                if (CbDueLocked()) StartCbBurstLocked(snap);
                return false;
            }
            if (CbDueLocked()) _cb!.Scheduler.Blocked(_clock.Now);
            _pumpBusy = true;
        }
        if (held != null)
        {
            // Already written and logged while the driver was busy: speak it now, without asking the model again.
            try
            {
                await SpeakAsync(held.Text, VoiceFor(held.Game), ct).ConfigureAwait(false);
                return true;
            }
            finally
            {
                lock (_gate) _pumpBusy = false;
                CheckState();
            }
        }
        var ev = e!;
        try
        {
            var persona = Persona.For(_settings, snap.Game);
            var driver = _settings.DriverName;
            var units = Units;
            var (line, lines) = await LoggedAsync(() => _brain.LineForEventAsync(ev, persona, driver, units)).ConfigureAwait(false);
            Raise(lines);

            bool spoke = false;
            if (line.Length > 0 && !DriverBusy())
            {
                await SpeakAsync(line, VoiceFor(snap.Game), ct).ConfigureAwait(false);
                spoke = true;
            }
            else if (line.Length > 0 && CallPolicy.Priority(ev.Kind) >= 55)
            {
                // The driver keyed up while the line was being written: keep it for when they are done.
                lock (_gate)
                    if (_held == null || CallPolicy.Priority(ev.Kind) >= CallPolicy.Priority(_held.Event.Kind))
                        _held = new HeldLine(ev, line, snap.Game);
            }

            if (ev.Kind is EventKind.Delivered or EventKind.Cancelled && JobKeyOf(ev) is { } key)
            {
                try { await _brain.SummariseJobAsync(key, ev.Snapshot, persona, driver, units).ConfigureAwait(false); }
                catch (Exception) { }
            }
            return spoke;
        }
        finally
        {
            lock (_gate) _pumpBusy = false;
            CheckState();
        }
    }

    bool DriverBusy() { lock (_gate) return _pttDown || _repliesPending > 0; }

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    // ---- helpers ----

    /// <summary>Runs a logging brain call and returns its result with exactly the lines it added to the log.</summary>
    async Task<(string Text, IReadOnlyList<RadioLine> Lines)> LoggedAsync(Func<Task<string>> call)
    {
        await _brainGate.WaitAsync().ConfigureAwait(false);
        try
        {
            int before = _brain.Log.All.Count;
            var text = await call().ConfigureAwait(false) ?? "";
            // CB lines logged meanwhile are raised by the CB itself.
            return (text, _brain.Log.All.Skip(before).Where(l => l.Speaker is not ("cb" or "cb-driver")).ToList());
        }
        finally { _brainGate.Release(); }
    }

    void Raise(IReadOnlyList<RadioLine> lines)
    {
        foreach (var l in lines)
        {
            try { LineAdded?.Invoke(l); } catch (Exception) { }
        }
        CheckState();
    }

    async Task SpeakAsync(string text, string voice, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        CutCb();
        lock (_gate) _speakingCount++;
        CheckState();
        try { await _speaker.SpeakAsync(text, voice, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception) { }
        finally
        {
            lock (_gate) _speakingCount--;
            CheckState();
        }
    }

    // ---- CB radio ----

    /// <summary>Silences the CB for good (the session is being replaced): cuts any burst, even one still being written.</summary>
    public void StopCb()
    {
        _cbRetired = true;
        CutCb();
    }

    bool CbDueLocked() => CbOn && !_cbBusy && _cb!.Scheduler.Due(_clock.Now);

    void StartCbBurstLocked(TelemetrySnapshot snap)
    {
        _cb!.Scheduler.Played(_clock.Now);
        _cbBusy = true;
        var cts = new CancellationTokenSource();
        _cbBurst = cts;
        _cbTask = Task.Run(async () =>
        {
            try
            {
                var burst = await _cb.BackgroundAsync(snap, cts.Token).ConfigureAwait(false);
                if (burst != null) await SpeakCbAsync(burst, snap, cts, stopForReplies: true).ConfigureAwait(false);
            }
            catch (Exception) { }
            finally { EndCb(cts); }
        });
    }

    /// <summary>The driver spoke on the CB ("Radio ..."): log it, get the drivers' replies and speak them.</summary>
    async Task CbReplyAsync(string words, TelemetrySnapshot snap)
    {
        var line = new RadioLine(DateTime.UtcNow, "cb-driver", words.Length == 0 ? "(keyed up)" : words, null);   // never part of a job
        _brain.Log.Add(line);
        Raise(new[] { line });
        CancellationTokenSource cts;
        lock (_gate)
        {
            try { _cbBurst?.Cancel(); } catch (ObjectDisposedException) { }
            cts = new CancellationTokenSource();
            _cbBurst = cts;
            _cbBusy = true;
        }
        var run = Task.Run(async () =>
        {
            try
            {
                var burst = await _cb!.ReplyAsync(words, snap, cts.Token).ConfigureAwait(false);
                if (!PttDown) await SpeakCbAsync(burst, snap, cts, stopForReplies: false).ConfigureAwait(false);
            }
            catch (Exception) { }
            finally { EndCb(cts); }
        });
        lock (_gate) _cbTask = run;
        await run.ConfigureAwait(false);
    }

    async Task SpeakCbAsync(CbBurst burst, TelemetrySnapshot snap, CancellationTokenSource cts, bool stopForReplies)
    {
        foreach (var l in burst.Lines)
        {
            if (cts.IsCancellationRequested) return;
            lock (_gate)
                if (_pttDown || _speakingCount > 0 || (stopForReplies && _repliesPending > 0)) return;
            var logged = new RadioLine(DateTime.UtcNow, "cb", l.Handle + ": " + l.Text, null);
            _brain.Log.Add(logged);
            Raise(new[] { logged });
            _cb!.Heard(l);
            try { await _cbSpeaker!.SpeakAsync(l.Text, _cb.Voices.For(l.Handle), cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    void EndCb(CancellationTokenSource cts)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_cbBurst, cts)) { _cbBurst = null; _cbBusy = false; }
        }
        cts.Dispose();
    }

    /// <summary>Stops the CB at once (dispatcher line, push to talk, pause): the rest of the burst is dropped.</summary>
    void CutCb()
    {
        CancellationTokenSource? c;
        lock (_gate) { c = _cbBurst; }
        if (c == null) return;
        try { c.Cancel(); } catch (ObjectDisposedException) { }
        try { _cbSpeaker?.Stop(); } catch (Exception) { }
    }

    string VoiceFor(string game) =>
        (game == "ETS2" ? _settings.Ets2Dispatcher.Voice : _settings.AtsDispatcher.Voice) ?? "";

    /// <summary>Same key the brain logs with; Delivered/Cancelled may arrive after the job left the snapshot,
    /// so the event's own job is used first.</summary>
    static string? JobKeyOf(DispatchEvent e) => (e.Job ?? e.Snapshot.Job)?.Key;

    void CheckState()
    {
        var snap = _last;
        bool ptt, speaking;
        lock (_gate) { ptt = _pttDown; speaking = _speakingCount > 0; }
        var key = new StateKey(snap.Connected, snap.Paused,
            snap.Job?.Key, ptt, speaking, Problem);
        lock (_stateGate)
        {
            if (_lastState == key) return;
            _lastState = key;
        }
        try { StateChanged?.Invoke(); } catch (Exception) { }
    }
}

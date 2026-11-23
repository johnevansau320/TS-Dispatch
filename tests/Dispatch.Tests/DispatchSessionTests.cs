using Dispatch.Core.Brain;
using Dispatch.Core.Calls;
using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Session;
using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;

namespace Dispatch.Tests;

public sealed class FakeSpeaker : ISpeaker
{
    public List<(string Text, string Voice)> Spoken { get; } = new();
    public int StopCount { get; private set; }
    public bool Speaking { get; set; }

    /// <summary>Runs for each line after it is recorded (e.g. to block until cancelled, like a line still playing).</summary>
    public Func<string, CancellationToken, Task>? OnSpeak { get; set; }

    public Task SpeakAsync(string text, string voice, CancellationToken ct)
    {
        lock (Spoken) Spoken.Add((text, voice));
        return OnSpeak?.Invoke(text, ct) ?? Task.CompletedTask;
    }

    public int Count { get { lock (Spoken) return Spoken.Count; } }

    public void Stop() { StopCount++; Speaking = false; }
}

public sealed class FakeTranscriber : ITranscriber
{
    public string Text { get; set; } = "";
    public bool Ready { get; set; } = true;
    public string? Problem { get; set; }
    public Exception? Throw { get; set; }
    public int Calls { get; private set; }

    public Task<string> TranscribeAsync(float[] samples16kMono, CancellationToken ct)
    {
        Calls++;
        if (Throw != null) throw Throw;
        return Task.FromResult(Text);
    }
}

public sealed class FakeRecorder : IRecorder
{
    /// <summary>One second at RMS 0.1: loud enough to pass the silence gate.</summary>
    public float[] Samples { get; set; } = Enumerable.Repeat(0.1f, 16000).ToArray();
    public string? Problem { get; set; }
    public int Starts { get; private set; }
    public int Stops { get; private set; }

    public void Start() => Starts++;
    public float[] Stop() { Stops++; return Samples; }
}

public sealed class FakeClock : IClock
{
    public DateTime Now { get; set; } = new(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);
    public void Advance(TimeSpan t) => Now += t;
}

public class DispatchSessionTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "dispatch-session-" + Guid.NewGuid().ToString("N"));
    readonly RadioLog _log;
    readonly JobHistory _jobs;
    readonly AppSettings _settings = new() { DriverName = "Mark" };
    readonly FakeChatModel _model = new() { Reply = "Mark, dispatch. Copy." };
    readonly FakeSpeaker _speaker = new();
    readonly FakeTranscriber _transcriber = new();
    readonly FakeRecorder _recorder = new();
    readonly FakeClock _clock = new();
    readonly List<RadioLine> _added = new();
    int _recordersMade;
    DispatchSession _session = null!;

    public DispatchSessionTests()
    {
        Directory.CreateDirectory(_dir);
        _log = new RadioLog(Path.Combine(_dir, "radio.jsonl"));
        _jobs = new JobHistory(Path.Combine(_dir, "jobs.json"));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    DispatchSession Session(Func<IRecorder>? recorder = null, bool noKey = false)
    {
        var brain = new DispatcherBrain(noKey ? null : _model, _log, _jobs, new CostMeter(), TimeSpan.FromSeconds(6), new Random(1));
        // The detector reads the session's resolved units; the closure is only invoked after the session exists.
        var detector = new EventDetector(() => _session.Units, new Random(1));
        _session = new DispatchSession(_settings, detector, new CallQueue(), brain, _speaker, _transcriber,
            recorder ?? (() => { _recordersMade++; return _recorder; }), _clock);
        _session.LineAdded += l => { lock (_added) _added.Add(l); };
        return _session;
    }

    static JobFacts Job => new("Tub grinder", 18000f, 1, 14200, "Phoenix", "Acme", "Los Angeles", "Bolt Co", -1f, 600, false);

    static TelemetrySnapshot Snap(bool paused = false, float speed = 0f, GameplayFlags? gp = null, string game = "ATS") =>
        new(true, paused, game, 1000f, speed, true, 300f, 400f, 800f, true, 0f, -1f, -1f, -1f, 100, Job,
            gp ?? GameplayFlags.None with { OnJob = true });

    static GameplayFlags Delivered => GameplayFlags.None with { OnJob = true, Delivered = true, Revenue = 14200 };

    /// <summary>Two baseline snapshots, one second apart.</summary>
    void Warm(DispatchSession s, float speed = 0f)
    {
        s.OnTelemetry(Snap(speed: speed));
        _clock.Advance(TimeSpan.FromSeconds(1));
        s.OnTelemetry(Snap(speed: speed));
        _clock.Advance(TimeSpan.FromSeconds(1));
    }

    void Hold(DispatchSession s, TimeSpan held)
    {
        s.OnPtt(true);
        _clock.Advance(held);
        s.OnPtt(false);
    }

    [Fact]
    public async Task DeliveredEvent_IsSpokenAndLogged()
    {
        _model.Reply = "Mark, dispatch. Nice delivery.";
        var s = Session();
        Warm(s);
        s.OnTelemetry(Snap(gp: Delivered));

        Assert.True(await s.PumpOnceAsync());

        Assert.Equal("Mark, dispatch. Nice delivery.", Assert.Single(_speaker.Spoken).Text);
        var line = Assert.Single(_log.All);
        Assert.Equal("dispatch", line.Speaker);
        Assert.Equal(line, Assert.Single(_added));
        Assert.Equal(2, _model.Calls);                 // the line, then the job summary
        Assert.Single(_jobs.Recent(5));
        Assert.False(await s.PumpOnceAsync());         // nothing else queued
    }

    [Fact]
    public void PttDuringSpeech_StopsSpeaker()
    {
        var s = Session();
        _speaker.Speaking = true;
        s.OnPtt(true);
        Assert.Equal(1, _speaker.StopCount);
        Assert.Equal(1, _recorder.Starts);
        Assert.True(s.PttDown);
    }

    [Fact]
    public async Task ShortPress_Ignored()
    {
        _transcriber.Text = "hello";
        var s = Session();
        Hold(s, TimeSpan.FromMilliseconds(300));
        await s.ReplyTask;

        Assert.Equal(1, _recorder.Stops);
        Assert.Equal(0, _transcriber.Calls);
        Assert.Equal(0, _model.Calls);
        Assert.Empty(_log.All);
        Assert.Empty(_speaker.Spoken);
    }

    [Fact]
    public async Task DriverSpeech_GetsReply_InLogOrder()
    {
        _transcriber.Text = "  How far to Los Angeles?  ";
        _model.Reply = "Mark, about two hours out.";
        var s = Session();
        Warm(s);
        Hold(s, TimeSpan.FromSeconds(1));
        await s.ReplyTask;

        Assert.Equal(1, _transcriber.Calls);
        var log = _log.All;
        Assert.Equal(new[] { "driver", "dispatch" }, log.Select(l => l.Speaker));
        Assert.Equal("How far to Los Angeles?", log[0].Text);
        Assert.Equal("Mark, about two hours out.", log[1].Text);
        Assert.Equal(log, _added);
        Assert.Equal("Mark, about two hours out.", Assert.Single(_speaker.Spoken).Text);
        Assert.Equal(1, _recordersMade);

        // A second press reuses the same recorder; blank text sends nothing to the model, dispatch asks again.
        _transcriber.Text = "   ";
        Hold(s, TimeSpan.FromSeconds(1));
        await s.ReplyTask;
        Assert.Equal(1, _recordersMade);
        Assert.Equal(1, _model.Calls);
        Assert.Equal(3, _log.All.Count);
        Assert.Equal(DidNotCatch, _log.All[2].Text);
    }

    const string DidNotCatch = "Mark, dispatch. Didn't catch that, say again.";

    [Fact]
    public async Task EmptyTranscript_SpeaksBuiltInSayAgain_WithoutModel()
    {
        _transcriber.Text = "";
        var s = Session();
        Warm(s);
        Hold(s, TimeSpan.FromSeconds(1));
        await s.ReplyTask;
        Assert.Equal(1, _transcriber.Calls);
        Assert.Equal(0, _model.Calls);
        var line = Assert.Single(_log.All);
        Assert.Equal(("dispatch", DidNotCatch), (line.Speaker, line.Text));
        Assert.Equal(line, Assert.Single(_added));
        Assert.Equal(DidNotCatch, Assert.Single(_speaker.Spoken).Text);
    }

    [Fact]
    public async Task TranscriberThrows_SpeaksBuiltInSayAgain()
    {
        _transcriber.Throw = new InvalidOperationException("engine");
        var s = Session();
        Warm(s);
        Hold(s, TimeSpan.FromSeconds(1));
        await s.ReplyTask;
        Assert.Equal(0, _model.Calls);
        Assert.Equal(DidNotCatch, Assert.Single(_speaker.Spoken).Text);
    }

    [Fact]
    public async Task NearSilence_IsNotTranscribed_SpeaksSayAgain()
    {
        _transcriber.Text = "Thank you.";                        // what Whisper makes of near-silence
        _recorder.Samples = Enumerable.Repeat(0.001f, 16000).ToArray();
        var s = Session();
        Warm(s);
        Hold(s, TimeSpan.FromSeconds(1));
        await s.ReplyTask;
        Assert.Equal(0, _transcriber.Calls);
        Assert.Equal(0, _model.Calls);
        Assert.Equal(DidNotCatch, Assert.Single(_speaker.Spoken).Text);
    }

    [Fact]
    public void TranscriberFailure_IsProblem()
    {
        _transcriber.Problem = "Speech to text failed: engine";
        var s = Session();
        Assert.Equal("Speech to text failed: engine", s.Problem);
    }

    [Fact]
    public void SttNotReady_RankedAboveNoKey()
    {
        _transcriber.Ready = false;
        var s = Session(noKey: true);
        Assert.Equal(DispatchSession.SttNotReadyProblem, s.Problem);
        _transcriber.Ready = true;
        Assert.Equal(DispatcherBrain.NoKeyProblem, s.Problem);
    }

    [Fact]
    public void RecorderWithProblem_IsReplacedOnNextPress()
    {
        var s = Session();
        Hold(s, TimeSpan.FromSeconds(1));
        Assert.Equal(1, _recordersMade);
        _recorder.Problem = "Microphone could not be opened";
        Hold(s, TimeSpan.FromSeconds(1));
        Assert.Equal(2, _recordersMade);
    }

    [Fact]
    public async Task Delivered_QueuedThenPaused15Minutes_IsSpokenOnResume()
    {
        var s = Session();
        Warm(s);
        s.OnTelemetry(Snap(gp: Delivered));
        s.OnTelemetry(Snap(paused: true, gp: Delivered));
        _clock.Advance(TimeSpan.FromMinutes(15));
        s.OnTelemetry(Snap(paused: true, gp: Delivered));
        Assert.False(await s.PumpOnceAsync());
        s.OnTelemetry(Snap(gp: Delivered));
        Assert.True(await s.PumpOnceAsync());
        Assert.Single(_speaker.Spoken);
    }

    [Fact]
    public async Task Disconnect_DropsQueuedDelivered()
    {
        var s = Session();
        Warm(s);
        s.OnTelemetry(Snap(gp: Delivered));
        s.OnTelemetry(TelemetrySnapshot.Offline);
        Warm(s);
        Assert.False(await s.PumpOnceAsync());
        Assert.Empty(_speaker.Spoken);
    }

    [Fact]
    public async Task GameChange_DropsQueuedCalls()
    {
        var s = Session();
        Warm(s);
        s.OnTelemetry(Snap(gp: Delivered));
        s.OnTelemetry(Snap(game: "ETS2"));
        Assert.False(await s.PumpOnceAsync());
        Assert.Empty(_speaker.Spoken);
    }

    [Fact]
    public async Task Disconnect_DropsHeldLine()
    {
        var s = Session();
        Warm(s);
        s.Enqueue(new DispatchEvent(EventKind.NearlyThere, _clock.Now, Snap(), new Dictionary<string, string>()));
        _model.OnCall = () => s.OnPtt(true);
        Assert.False(await s.PumpOnceAsync());
        _model.OnCall = null;
        _recorder.Samples = Array.Empty<float>();
        _clock.Advance(TimeSpan.FromSeconds(1));
        s.OnPtt(false);
        await s.ReplyTask;
        s.OnTelemetry(TelemetrySnapshot.Offline);
        Warm(s);
        Assert.False(await s.PumpOnceAsync());
        Assert.Empty(_speaker.Spoken);
    }

    [Fact]
    public async Task PausedTime_DoesNotAgeQueuedCalls()
    {
        var s = Session();
        Warm(s);
        s.Enqueue(new DispatchEvent(EventKind.LowFuel, _clock.Now, Snap(), new Dictionary<string, string>()));
        _clock.Advance(TimeSpan.FromMinutes(2));
        s.OnTelemetry(Snap(paused: true));
        _clock.Advance(TimeSpan.FromMinutes(15));                // longer than the 10 min expiry, but paused
        s.OnTelemetry(Snap());
        Assert.True(await s.PumpOnceAsync());
    }

    [Fact]
    public async Task DeliveredEdge_WhilePaused_IsSpokenOnResume()
    {
        var s = Session();
        Warm(s);
        s.OnTelemetry(Snap(paused: true));
        s.OnTelemetry(Snap(paused: true, gp: Delivered));        // the results screen, game still paused
        _clock.Advance(TimeSpan.FromMinutes(15));
        s.OnTelemetry(Snap(gp: GameplayFlags.None));             // resumed, flags already cleared
        Assert.True(await s.PumpOnceAsync());
        Assert.Single(_speaker.Spoken);
    }

    [Fact]
    public async Task LinePreparedWhilePttHeld_IsSpokenOnceDriverIsIdle()
    {
        var s = Session();
        Warm(s);
        _transcriber.Text = "";
        s.OnTelemetry(Snap(gp: Delivered));
        _model.Reply = "Mark, dispatch. Nice delivery.";
        _model.OnCall = () => { if (_model.Calls == 1) s.OnPtt(true); };   // the driver keys up while the line is written
        Assert.False(await s.PumpOnceAsync());
        Assert.Empty(_speaker.Spoken);
        Assert.False(await s.PumpOnceAsync());                   // still held down
        int calls = _model.Calls;

        _clock.Advance(TimeSpan.FromSeconds(1));
        _model.OnCall = null;
        s.OnPtt(false);
        await s.ReplyTask;                                        // empty transcript: "say again" first
        Assert.True(await s.PumpOnceAsync());
        Assert.Equal(calls, _model.Calls);                        // not asked again
        Assert.Equal(new[] { DidNotCatch, "Mark, dispatch. Nice delivery." }, _speaker.Spoken.Select(x => x.Text));
        Assert.False(await s.PumpOnceAsync());                    // spoken once
    }

    [Fact]
    public async Task HeldLine_ExpiresIfNotSpokenInTime()
    {
        var s = Session();
        Warm(s);
        s.Enqueue(new DispatchEvent(EventKind.NearlyThere, _clock.Now, Snap(), new Dictionary<string, string>()));
        _model.OnCall = () => s.OnPtt(true);
        Assert.False(await s.PumpOnceAsync());
        _model.OnCall = null;
        _clock.Advance(TimeSpan.FromMinutes(11));
        _recorder.Samples = Array.Empty<float>();
        s.OnPtt(false);
        await s.ReplyTask;
        Assert.False(await s.PumpOnceAsync());
        Assert.Empty(_speaker.Spoken);
    }

    [Fact]
    public async Task Paused_HoldsCalls_ThenSpeaksOnResume()
    {
        var s = Session();
        Warm(s);
        s.OnTelemetry(Snap(gp: Delivered));
        s.OnTelemetry(Snap(paused: true, gp: Delivered));

        Assert.False(await s.PumpOnceAsync());
        Assert.Empty(_speaker.Spoken);

        _clock.Advance(TimeSpan.FromMinutes(1));
        s.OnTelemetry(Snap(gp: Delivered));
        Assert.True(await s.PumpOnceAsync());
        Assert.Single(_speaker.Spoken);
    }

    [Fact]
    public async Task QuietLevel_DoesNotSpeakCheckIn()
    {
        _settings.Level = ChatLevel.Quiet;
        var s = Session();
        Warm(s, speed: 80f);
        // A check-in is due after 60-90 minutes of driving; pump every minute (check-ins expire after 3 min).
        int spoken = 0;
        for (int i = 0; i < 95; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(1));
            s.OnTelemetry(Snap(speed: 80f));
            if (await s.PumpOnceAsync()) spoken++;
        }
        Assert.Equal(0, spoken);
        Assert.Empty(_speaker.Spoken);
        Assert.Equal(0, _model.Calls);

        // The level is read when each event arrives: at Normal the next check-in is spoken.
        _settings.Level = ChatLevel.Normal;
        for (int i = 0; i < 95; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(1));
            s.OnTelemetry(Snap(speed: 80f));
            if (await s.PumpOnceAsync()) spoken++;
        }
        Assert.Equal(1, spoken);
        Assert.Single(_speaker.Spoken);
    }

    [Fact]
    public async Task NoMicrophone_SetsProblem_NoCrash()
    {
        _recorder.Problem = "No microphone";
        _recorder.Samples = Array.Empty<float>();
        _transcriber.Text = "hello";
        var s = Session();
        int changes = 0;
        s.StateChanged += () => changes++;
        Assert.Null(s.Problem);

        Hold(s, TimeSpan.FromSeconds(1));
        await s.ReplyTask;

        Assert.Equal("No microphone", s.Problem);
        Assert.True(changes > 0);
        Assert.Equal(0, _transcriber.Calls);
        Assert.Equal(0, _model.Calls);
        Assert.Empty(_log.All);
    }

    [Fact]
    public async Task RecorderFactoryThrows_SetsProblem_NoCrash()
    {
        var s = Session(() => throw new InvalidOperationException("no device"));
        Hold(s, TimeSpan.FromSeconds(1));
        await s.ReplyTask;
        Assert.Equal(DispatchSession.NoMicrophoneProblem, s.Problem);
        Assert.Equal(0, _model.Calls);
    }

    [Fact]
    public void TranscriberNotReady_IsProblem()
    {
        _transcriber.Ready = false;
        var s = Session();
        Assert.Equal(DispatchSession.SttNotReadyProblem, s.Problem);
    }

    [Fact]
    public async Task HoldingPtt_BlocksQueuedCalls()
    {
        var s = Session();
        Warm(s);
        s.OnTelemetry(Snap(gp: Delivered));
        s.OnPtt(true);
        Assert.False(await s.PumpOnceAsync());
        _transcriber.Text = "";
        _clock.Advance(TimeSpan.FromSeconds(1));
        s.OnPtt(false);
        await s.ReplyTask;
        Assert.True(await s.PumpOnceAsync());
    }

    [Theory]
    [InlineData("game", "ATS", "mi")]
    [InlineData("game", "ETS2", "km")]
    [InlineData("metric", "ATS", "km")]
    [InlineData("imperial", "ETS2", "mi")]
    public void Units_FollowSettingAndGame(string setting, string game, string expected)
    {
        _settings.Units = setting;
        var s = Session();
        s.OnTelemetry(Snap(game: game));
        Assert.Equal(expected, s.Units);
    }

    [Fact]
    public async Task SpeaksWithPersonaVoice_ForGame()
    {
        _settings.Ets2Dispatcher.Voice = "Voicebox: Sarah";
        var s = Session();
        s.OnTelemetry(Snap(game: "ETS2"));
        s.OnTelemetry(Snap(game: "ETS2"));
        s.OnTelemetry(Snap(game: "ETS2", gp: Delivered));
        Assert.True(await s.PumpOnceAsync());
        Assert.Equal("Voicebox: Sarah", Assert.Single(_speaker.Spoken).Voice);
    }

    [Fact]
    public async Task Enqueue_SpeaksTheInjectedEvent()
    {
        _model.Reply = "Mark, dispatch. Checking in.";
        var s = Session();
        Warm(s);
        s.Enqueue(new DispatchEvent(EventKind.CheckIn, _clock.Now, Snap(), new Dictionary<string, string>()));
        Assert.True(await s.PumpOnceAsync());
        Assert.Equal("Mark, dispatch. Checking in.", Assert.Single(_speaker.Spoken).Text);
    }

    sealed class DisposableRecorder : IRecorder, IDisposable
    {
        public int Stops, Disposes;
        public string? Problem => null;
        public void Start() { }
        public float[] Stop() { Stops++; return new float[16000]; }
        public void Dispose() => Disposes++;
    }

    [Fact]
    public void ReleaseRecorder_StopsAndDisposes_AndANewOneIsMadeNextPress()
    {
        var made = new List<DisposableRecorder>();
        var s = Session(() => { var r = new DisposableRecorder(); made.Add(r); return r; });
        Warm(s);
        s.OnPtt(true);
        s.ReleaseRecorder();
        Assert.Equal(1, made[0].Stops);
        Assert.Equal(1, made[0].Disposes);
        s.OnPtt(false);                      // nothing left to stop
        s.OnPtt(true);
        Assert.Equal(2, made.Count);
    }
}

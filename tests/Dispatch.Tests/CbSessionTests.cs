using Dispatch.Core.Brain;
using Dispatch.Core.Calls;
using Dispatch.Core.Cb;
using Dispatch.Core.Demo;
using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Session;
using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;
using static Dispatch.Tests.CbTestData;

namespace Dispatch.Tests;

public class CbSessionTests : IDisposable
{
    const string TwoLines = "[{\"handle\":\"Dusty\",\"text\":\"Coop is closed.\"},{\"handle\":\"Owl\",\"text\":\"Ten-four.\"}]";
    readonly string _dir = Path.Combine(Path.GetTempPath(), "cb-session-" + Guid.NewGuid().ToString("N"));
    readonly RadioLog _log;
    readonly AppSettings _settings = new() { DriverName = "Mark", CbLevel = ChatLevel.Busy };
    readonly FakeChatModel _model = new() { Reply = "Mark, dispatch. Copy." };
    readonly FakeChatModel _cbModel = new() { Reply = TwoLines };
    readonly FakeSpeaker _speaker = new();
    readonly FakeSpeaker _cbSpeaker = new();
    readonly FakeTranscriber _transcriber = new();
    readonly FakeRecorder _recorder = new();
    readonly FakeClock _clock = new();
    readonly DispatchSession _session;

    public CbSessionTests()
    {
        Directory.CreateDirectory(_dir);
        _log = new RadioLog(Path.Combine(_dir, "radio.jsonl"));
        var brain = new DispatcherBrain(_model, _log, new JobHistory(Path.Combine(_dir, "jobs.json")), new CostMeter(), TimeSpan.FromSeconds(6), new Random(1));
        var cb = new CbRadio(_cbModel, new CostMeter(), new CbLibrary(Path.Combine(_dir, "cb"), new Random(1)),
            new CbVoices(new[] { "Voicebox: A", "Voicebox: B", "Voicebox: C" }, Array.Empty<string>()),
            new CbScheduler(() => _settings.CbLevel, new Random(1)), _clock, new HighRandom());
        DispatchSession? s = null;
        var detector = new EventDetector(() => s!.Units, new Random(1));
        s = new DispatchSession(_settings, detector, new CallQueue(), brain, _speaker, _transcriber, () => _recorder, _clock, cb, _cbSpeaker);
        _session = s;
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static TelemetrySnapshot Driving => Snap(speed: 90);

    /// <summary>Feeds driving telemetry once a second until a Busy burst is surely due (just over 3 minutes).</summary>
    void DriveUntilDue()
    {
        for (int i = 0; i <= 190; i++) { _session.OnTelemetry(Driving); _clock.Advance(TimeSpan.FromSeconds(1)); }
    }

    async Task Say(string words)
    {
        _transcriber.Text = words;
        _session.OnPtt(true);
        _clock.Advance(TimeSpan.FromSeconds(1));
        _session.OnPtt(false);
        await _session.ReplyTask;
    }

    static Func<string, CancellationToken, Task> BlockUntilCut => (_, ct) => Task.Delay(Timeout.Infinite, ct);

    static async Task Until(Func<bool> cond)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond() && sw.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(10);
        Assert.True(cond(), "condition not reached");
    }

    async Task StartBurst()
    {
        await _session.PumpOnceAsync();
        await Until(() => _cbSpeaker.Count >= 1);
    }

    List<RadioLine> Logged(string speaker) => _log.All.Where(l => l.Speaker == speaker).ToList();

    [Fact]
    public async Task Radio_GoesToCb_NotDispatcher()
    {
        _session.OnTelemetry(Driving);
        await Say("Radio, anyone on?");
        await _session.CbTask;
        Assert.Equal(new[] { "Coop is closed.", "Ten-four." }, _cbSpeaker.Spoken.Select(x => x.Text));
        Assert.Empty(_speaker.Spoken);
        Assert.Equal(0, _model.Calls);
        Assert.Equal("anyone on?", Logged("cb-driver").Single().Text);
        Assert.Equal(new[] { "Dusty: Coop is closed.", "Owl: Ten-four." }, Logged("cb").Select(l => l.Text));
        Assert.NotEqual(_cbSpeaker.Spoken[0].Voice, _cbSpeaker.Spoken[1].Voice);
    }

    [Fact]
    public async Task Radio_WithCbOff_GoesToDispatcher()
    {
        _settings.CbEnabled = false;
        _session.OnTelemetry(Driving);
        await Say("Radio, anyone on?");
        Assert.Equal(1, _model.Calls);
        Assert.Equal(0, _cbModel.Calls);
        Assert.Empty(_cbSpeaker.Spoken);
    }

    [Fact]
    public async Task PlainSpeech_GoesToDispatcher()
    {
        _session.OnTelemetry(Driving);
        await Say("How far to go?");
        Assert.Equal(1, _model.Calls);
        Assert.Equal(0, _cbModel.Calls);
    }

    [Fact]
    public async Task BackgroundBurst_WaitsForDispatcher()
    {
        DriveUntilDue();
        _session.Enqueue(DemoScript.EventFor(EventKind.CheckIn, Driving, _clock.Now));
        Assert.True(await _session.PumpOnceAsync());   // the dispatcher goes first
        Assert.Single(_speaker.Spoken);
        Assert.Empty(_cbSpeaker.Spoken);
        await _session.PumpOnceAsync();                // then the CB
        await _session.CbTask;
        Assert.Equal(2, _cbSpeaker.Count);
    }

    [Fact]
    public async Task NoBurst_WhenCbOff()
    {
        _settings.CbEnabled = false;
        DriveUntilDue();
        await _session.PumpOnceAsync();
        await _session.CbTask;
        Assert.Empty(_cbSpeaker.Spoken);
        Assert.Equal(0, _cbModel.Calls);
    }

    [Fact]
    public async Task PttDown_CutsBurst()
    {
        _cbSpeaker.OnSpeak = BlockUntilCut;
        DriveUntilDue();
        await StartBurst();
        _session.OnPtt(true);
        await _session.CbTask;
        Assert.Equal(1, _cbSpeaker.Count);
        Assert.Single(Logged("cb"));
        Assert.True(_cbSpeaker.StopCount >= 1);
    }

    [Fact]
    public async Task Pause_CutsBurst()
    {
        _cbSpeaker.OnSpeak = BlockUntilCut;
        DriveUntilDue();
        await StartBurst();
        _session.OnTelemetry(Snap(paused: true));
        await _session.CbTask;
        Assert.Equal(1, _cbSpeaker.Count);
    }

    [Fact]
    public async Task DispatcherLine_CutsBurst()
    {
        _cbSpeaker.OnSpeak = BlockUntilCut;
        DriveUntilDue();
        await StartBurst();
        _session.Enqueue(DemoScript.EventFor(EventKind.CheckIn, Driving, _clock.Now));
        Assert.True(await _session.PumpOnceAsync());
        await _session.CbTask;
        Assert.Equal(1, _cbSpeaker.Count);
        Assert.Single(_speaker.Spoken);
    }

    [Fact]
    public async Task DispatcherHistory_ExcludesCbLines()
    {
        _session.OnTelemetry(Driving);
        await Say("Radio, anyone on?");
        await _session.CbTask;
        await Say("How far to go?");
        var turns = _model.Requests.Last().Turns;
        Assert.DoesNotContain(turns, t => t.Text.Contains("Coop is closed") || t.Text.Contains("anyone on?"));
    }

    [Fact]
    public async Task CbLines_RaiseLineAdded_Once()
    {
        var added = new List<RadioLine>();
        _session.LineAdded += l => { lock (added) added.Add(l); };
        _session.OnTelemetry(Driving);
        await Say("Radio, anyone on?");
        await _session.CbTask;
        await Say("How far to go?");
        lock (added) Assert.Equal(3, added.Count(l => l.Speaker is "cb" or "cb-driver"));
    }

    [Fact]
    public async Task CbChatter_DoesNotPushOutDispatcherHistory()
    {
        _session.OnTelemetry(Driving);
        await Say("How far to go?");                                   // dispatcher answers "Mark, dispatch. Copy."
        for (int i = 0; i < 40; i++) _log.Add(new RadioLine(DateTime.UtcNow, "cb", "Dusty: chatter " + i, null));
        await Say("Say that again?");
        Assert.Contains(_model.Requests.Last().Turns, t => t.Text.Contains("Mark, dispatch. Copy."));
    }

    [Fact]
    public async Task CbLines_AreNotPartOfTheJob()
    {
        _session.OnTelemetry(Snap(speed: 90, job: Job()));
        await Say("Radio, anyone on?");
        await _session.CbTask;
        Assert.All(_log.All.Where(l => l.Speaker is "cb" or "cb-driver"), l => Assert.Null(l.JobKey));
    }

    [Fact]
    public async Task StopCb_SilencesABurstStillBeingWritten()
    {
        _cbModel.Delay = TimeSpan.FromMilliseconds(500);
        DriveUntilDue();
        await _session.PumpOnceAsync();
        _session.StopCb();
        await _session.CbTask;
        Assert.Empty(_cbSpeaker.Spoken);
        DriveUntilDue();
        await _session.PumpOnceAsync();
        await _session.CbTask;
        Assert.Empty(_cbSpeaker.Spoken);                                // a retired session never starts another
        await Say("Radio, anyone on?");
        Assert.Empty(_cbSpeaker.Spoken);
    }

    [Fact]
    public async Task Radio_WhilePaused_StillAnswers()
    {
        _session.OnTelemetry(Snap(paused: true));
        _transcriber.Text = "Radio, anyone on?";
        _session.OnPtt(true);
        _clock.Advance(TimeSpan.FromSeconds(1));
        _cbModel.Delay = TimeSpan.FromMilliseconds(400);
        _session.OnPtt(false);
        for (int i = 0; i < 6; i++) { await Task.Delay(100); _session.OnTelemetry(Snap(paused: true)); }   // telemetry keeps arriving
        await _session.ReplyTask;
        Assert.Equal(2, _cbSpeaker.Count);
    }
}

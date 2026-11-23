using System.Diagnostics;
using System.IO;
using Dispatch.Ai;
using Dispatch.Audio;
using Dispatch.Core.Brain;
using Dispatch.Core.Calls;
using Dispatch.Core.Cb;
using Dispatch.Core.Demo;
using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Session;
using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;
using Dispatch.Speech;

namespace Dispatch;

/// <summary>Parts that live as long as the window: the log, job history, today's cost and the speech to text engine.</summary>
public sealed class SharedParts : IDisposable
{
    public RadioLog Log { get; } = new(Path.Combine(AppSettings.Dir, "radio.jsonl"));
    public JobHistory Jobs { get; } = new(Path.Combine(AppSettings.Dir, "jobs.json"));
    public CostMeter Cost { get; } = new();
    public WhisperTranscriber Transcriber { get; } = new(ModelDownloader.ModelPath);

    public void Dispose() => Transcriber.Dispose();
}

/// <summary>
/// One session object graph built from the settings: chat model, brain, speaker, detector, queue, session, the telemetry
/// source (the server, or the demo script) and the call pump. Rebuilt whole when the settings are saved.
/// </summary>
public sealed class SessionHost
{
    static readonly TimeSpan TelemetryInterval = TimeSpan.FromMilliseconds(250);

    readonly TelemetryClient? _client;
    readonly System.Threading.Timer? _demoTimer;
    readonly Stopwatch _demoClock = new();
    readonly CancellationTokenSource _stop = new();
    readonly EventKind? _inject;
    int _injected;

    public DispatchSession Session { get; }
    public RadioSpeaker Speaker { get; }
    public RadioSpeaker CbSpeaker { get; }
    public CbRadio Cb { get; }
    public bool HasKey { get; }
    public Task Pump { get; }

    public SessionHost(AppSettings settings, SharedParts shared, bool demo, EventKind? inject)
    {
        _inject = inject;
        var key = string.IsNullOrEmpty(settings.ApiKeyProtected) ? null : ApiKeyStore.Unprotect(settings.ApiKeyProtected);
        HasKey = !string.IsNullOrWhiteSpace(key);
        IChatModel? model = HasKey ? new AnthropicChatModel(key!, settings.Model) : null;
        var brain = new DispatcherBrain(model, shared.Log, shared.Jobs, shared.Cost, TimeSpan.FromSeconds(6), new Random());
        Speaker = new RadioSpeaker(() => settings.RadioEffect);
        var mic = settings.Microphone;
        var clock = new SystemClock();
        // CB radio: radio effect always on, its own volume; Windows default voice until the voice list is known.
        CbSpeaker = new RadioSpeaker(() => true, () => settings.CbVolume / 100f);
        // Voices CB drivers must not use: both dispatchers' and the GPS app's (when it is installed).
        var dispatcherVoices = new List<string> { settings.AtsDispatcher.Voice, settings.Ets2Dispatcher.Voice };
        if (GpsVoice.Read(GpsVoice.DefaultPath) is { } gpsVoice) dispatcherVoices.Add(gpsVoice);
        var defaultVoice = WindowsSpeaker.DefaultVoiceName();
        // Windows voices are listed at once; Voicebox (up to a second to ask) is added from a background task.
        Cb = new CbRadio(model, shared.Cost, new CbLibrary(Path.Combine(AppSettings.Dir, "cb"), new Random()),
            new CbVoices(WindowsSpeaker.VoiceNames(), dispatcherVoices, defaultVoice), new CbScheduler(() => settings.CbLevel, new Random()), clock, new Random());
        var cb = Cb;
        _ = Task.Run(() =>
        {
            try { cb.Voices = new CbVoices(RadioSpeaker.Voices(), dispatcherVoices, defaultVoice); } catch (Exception) { }
        });
        DispatchSession? session = null;
        var detector = new EventDetector(() => session!.Units, new Random());
        session = new DispatchSession(settings, detector, new CallQueue(), brain, Speaker, shared.Transcriber,
            () => new MicRecorder(mic), clock, Cb, CbSpeaker);
        Session = session;

        if (demo)
        {
            _demoClock.Start();
            _demoTimer = new System.Threading.Timer(_ => Feed(DemoScript.At(_demoClock.Elapsed)), null, TimeSpan.Zero, TelemetryInterval);
        }
        else
        {
            _client = new TelemetryClient(settings.TelemetryHost, TelemetryInterval);
            _client.Updated += Feed;
            _client.Start();
        }
        var ct = _stop.Token;
        Pump = Task.Run(() => session.PumpAsync(ct));
    }

    void Feed(TelemetrySnapshot s)
    {
        if (_stop.IsCancellationRequested) return;
        Session.OnTelemetry(s);
        // --event: queued once, with the first connected snapshot, so the pump can speak it.
        if (_inject is { } kind && s.Connected && Interlocked.Exchange(ref _injected, 1) == 0)
            Session.Enqueue(DemoScript.EventFor(kind, s, DateTime.UtcNow));
    }

    /// <summary>"Connected to ATS", "Connected to ETS2", "Waiting for the game" or "Telemetry server not reachable".</summary>
    public string ConnectionText
    {
        get
        {
            var s = Session.Last;
            if (_client != null && _client.Status == "Telemetry server not reachable") return _client.Status;
            if (!s.Connected) return "Waiting for the game";
            return s.Game is "ATS" or "ETS2" ? "Connected to " + s.Game : "Connected to the game";
        }
    }

    public bool ServerUnreachable => _client?.Status == "Telemetry server not reachable";

    /// <summary>Stops telemetry, the pump and speech; waits up to <paramref name="wait"/> for the pump and a driver reply
    /// in progress. Returns whether they finished.</summary>
    public async Task<bool> ShutdownAsync(TimeSpan wait)
    {
        try { Session.OnPtt(false); } catch (Exception) { }   // a held button must not keep this session recording
        try { Session.ReleaseRecorder(); } catch (Exception) { }
        _stop.Cancel();
        try { _demoTimer?.Dispose(); } catch (Exception) { }
        try { _client?.Dispose(); } catch (Exception) { }
        try { Speaker.Stop(); } catch (Exception) { }
        try { Session.StopCb(); } catch (Exception) { }   // also a burst still being written: it must not speak beside the new session
        try { CbSpeaker.Stop(); } catch (Exception) { }
        var work = Task.WhenAll(Pump, Session.ReplyTask, Session.CbTask);
        var done = await Task.WhenAny(work, Task.Delay(wait)).ConfigureAwait(false) == work;
        try { Speaker.Stop(); } catch (Exception) { }
        return done;
    }
}

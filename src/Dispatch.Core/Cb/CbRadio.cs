using Dispatch.Core.Brain;
using Dispatch.Core.Session;
using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Cb;

/// <summary>
/// The CB channel's brain: asks the model for background bursts and for replies to the driver, with a 10 s timeout. After a
/// failure it uses saved bursts for 5 minutes before trying the model again. Entirely separate from the dispatcher's AI state.
/// </summary>
public sealed class CbRadio
{
    public const string NoKeyProblem = "No API key: using saved chatter";
    public const string FailedProblem = "AI not answering: using saved chatter";
    public const string UnusableProblem = "AI gave an unusable answer: used saved chatter once";
    static readonly TimeSpan Backoff = TimeSpan.FromMinutes(5);
    static readonly TimeSpan ConversationWindow = TimeSpan.FromMinutes(2);
    const int RecentLines = 10, RecentHandles = 30, MaxBurstLines = 5, MaxReplyLines = 3, CallOutOneIn = 8;

    readonly IChatModel? _model;
    readonly CostMeter _cost;
    readonly CbLibrary _library;
    readonly IClock _clock;
    readonly Random _rng;
    readonly TimeSpan _timeout;
    readonly object _gate = new();
    readonly List<CbLine> _recent = new();
    readonly List<string> _handles = new();
    readonly CbTopics _topics;
    DateTime? _backoffUntil, _lastDriver;
    volatile string? _problem;

    public CbRadio(IChatModel? model, CostMeter cost, CbLibrary library, CbVoices voices, CbScheduler scheduler, IClock clock,
        Random rng, TimeSpan? timeout = null)
    {
        _model = model; _cost = cost; _library = library; _voices = voices; Scheduler = scheduler; _clock = clock; _rng = rng;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
        _topics = new CbTopics(rng);
        _problem = model == null ? NoKeyProblem : null;
    }

    public CbScheduler Scheduler { get; }
    /// <summary>Settable: the app swaps in the real pool once the (slow) voice list is known.</summary>
    public CbVoices Voices { get => _voices; set => _voices = value; }
    volatile CbVoices _voices = null!;

    /// <summary>The last CB problem (shown in Settings), null when the last model call worked.</summary>
    public string? Problem => _problem;

    public bool ConversationActive
    {
        get { lock (_gate) return _lastDriver is { } t && _clock.Now - t < ConversationWindow; }
    }

    /// <summary>A line that was actually spoken: kept (last 10) as context for the next request.</summary>
    public void Heard(CbLine line)
    {
        lock (_gate)
        {
            _recent.Add(line);
            if (_recent.Count > RecentLines) _recent.RemoveRange(0, _recent.Count - RecentLines);
            _handles.Remove(line.Handle);
            _handles.Add(line.Handle);
            if (_handles.Count > RecentHandles) _handles.RemoveRange(0, _handles.Count - RecentHandles);
        }
    }

    IReadOnlyList<CbLine> Recent() { lock (_gate) return _recent.ToList(); }
    IReadOnlyList<string> Handles() { lock (_gate) return _handles.ToList(); }

    public async Task<CbBurst?> BackgroundAsync(TelemetrySnapshot s, CancellationToken ct)
    {
        var tags = CbPrompt.TagsFor(s);
        bool callOut;
        lock (_rng) callOut = s.TruckMake.Length > 0 && !ConversationActive && _rng.Next(CallOutOneIn) == 0;
        var lines = await AskAsync(s.Game, CbPrompt.Request(s, Recent(), null, callOut, _topics.Next(s.Game), Handles()), MaxBurstLines, ct).ConfigureAwait(false);
        if (lines == null) return _library.Pick(tags);
        var burst = new CbBurst(tags, lines, CallsDriver: callOut);
        _library.Save(burst);
        return burst;
    }

    public async Task<CbBurst> ReplyAsync(string driverSaid, TelemetrySnapshot s, CancellationToken ct)
    {
        driverSaid = (driverSaid ?? "").Trim();
        var recent = Recent();
        var handles = Handles();
        lock (_gate) _lastDriver = _clock.Now;
        if (driverSaid.Length > 0) Heard(new CbLine("You", driverSaid));
        var tags = CbPrompt.TagsFor(s);
        var lines = await AskAsync(s.Game, CbPrompt.Request(s, recent, driverSaid, false, usedHandles: handles), MaxReplyLines, ct, ignoreBackoff: true).ConfigureAwait(false);
        lines ??= new[] { BuiltInReply(s.Game) };
        return new CbBurst(tags, lines, AnswersDriver: true);
    }

    static CbLine BuiltInReply(string game) => game == "ETS2"
        ? new CbLine("Lorry Driver", "Say again, driver, you're very faint.")
        : new CbLine("Trucker", "Come again, driver, you're breaking up.");

    /// <summary>The model's lines, or null (no model, backing off, failed, timed out or unusable answer).</summary>
    /// <param name="ignoreBackoff">The driver asked: always try the model (a background outage must not mute the conversation).</param>
    async Task<IReadOnlyList<CbLine>?> AskAsync(string game, string request, int maxLines, CancellationToken ct, bool ignoreBackoff = false)
    {
        if (_model == null) return null;
        if (!ignoreBackoff) lock (_gate) if (_backoffUntil is { } until && _clock.Now < until) return null;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);
        try
        {
            var reply = await _model.CompleteAsync(CbPrompt.System(game), new[] { new ChatTurn("user", request) }, cts.Token).ConfigureAwait(false);
            _cost.Add(reply);
            var lines = CbPrompt.Parse(reply.Text, maxLines);
            if (lines != null) { _problem = null; lock (_gate) _backoffUntil = null; return lines; }
            _problem = UnusableProblem;   // the AI answered, just not usably: no backoff
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { }
        _problem = FailedProblem;
        lock (_gate) _backoffUntil = _clock.Now + Backoff;
        return null;
    }
}

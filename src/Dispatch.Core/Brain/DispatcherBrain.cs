using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Telemetry;

namespace Dispatch.Core.Brain;

/// <summary>Turns events and driver words into radio lines via the model, with built-in lines as fallback.
/// Exactly one model call per brain call; no retries.</summary>
public sealed class DispatcherBrain
{
    public const string NoKeyProblem = "No API key: using built-in lines";
    public const string FailedProblem = "AI not answering, using built-in lines";

    readonly IChatModel? _model;
    readonly RadioLog _log;
    readonly JobHistory _jobs;
    readonly CostMeter _cost;
    readonly TimeSpan _timeout;
    readonly Random _rng;
    volatile string? _problem;

    public DispatcherBrain(IChatModel? model, RadioLog log, JobHistory jobs, CostMeter cost, TimeSpan timeout, Random rng)
    {
        _model = model; _log = log; _jobs = jobs; _cost = cost; _timeout = timeout; _rng = rng;
        if (model == null) _problem = NoKeyProblem;
    }

    public string? Problem => _problem;

    /// <summary>The radio log this brain writes to (the session reads the lines it just logged from here).</summary>
    public RadioLog Log => _log;

    public async Task<string> LineForEventAsync(DispatchEvent e, Persona p, string driver, string units)
    {
        var history = _log.Recent(20, l => !RadioLog.IsCb(l));
        var request = PromptBuilder.EventRequest(e, PromptBuilder.Facts(e.Snapshot, units));
        var text = await TryModelAsync(PromptBuilder.System(p, driver), history, request, p.Game);
        if (text == null)
        {
            lock (_rng) text = FallbackLines.For(e, p, driver, _rng);
            if (text.Length == 0) return "";
        }
        _log.Add(new RadioLine(DateTime.UtcNow, e.Kind == EventKind.Chatter ? "chatter" : "dispatch", text, (e.Job ?? e.Snapshot.Job)?.Key));
        return text;
    }

    public async Task<string> ReplyToDriverAsync(string heard, TelemetrySnapshot s, Persona p, string driver, string units)
    {
        if (string.IsNullOrWhiteSpace(heard)) return "";   // nothing said: nothing logged, nothing sent
        heard = heard.Trim();
        // History is read before the driver's words are logged so they appear only once, in the request.
        var history = _log.Recent(20, l => !RadioLog.IsCb(l));
        var key = JobKey(s);
        _log.Add(new RadioLine(DateTime.UtcNow, "driver", heard, key));
        var text = await TryModelAsync(PromptBuilder.System(p, driver), history,
            PromptBuilder.DriverRequest(heard, PromptBuilder.Facts(s, units)), p.Game);
        if (text == null) lock (_rng) text = FallbackLines.DriverReply(driver, _rng);
        _log.Add(new RadioLine(DateTime.UtcNow, "dispatch", text, key));
        return text;
    }

    /// <summary>Logs and returns the built-in "say again" line for a press that produced no words. No model call.</summary>
    public string SayAgain(TelemetrySnapshot s, string driver)
    {
        var text = FallbackLines.SayAgain(driver);
        _log.Add(new RadioLine(DateTime.UtcNow, "dispatch", text, JobKey(s)));
        return text;
    }

    public async Task SummariseJobAsync(string jobKey, TelemetrySnapshot s, Persona p, string driver, string units)
    {
        var jobLines = _log.All.Where(l => l.JobKey == jobKey).ToList();
        var request = PromptBuilder.SummaryRequest(jobLines, PromptBuilder.Facts(s, units));
        var text = await TryModelAsync(PromptBuilder.System(p, driver), Array.Empty<RadioLine>(), request, p.Game, withJobs: false);
        if (!string.IsNullOrWhiteSpace(text))
            _jobs.Add(new JobSummary(DateTime.Now, p.Game, text));
    }

    static string? JobKey(TelemetrySnapshot s) => s.Job?.Key;

    /// <summary>Returns the model's text, or null when the fallback should be used (Problem is updated).</summary>
    async Task<string?> TryModelAsync(string system, IReadOnlyList<RadioLine> history, string request, string game, bool withJobs = true)
    {
        if (_model == null) { _problem = NoKeyProblem; return null; }

        var turns = BuildTurns(history, withJobs ? WithEarlierJobs(request, game) : request);
        using var cts = new CancellationTokenSource(_timeout);
        Task<ModelReply>? call = null;
        try
        {
            call = _model.CompleteAsync(system, turns, cts.Token);
            var done = await Task.WhenAny(call, Task.Delay(_timeout));
            if (done != call)
            {
                cts.Cancel();
                _ = call.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                _problem = FailedProblem;
                return null;
            }
            var reply = await call;
            var text = reply.Text?.Trim() ?? "";
            if (text.Length == 0) { _problem = FailedProblem; return null; }
            _cost.Add(reply);
            _problem = null;
            return text;
        }
        catch (Exception)
        {
            _problem = FailedProblem;
            return null;
        }
    }

    /// <summary>Prefixes the summaries of up to 5 earlier jobs in the same game (an ATS dispatcher never recalls ETS2 runs).</summary>
    string WithEarlierJobs(string request, string game)
    {
        var recent = _jobs.Recent(int.MaxValue)
            .Where(j => string.Equals(j.Game, game, StringComparison.OrdinalIgnoreCase))
            .TakeLast(5).ToList();
        if (recent.Count == 0) return request;
        return "Earlier jobs:\n" + string.Join("\n", recent.Select(j => "- " + j.Text)) + "\n\n" + request;
    }

    /// <summary>History lines become alternating turns (dispatch and chatter = assistant, driver = user),
    /// leading assistant turns dropped, same-role neighbours merged, then the request as the final user turn.</summary>
    static List<ChatTurn> BuildTurns(IReadOnlyList<RadioLine> history, string request)
    {
        var turns = new List<ChatTurn>();
        void Push(string role, string text)
        {
            if (turns.Count == 0 && role == "assistant") return;
            if (turns.Count > 0 && turns[^1].Role == role)
                turns[^1] = turns[^1] with { Text = turns[^1].Text + "\n" + text };
            else turns.Add(new ChatTurn(role, text));
        }
        foreach (var l in history)
            if (!string.IsNullOrWhiteSpace(l.Text) && l.Speaker is not ("cb" or "cb-driver"))   // the CB is not the dispatcher's conversation
                Push(l.Speaker == "driver" ? "user" : "assistant", l.Text);
        Push("user", request);
        return turns;
    }
}

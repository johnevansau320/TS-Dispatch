using Dispatch.Core.Brain;

namespace Dispatch.Tests;

public sealed class FakeChatModel : IChatModel
{
    public string Reply { get; set; } = "Mark, dispatch. Fake reply.";
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;
    public Exception? Throw { get; set; }
    public bool IgnoreCancellation { get; set; }
    public List<(string System, IReadOnlyList<ChatTurn> Turns)> Requests { get; } = new();
    public int Calls => Requests.Count;
    /// <summary>Runs inside each call, after it is counted (to act while the model is "writing").</summary>
    public Action? OnCall { get; set; }

    public async Task<ModelReply> CompleteAsync(string system, IReadOnlyList<ChatTurn> turns, CancellationToken ct)
    {
        Requests.Add((system, turns));
        OnCall?.Invoke();
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, IgnoreCancellation ? CancellationToken.None : ct);
        if (Throw != null) throw Throw;
        return new ModelReply(Reply, 100, 20, "claude-haiku-5-5");
    }
}

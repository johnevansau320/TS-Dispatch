namespace Dispatch.Core.Brain;

/// <summary>One conversation turn. Role is "user" or "assistant".</summary>
public sealed record ChatTurn(string Role, string Text);

public sealed record ModelReply(string Text, long InputTokens, long OutputTokens, string Model);

/// <summary>The model behind the dispatcher. Turns alternate user/assistant, start with user and end with user.</summary>
public interface IChatModel
{
    Task<ModelReply> CompleteAsync(string system, IReadOnlyList<ChatTurn> turns, CancellationToken ct);
}

using Anthropic;
using Anthropic.Models.Messages;
using Dispatch.Core.Brain;

namespace Dispatch.Ai;

/// <summary>IChatModel over the Anthropic Messages API. Effort low, no thinking field, no prefill.</summary>
public sealed class AnthropicChatModel : IChatModel
{
    readonly AnthropicClient _client;
    readonly string _model;

    public AnthropicChatModel(string apiKey, string model)
    {
        _client = new AnthropicClient { ApiKey = apiKey, MaxRetries = 1 };
        _model = model;
    }

    public async Task<ModelReply> CompleteAsync(string system, IReadOnlyList<ChatTurn> turns, CancellationToken ct)
    {
        var messages = new List<MessageParam>();
        foreach (var t in turns)
        {
            if (t.Role == "assistant") messages.Add(new AssistantMessageParam { Content = t.Text });
            else messages.Add(new UserMessageParam { Content = t.Text });
        }

        var response = await _client.Messages.Create(new MessageCreateParams
        {
            Model = _model,
            MaxTokens = 600,   // one to three radio sentences or a short job summary; caps the cost of a runaway reply
            OutputConfig = new OutputConfig { Effort = Effort.Low },
            System = new List<TextBlockParam> { new() { Text = system, CacheControl = new CacheControlEphemeral() } },
            Messages = messages,
        }, ct);

        if (response.StopReason == StopReason.Refusal)
            throw new InvalidOperationException("The model declined to answer.");

        var text = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(b => b.Text));
        return new ModelReply(text, response.Usage.InputTokens, response.Usage.OutputTokens, _model);
    }
}

namespace Dispatch.Core.Session;

public interface ITranscriber
{
    Task<string> TranscribeAsync(float[] samples16kMono, CancellationToken ct);
    bool Ready { get; }

    /// <summary>Why speech to text cannot work, or its latest failure (null when fine).</summary>
    string? Problem { get; }
}

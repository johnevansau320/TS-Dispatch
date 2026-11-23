namespace Dispatch.Core.Session;

public interface ISpeaker
{
    Task SpeakAsync(string text, string voice, CancellationToken ct);
    void Stop();
    bool Speaking { get; }
}

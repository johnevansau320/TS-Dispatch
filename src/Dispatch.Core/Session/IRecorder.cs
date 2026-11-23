namespace Dispatch.Core.Session;

public interface IRecorder
{
    void Start();
    float[] Stop();
    string? Problem { get; }
}

namespace Dispatch.Core.Telemetry;

/// <summary>Polls the TruckSim GPS telemetry server (http://{host}/api/ets2/telemetry). Never throws out of its loop.</summary>
public sealed class TelemetryClient : IDisposable
{
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(2) };
    readonly CancellationTokenSource stop = new();
    readonly string host;
    readonly TimeSpan interval;
    int started;

    public TelemetryClient(string host, TimeSpan interval)
    {
        this.host = host.Trim();
        this.interval = interval;
    }

    public event Action<TelemetrySnapshot>? Updated;
    public string Status { get; private set; } = "Starting";

    public void Start()
    {
        if (Interlocked.Exchange(ref started, 1) == 0) Task.Run(Loop);
    }

    async Task Loop()
    {
        while (!stop.IsCancellationRequested)
        {
            TelemetrySnapshot snap;
            try
            {
                string h = host.Contains(':') ? host : host + ":31377";
                string json = await http.GetStringAsync($"http://{h}/api/ets2/telemetry", stop.Token).ConfigureAwait(false);
                snap = TelemetryParser.Parse(json);
                Status = snap.Connected ? "Connected" : "Waiting for the game";
            }
            catch (Exception)
            {
                if (stop.IsCancellationRequested) return;
                snap = TelemetrySnapshot.Offline;
                Status = "Telemetry server not reachable";
            }
            try { Updated?.Invoke(snap); } catch (Exception) { /* a faulty subscriber must not stop polling */ }
            try { await Task.Delay(interval, stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        http.Dispose();
    }
}

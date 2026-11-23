using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Dispatch.Core.Tablet;

/// <summary>
/// Read-only LAN server for the tablet mirror: GET /state returns the last published JSON. It reads only a volatile
/// string and never calls into the session, speaker, input or brain. Plain TCP, so it needs no administrator rights.
/// </summary>
public sealed class TabletServer : IDisposable
{
    private readonly int requestedPort;
    private readonly TimeSpan retryEvery;
    private readonly CancellationTokenSource stop = new();
    private readonly object gate = new();
    private TcpListener? listener;
    private bool retrying;
    private volatile string json = "{\"seq\":0}";
    private volatile string? problem;

    /// <param name="retryEvery">When the port can't be bound, how often to try again in the background (default 5 s),
    /// so the mirror comes back by itself once whatever held the port lets go.</param>
    public TabletServer(int port, TimeSpan? retryEvery = null)
    {
        requestedPort = port; Port = port;
        this.retryEvery = retryEvery ?? TimeSpan.FromSeconds(5);
    }

    public string? Problem { get => problem; private set => problem = value; }

    /// <summary>The requested port; after a successful Start, the port actually bound (differs only for port 0).</summary>
    public int Port { get; private set; }

    public void Publish(string state) => json = state;

    public bool Start()
    {
        if (TryBind()) return true;
        lock (gate)
        {
            if (retrying || stop.IsCancellationRequested) return false;
            retrying = true;
        }
        _ = Task.Run(RetryLoop);
        return false;
    }

    private async Task RetryLoop()
    {
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(retryEvery, stop.Token); } catch { return; }
            if (TryBind()) return;
        }
    }

    private bool TryBind()
    {
        lock (gate)
        {
            if (listener != null) return true;      // already running: never leak a second listener
            if (stop.IsCancellationRequested) return false;
            try
            {
                listener = new TcpListener(IPAddress.Any, requestedPort);
                listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
                listener.Start();
                Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            catch (Exception e)
            {
                Problem = e is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
                    ? $"Tablet server: port {requestedPort} is in use"
                    : "Tablet server: " + e.Message;
                try { listener?.Stop(); } catch { }
                listener = null;
                return false;
            }
            Problem = null;
            var l = listener;
            _ = Task.Run(() => AcceptLoop(l));
            return true;
        }
    }

    private async Task AcceptLoop(TcpListener l)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var c = await l.AcceptTcpClientAsync(stop.Token);
                _ = Task.Run(() => Handle(c));
            }
            catch
            {
                if (stop.IsCancellationRequested) return;
                try { await Task.Delay(100, stop.Token); } catch { return; }
            }
        }
    }

    private async Task Handle(TcpClient c)
    {
        try
        {
            using (c)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var stream = c.GetStream();
                var line = await ReadRequestLine(stream, timeout.Token);
                if (line == null) return;
                var parts = line.Split(' ');
                var method = parts.Length > 0 ? parts[0] : "";
                var target = parts.Length > 1 ? parts[1] : "";
                var q = target.IndexOf('?');
                var path = q >= 0 ? target[..q] : target;

                if (method == "GET" && path == "/state")
                    await Respond(stream, "200 OK", "application/json; charset=utf-8", json, timeout.Token);
                else if (method == "GET" && path == "/")
                    await Respond(stream, "200 OK", "text/plain; charset=utf-8", "Dispatch tablet server", timeout.Token);
                else
                    await Respond(stream, "404 Not Found", "text/plain; charset=utf-8", "Not found", timeout.Token);

                // graceful close, so Windows sends FIN rather than RST and the client keeps the response
                try { c.Client.Shutdown(SocketShutdown.Send); } catch { }
            }
        }
        catch
        {
            // one bad connection never matters
        }
    }

    /// <summary>Reads up to the first CRLF (max 4 KB); the rest of the headers are ignored.</summary>
    private static async Task<string?> ReadRequestLine(NetworkStream s, CancellationToken ct)
    {
        var buf = new byte[4096];
        int n = 0;
        while (n < buf.Length)
        {
            int r = await s.ReadAsync(buf.AsMemory(n, buf.Length - n), ct);
            if (r == 0) return null;
            n += r;
            int eol = Array.IndexOf(buf, (byte)'\n', 0, n);
            if (eol >= 0) return Encoding.ASCII.GetString(buf, 0, eol).TrimEnd('\r');
        }
        return null;
    }

    private static async Task Respond(NetworkStream s, string status, string contentType, string body, CancellationToken ct)
    {
        var data = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {status}\r\nContent-Type: {contentType}\r\nContent-Length: {data.Length}\r\n" +
                   "Cache-Control: no-store\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        await s.WriteAsync(data, ct);
        await s.FlushAsync(ct);
    }

    /// <summary>IPv4 addresses of up, non-loopback interfaces, private ranges first.</summary>
    public static IReadOnlyList<string> LocalAddresses()
    {
        var found = new List<IPAddress>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    var a = ua.Address;
                    if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)) found.Add(a);
                }
            }
        }
        catch (Exception) { }
        return found.OrderBy(a => IsPrivate(a) ? 0 : 1).Select(a => a.ToString()).Distinct().ToList();
    }

    private static bool IsPrivate(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    public void Dispose()
    {
        lock (gate)
        {
            try { stop.Cancel(); } catch { }
            try { listener?.Stop(); } catch { }
        }
    }
}

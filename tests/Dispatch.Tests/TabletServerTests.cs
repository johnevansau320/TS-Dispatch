using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Dispatch.Core.Tablet;

namespace Dispatch.Tests;

public class TabletServerTests
{
    private static HttpClient Client() => new() { Timeout = TimeSpan.FromSeconds(5) };

    [Fact]
    public async Task ServesPublishedJson()
    {
        using var server = new TabletServer(0);
        Assert.True(server.Start(), server.Problem);
        server.Publish("{\"seq\":5}");
        using var http = Client();
        using var r = await http.GetAsync($"http://127.0.0.1:{server.Port}/state");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/json", r.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", r.Content.Headers.ContentType?.CharSet);
        Assert.Equal("{\"seq\":5}", await r.Content.ReadAsStringAsync());
        Assert.Contains("no-store", r.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task ServesSeqZeroBeforeFirstPublish()
    {
        using var server = new TabletServer(0);
        Assert.True(server.Start(), server.Problem);
        using var http = Client();
        Assert.Equal("{\"seq\":0}", await http.GetStringAsync($"http://127.0.0.1:{server.Port}/state"));
    }

    [Fact]
    public async Task RootAndNotFound()
    {
        using var server = new TabletServer(0);
        Assert.True(server.Start(), server.Problem);
        using var http = Client();
        using var root = await http.GetAsync($"http://127.0.0.1:{server.Port}/");
        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
        Assert.Contains("Dispatch tablet server", await root.Content.ReadAsStringAsync());
        using var x = await http.GetAsync($"http://127.0.0.1:{server.Port}/x");
        Assert.Equal(HttpStatusCode.NotFound, x.StatusCode);
    }

    [Fact]
    public void SecondStartDoesNotLeakFirstListener()
    {
        var first = new TabletServer(0);
        Assert.True(first.Start(), first.Problem);
        int p = first.Port;
        Assert.True(first.Start());          // no-op, same listener
        Assert.Equal(p, first.Port);
        using (var second = new TabletServer(p))
        {
            Assert.False(second.Start());
            Assert.Equal($"Tablet server: port {p} is in use", second.Problem);
        }
        first.Dispose();                      // releases the one and only listener
        using var third = new TabletServer(p);
        Assert.True(third.Start(), third.Problem);
    }

    [Fact]
    public void PortInUseReportsProblem()
    {
        var holder = new TcpListener(IPAddress.Any, 0);
        holder.Start();
        try
        {
            int p = ((IPEndPoint)holder.LocalEndpoint).Port;
            using var server = new TabletServer(p);
            Assert.False(server.Start());
            Assert.Equal($"Tablet server: port {p} is in use", server.Problem);
        }
        finally { holder.Stop(); }
    }

    [Fact]
    public async Task PortFreedLater_ServerTakesItOver()
    {
        var holder = new TcpListener(IPAddress.Any, 0);
        holder.Start();
        int p = ((IPEndPoint)holder.LocalEndpoint).Port;
        using var server = new TabletServer(p, TimeSpan.FromMilliseconds(200));
        Assert.False(server.Start());
        Assert.Equal($"Tablet server: port {p} is in use", server.Problem);
        server.Publish("{\"seq\":7}");
        holder.Stop();                        // e.g. the other copy of the app was closed

        using var http = Client();
        var sw = Stopwatch.StartNew();
        string? body = null;
        while (sw.Elapsed < TimeSpan.FromSeconds(5))
        {
            try { body = await http.GetStringAsync($"http://127.0.0.1:{p}/state"); break; }
            catch (HttpRequestException) { await Task.Delay(100); }
        }
        Assert.Equal("{\"seq\":7}", body);
        Assert.Null(server.Problem);
    }

    [Fact]
    public async Task DisposedServer_StopsRetrying()
    {
        var holder = new TcpListener(IPAddress.Any, 0);
        holder.Start();
        int p = ((IPEndPoint)holder.LocalEndpoint).Port;
        var server = new TabletServer(p, TimeSpan.FromMilliseconds(100));
        Assert.False(server.Start());
        server.Dispose();
        holder.Stop();
        await Task.Delay(500);
        using var again = new TabletServer(p);   // nobody grabbed it after Dispose
        Assert.True(again.Start(), again.Problem);
    }

    [Fact]
    public async Task SilentClientDoesNotBlockOthers()
    {
        using var server = new TabletServer(0);
        Assert.True(server.Start(), server.Problem);
        using var silent = new TcpClient();
        await silent.ConnectAsync(IPAddress.Loopback, server.Port);
        server.Publish("{\"seq\":1}");
        using var http = Client();
        var sw = Stopwatch.StartNew();
        var body = await http.GetStringAsync($"http://127.0.0.1:{server.Port}/state");
        Assert.Equal("{\"seq\":1}", body);
        Assert.True(sw.ElapsedMilliseconds < 1000);
    }

    [Fact]
    public void LocalAddresses_AreIpv4NonLoopback()
    {
        foreach (var a in TabletServer.LocalAddresses())
        {
            Assert.True(IPAddress.TryParse(a, out var ip));
            Assert.Equal(AddressFamily.InterNetwork, ip!.AddressFamily);
            Assert.False(IPAddress.IsLoopback(ip));
        }
    }
}

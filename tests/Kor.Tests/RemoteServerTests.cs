using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Kor.Core;

namespace Kor.Tests;

public sealed class RemoteServerTests : IDisposable
{
    private const string Token = "a1b2c3";
    private readonly RemoteServer _server = new(0, Token, () => "{\"ok\":true}");
    private readonly HttpClient _http = new(new HttpClientHandler { UseProxy = false });
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private string Url(string path) => $"http://127.0.0.1:{_server.Port}{path}";

    public void Dispose() { _http.Dispose(); _server.Dispose(); }

    [Theory]
    [InlineData("/", 401)]
    [InlineData("/api/data?t=yanlis", 401)]
    [InlineData("/api/data?t=", 401)]
    [InlineData("/yok?t=" + Token, 404)]
    [InlineData("/api/data?t=" + Token, 200)]
    public async Task Token_is_required(string path, int status)
    {
        using var r = await _http.GetAsync(Url(path), Ct);
        Assert.Equal(status, (int)r.StatusCode);
    }

    [Fact]
    public async Task Page_is_served_with_security_headers()
    {
        using var r = await _http.GetAsync(Url("/?t=" + Token), Ct);
        Assert.Contains("<title>Kor</title>", await r.Content.ReadAsStringAsync(Ct));
        Assert.Contains("default-src 'none'", r.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-referrer", r.Headers.GetValues("Referrer-Policy").Single());
    }

    [Fact]
    public async Task Writing_is_not_allowed()
    {
        using var r = await _http.PostAsync(Url("/api/data?t=" + Token), new StringContent("x"), Ct);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, r.StatusCode);
    }

    [Fact]
    public async Task Idle_connections_are_capped_and_the_server_recovers()
    {
        var idle = new List<TcpClient>();
        for (var i = 0; i < 40; i++)
        {
            var c = new TcpClient();
            await c.ConnectAsync(IPAddress.Loopback, _server.Port, Ct);
            idle.Add(c);
        }
        // Sınırın üstündeki bağlantı hemen kapatılır
        var buffer = new byte[1];
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        soon.CancelAfter(2000);
        int read;
        try { read = await idle[^1].GetStream().ReadAsync(buffer, soon.Token); }
        catch (System.IO.IOException) { read = 0; }
        Assert.Equal(0, read);

        foreach (var c in idle) c.Dispose();
        await Task.Delay(300, Ct);
        Assert.Equal("{\"ok\":true}", await _http.GetStringAsync(Url("/api/data?t=" + Token), Ct));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.1.5", true)]
    [InlineData("10.2.3.4", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("100.64.0.1", true)]
    [InlineData("::ffff:192.168.1.5", true)]
    [InlineData("fe80::1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("2001:4860:4860::8888", false)]
    public void Only_private_addresses_are_local(string ip, bool expected)
        => Assert.Equal(expected, RemoteServer.IsLocalNetwork(new IPEndPoint(IPAddress.Parse(ip), 1)));

    [Fact]
    public void Qr_code_is_generated() => Assert.True(RemoteServer.Qr("http://192.168.1.5:8765/?t=" + Token, light: true)!.PixelWidth > 100);
}

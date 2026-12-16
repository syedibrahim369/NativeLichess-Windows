using System.Net;
using System.Text;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Lichess.OAuth;

namespace NativeLichess.Chess.Tests;

public class LichessClientTests
{
    /// <summary>Records the request and returns a canned response.</summary>
    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task RequestsAskForHttp3AndSendTheToken()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, """{"id":"bob","username":"Bob","title":"FM","perfs":{"blitz":{"games":10,"rating":2100,"rd":60,"prog":12}}}""");
        using var client = new LichessClient(handler) { Token = "lip_secret" };

        User user = await client.AccountAsync();

        Assert.Equal("FM Bob", user.DisplayName);
        Assert.Equal(2100, user.PerfFor("blitz")?.Rating);
        Assert.Equal(HttpVersion.Version30, handler.Request!.Version);
        Assert.Equal(HttpVersionPolicy.RequestVersionExact, handler.Request.VersionPolicy);
        Assert.Equal("Bearer lip_secret", handler.Request.Headers.Authorization?.ToString());
        Assert.Equal("https://lichess.org/api/account", handler.Request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task ErrorsCarryTheStatusAndLichessMessage()
    {
        using var client = new LichessClient(new FakeHandler(HttpStatusCode.Unauthorized, """{"error":"No such token"}"""));
        var ex = await Assert.ThrowsAsync<LichessException>(() => client.AccountAsync());
        Assert.True(ex.IsUnauthorized);
        Assert.Equal("No such token", ex.ServerMessage);

        using var limited = new LichessClient(new FakeHandler((HttpStatusCode)429, "{}"));
        var rateLimited = await Assert.ThrowsAsync<LichessException>(() => limited.AccountAsync());
        Assert.Contains("rate-limiting", rateLimited.Message);
    }

    [Fact]
    public async Task FormsAndQueriesAreEncoded()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, "{}");
        using var client = new LichessClient(handler);
        await client.PostAsync("/api/challenge/ai", [new("level", "3"), new("color", "white"), new("clock.limit", "600")]);
        Assert.Equal("level=3&color=white&clock.limit=600", handler.RequestBody);

        var request = client.MakeRequest("/api/cloud-eval", query: [new("fen", "8/8/8/8/8/8/8/K6k w - - 0 1")]);
        Assert.Equal("?fen=8%2F8%2F8%2F8%2F8%2F8%2F8%2FK6k%20w%20-%20-%200%201", request.RequestUri!.Query);
        Assert.Null(request.Headers.Authorization);
    }

    [Fact]
    public void PkceChallengeIsSha256Base64Url()
    {
        string verifier = LichessOAuth.RandomString(64);
        Assert.Equal(64, verifier.Length);
        Assert.Matches("^[A-Za-z0-9._~-]+$", verifier);

        // RFC 7636 appendix B example.
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", LichessOAuth.ChallengeFor("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));

        var url = LichessOAuth.AuthorizationUrl("http://127.0.0.1:5000/callback", "abc", "xyz").AbsoluteUri;
        Assert.StartsWith("https://lichess.org/oauth?response_type=code&client_id=native-lichess-windows", url);
        Assert.Contains("redirect_uri=http%3A%2F%2F127.0.0.1%3A5000%2Fcallback", url);
        Assert.Contains("scope=preference%3Aread%20challenge%3Aread", url);
    }

    [Fact]
    public async Task LoopbackListenerReturnsTheCallbackQuery()
    {
        using var listener = new LoopbackRedirectListener();
        Assert.StartsWith("http://127.0.0.1:", listener.RedirectUri);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var waiting = listener.WaitForCallbackAsync(cts.Token);

        using var http = new HttpClient();
        var favicon = await http.GetAsync(listener.RedirectUri.Replace("/callback", "/favicon.ico"), cts.Token);
        Assert.Equal(HttpStatusCode.NotFound, favicon.StatusCode);

        var page = await http.GetStringAsync(listener.RedirectUri + "?code=abc123&state=s%20t", cts.Token);
        var query = await waiting;
        Assert.Equal("abc123", query["code"]);
        Assert.Equal("s t", query["state"]);
        Assert.Contains("Signed in to NativeLichess", page);
    }

    /// <summary>
    /// Talks to the real lichess.org. Runs only when NATIVELICHESS_NETWORK_TESTS=1,
    /// so the normal test run works offline.
    /// </summary>
    [Fact]
    public async Task LiveRequestUsesHttp3()
    {
        if (Environment.GetEnvironmentVariable("NATIVELICHESS_NETWORK_TESTS") != "1") return;

        Assert.True(LichessClient.IsHttp3Supported, "QUIC is not supported on this machine.");
        using var client = new LichessClient();
        var user = await client.UserAsync("lichess");
        Assert.Equal("lichess", user.Id);
        Assert.Equal(3, client.LastHttpVersion?.Major);
    }
}

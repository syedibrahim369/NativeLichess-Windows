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

        using var noScope = new LichessClient(new FakeHandler(HttpStatusCode.Forbidden,
            """{"error":"Missing scope: challenge:write || bot:play || board:play"}"""));
        var forbidden = await Assert.ThrowsAsync<LichessException>(() => noScope.AccountAsync());
        Assert.True(forbidden.IsMissingScope);
        Assert.Equal(LichessException.MissingScopeHelp, forbidden.ShortMessage);

        using var refused = new LichessClient(new FakeHandler(HttpStatusCode.BadRequest, """{"error":"Not your turn"}"""));
        var badRequest = await Assert.ThrowsAsync<LichessException>(() => refused.AccountAsync());
        Assert.False(badRequest.IsMissingScope);
        Assert.Equal("Not your turn", badRequest.ShortMessage);
    }

    [Fact]
    public async Task TokenScopesAreReadFromTokenTest()
    {
        var handler = new FakeHandler(HttpStatusCode.OK,
            """{"lip_abc":{"scopes":"preference:read,puzzle:read","userId":"someone","expires":null}}""");
        using var client = new LichessClient(handler) { Token = "lip_abc" };
        var scopes = await client.TokenScopesAsync();

        Assert.Equal(["preference:read", "puzzle:read"], scopes!.Order());
        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("/api/token/test", handler.Request.RequestUri!.AbsolutePath);
        Assert.Equal("lip_abc", handler.RequestBody);
        Assert.Null(handler.Request.Headers.Authorization);

        using var unknown = new LichessClient(new FakeHandler(HttpStatusCode.OK, """{"lip_x":null}""")) { Token = "lip_x" };
        Assert.Null(await unknown.TokenScopesAsync());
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

    [Fact]
    public async Task CloudEvalDecodesAndTreats404AsNone()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, """
            {"fen":"rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1","knodes":13683,"depth":22,
             "pvs":[{"moves":"e2e4 e7e5 g1f3","cp":18},{"moves":"d2d4 d7d5","cp":13}]}
            """);
        using var client = new LichessClient(handler);
        var eval = await client.CloudEvalAsync("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", multiPv: 2);
        Assert.NotNull(eval);
        Assert.Equal(22, eval.Depth);
        Assert.Equal("+0.2", eval.Pvs[0].Label);
        Assert.Equal(["e2e4", "e7e5", "g1f3"], eval.Pvs[0].UciMoves);
        Assert.Contains("multiPv=2", handler.Request!.RequestUri!.Query);

        using var empty = new LichessClient(new FakeHandler(HttpStatusCode.NotFound, """{"error":"No cloud evaluation available for that position"}"""));
        Assert.Null(await empty.CloudEvalAsync("8/8/8/8/8/8/8/K6k w - - 0 1"));
    }

    [Fact]
    public void EvalBarAndLabelsMatchLichess()
    {
        Assert.Equal(0.5, EvalMath.WhiteShare(0, null));
        Assert.Equal(1, EvalMath.WhiteShare(null, 3));
        Assert.Equal(0, EvalMath.WhiteShare(null, -1));
        Assert.InRange(EvalMath.WhiteShare(300, null), 0.74, 0.76);
        Assert.Equal(1 - EvalMath.WhiteShare(150, null), EvalMath.WhiteShare(-150, null), 9);

        Assert.Equal("+1.5", EvalMath.Label(150, null));
        Assert.Equal("-0.3", EvalMath.Label(-34, null));
        Assert.Equal("0.0", EvalMath.Label(-4, null));
        Assert.Equal("#-2", EvalMath.Label(null, -2));
    }

    [Fact]
    public void UciLinesBecomeNumberedSan()
    {
        var start = Position.FromFen("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1");
        Assert.Equal("1. e4 e5 2. Nf3", start.SanLine(["e2e4", "e7e5", "g1f3", "b8c6"], limit: 3));

        var italian = Position.FromFen("r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R w KQkq - 2 3");
        var black = italian.Play(italian.ParseUci("f1c4")!.Value);
        Assert.Equal("3... Nf6 4. O-O", black.SanLine(["g8f6", "e1g1"]));
        Assert.Equal("1. e4", start.SanLine(["e2e4", "e2e4", "g1f3"])); // stops at the first illegal move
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

        var eval = await client.CloudEvalAsync("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1");
        Assert.NotNull(eval);
        Assert.NotEmpty(eval.Pvs);
        Assert.NotNull(Position.FromFen("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1").ParseUci(eval.Pvs[0].UciMoves[0]));

        // Read-only lobby lookups (no games or challenges are created).
        var names = await client.AutocompleteAsync("thibault");
        Assert.Contains(names, u => string.Equals(u.Id, "thibault", StringComparison.OrdinalIgnoreCase));
        var bots = await client.OnlineBotsAsync(5);
        Assert.All(bots, b => Assert.False(string.IsNullOrEmpty(b.Username)));

        // TV: the first line of the feed is the featured game.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var tv = new NativeLichess.Lichess.Tv.TvFeedState();
        await foreach (string line in client.TvFeedAsync("best", cts.Token))
        {
            if (tv.HandleLine(line)) break;
        }
        Assert.False(string.IsNullOrEmpty(tv.GameId));
        Assert.NotNull(tv.White);
        Assert.NotNull(tv.Black);

        // Puzzle of the day: the game parses and the first solution move is legal.
        var daily = NativeLichess.Lichess.Puzzles.PuzzleSession.Create(await client.DailyPuzzleAsync());
        Assert.True(daily.IsPlayersTurn);
        Assert.NotNull(daily.Line.Current.ParseUci(daily.Solution[0]));

        // A batch of fork puzzles: several different ones, all playable.
        var batch = await client.PuzzleBatchAsync("fork", 5);
        Assert.True(batch.Select(p => p.Puzzle.Id).Distinct().Count() >= 2);
        Assert.All(batch, p => Assert.True(NativeLichess.Lichess.Puzzles.PuzzleSession.Create(p).IsPlayersTurn));

        // Players: a profile, its rating history, recent games and the leaderboards.
        var history = await client.RatingHistoryAsync("thibault");
        Assert.Contains(history, h => h.Entries.Count > 1);
        var games = await client.UserGamesAsync("thibault", 3);
        Assert.NotEmpty(games);
        Assert.All(games, g => Assert.False(string.IsNullOrEmpty(g.Id)));
        var boards = await client.LeaderboardsAsync();
        Assert.True(boards["blitz"].Count >= 10);
        Assert.True(boards["blitz"][0].Rating("blitz") > 2500);
    }

    [Fact]
    public void PlayerDataDecodes()
    {
        var history = LichessClient.Decode<List<RatingHistory>>("""[{"name":"Blitz","points":[[2024,0,31,1500],[2023,11,1,1480]]},{"name":"Bullet","points":[]}]"""u8.ToArray());
        Assert.Equal(new DateTime(2023, 12, 1), history[0].Entries[0].Date); // months are 0-based, and sorted
        Assert.Equal(1500, history[0].Entries[1].Rating);
        Assert.Empty(history[1].Entries);

        var game = LichessClient.Decode<GameExport>("""
            {"id":"abc","rated":true,"variant":"standard","speed":"blitz","perf":"blitz","createdAt":1700000000000,"status":"mate",
             "players":{"white":{"user":{"name":"Alice","id":"alice"},"rating":1500,"ratingDiff":6},"black":{"aiLevel":3}},
             "winner":"white","opening":{"eco":"C20","name":"King's Pawn Game"},"moves":"e4 e5","clock":{"initial":180,"increment":2}}
            """u8.ToArray());
        Assert.Equal("win", game.ResultFor("alice"));
        Assert.Equal("Stockfish level 3", game.Players.Black.DisplayName);
        Assert.Equal("King's Pawn Game", game.Opening!.Name);

        var boards = LichessClient.Decode<Dictionary<string, List<LeaderboardUser>>>("""{"bullet":[{"id":"a","username":"A","title":"GM","perfs":{"bullet":{"rating":3200,"progress":5}}}]}"""u8.ToArray());
        Assert.Equal(3200, boards["bullet"][0].Rating("bullet"));
    }
}

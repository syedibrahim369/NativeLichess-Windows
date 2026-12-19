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

    /// <summary>Refuses a token for a missing permission, and answers anonymous requests.</summary>
    private sealed class ScopeHandler(string body) : HttpMessageHandler
    {
        public List<bool> Authorized { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            bool auth = request.Headers.Authorization is not null;
            Authorized.Add(auth);
            return Task.FromResult(auth
                ? new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"error":"Missing scope: study:read"}""", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task PublicReadsWorkWithATokenMissingTheirPermission()
    {
        var handler = new ScopeHandler("""{"tour":{"id":"t1","name":"Open"},"rounds":[{"id":"r1","name":"Round 1"}]}""");
        using var client = new LichessClient(handler) { Token = "lip_old" };
        var ev = await client.BroadcastAsync("t1");
        Assert.Equal("Open", ev.Tour.Name);
        Assert.Equal([true, false], handler.Authorized);

        var studies = new ScopeHandler("{\"id\":\"s1\",\"name\":\"One\"}\n{\"id\":\"s2\",\"name\":\"Two\"}\n");
        using var reader = new LichessClient(studies) { Token = "lip_old" };
        Assert.Equal(["s1", "s2"], (await reader.StudiesByAsync("bob")).Select(s => s.Id));

        // Signed out: one anonymous request.
        var anonymous = new ScopeHandler("""{"tour":{"id":"t1"},"rounds":[]}""");
        using var guest = new LichessClient(anonymous);
        await guest.BroadcastAsync("t1");
        Assert.Equal([false], anonymous.Authorized);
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
        // Lichess sometimes answers with an empty history for a player, so ask a few.
        var history = new List<RatingHistory>();
        foreach (string name in new[] { "thibault", "DrNykterstein", "penguingim1" })
        {
            history = await client.RatingHistoryAsync(name);
            if (history.Any(h => h.Entries.Count > 1)) break;
        }
        Assert.Contains(history, h => h.Entries.Count > 1);
        var games = await client.UserGamesAsync("thibault", 3);
        Assert.NotEmpty(games);
        Assert.All(games, g => Assert.False(string.IsNullOrEmpty(g.Id)));
        var boards = await client.LeaderboardsAsync();
        Assert.True(boards["blitz"].Count >= 10);
        Assert.True(boards["blitz"][0].Rating("blitz") > 2500);

        // Opening explorer (masters needs no sign-in): 1.e4 is answered mostly by c5 and e5, and a
        // top game downloads as PGN that the parser reads.
        var explorer = await client.ExplorerAsync(ExplorerSource.Masters, "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1");
        Assert.True(explorer.Total > 100_000);
        Assert.Equal("c5", explorer.MoveList[0].San);
        Assert.NotEmpty(explorer.GameList);
        string pgn = await client.ExplorerGamePgnAsync(ExplorerSource.Masters, explorer.GameList[0].Id);
        Assert.True(Pgn.Parse(pgn).PlyCount > 1);

        // Community, all read-only: arenas, broadcasts, studies, and players' status.
        var arenas = await client.ArenasAsync();
        Assert.NotEmpty(arenas.Created!.Concat(arenas.Started!));
        var someArena = (arenas.Started!.Count > 0 ? arenas.Started : arenas.Created!)[0];
        Assert.NotNull(someArena.Clock);
        var arena = await client.ArenaAsync(someArena.Id);
        Assert.Equal(someArena.Id, arena.Id);
        Assert.NotNull(arena.Standing);

        var broadcasts = await client.BroadcastsAsync();
        var entry = broadcasts.Active!.Concat(broadcasts.Past?.CurrentPageResults ?? []).First(e => e.Round is not null);
        Assert.False(string.IsNullOrEmpty(entry.Tour.Name));
        var withRounds = await client.BroadcastAsync(entry.Tour.Id);
        Assert.NotEmpty(withRounds.Rounds!);
        var round = await client.BroadcastRoundAsync(entry.Round!.Id);
        Assert.Equal(entry.Round.Id, round.Round.Id);
        if (round.Games is { Count: > 0 } broadcastGames)
        {
            string gamePgn = await client.BroadcastGamePgnAsync(round.Round.Id, broadcastGames[0].Id);
            Assert.Contains("[White ", gamePgn);
        }

        var studies = await client.StudiesByAsync("thibault");
        Assert.NotEmpty(studies);
        string studyPgn = await client.StudyPgnAsync(studies[0].Id);
        var chapters = Pgn.SplitGames(studyPgn);
        Assert.NotEmpty(chapters);
        Pgn.Parse(chapters[0]);

        var statuses = await client.UserStatusAsync(["thibault", "DrNykterstein"]);
        Assert.Equal(2, statuses.Count);
        Assert.Contains(statuses, s => s.Title == "GM");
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

    [Fact]
    public void ExplorerDecodes()
    {
        var r = LichessClient.Decode<ExplorerResult>("""
            {"white":431551,"draws":610338,"black":326236,
             "moves":[{"uci":"c7c5","san":"c5","averageRating":2396,"white":194269,"draws":273851,"black":159166,"game":null,
                       "opening":{"eco":"B20","name":"Sicilian Defense"}}],
             "topGames":[{"uci":"c7c5","id":"dfYKaW8J","winner":null,"black":{"name":"Nakamura, Hi","rating":2816},
                          "white":{"name":"Carlsen, M.","rating":2839},"year":2025,"month":"2025-10"}],
             "opening":{"eco":"B00","name":"King's Pawn"}}
            """u8.ToArray());
        Assert.Equal(1_368_125, r.Total);
        Assert.Equal("c5", r.MoveList[0].San);
        var (white, draws, black) = r.MoveList[0].Percentages();
        Assert.Equal(100, white + draws + black);
        Assert.Equal((31, 44, 25), (white, draws, black));
        Assert.Equal("½-½", r.GameList[0].Result);
        Assert.Equal("Carlsen, M.", r.GameList[0].White.Name);
        Assert.Equal("B00", r.Opening!.Eco);

        // A position no game reached: no moves, no top games, no opening.
        var empty = LichessClient.Decode<ExplorerResult>("""{"white":0,"draws":0,"black":0,"moves":[],"topGames":[]}"""u8.ToArray());
        Assert.Empty(empty.MoveList);
        Assert.Null(empty.Opening);
        Assert.Equal((0, 0, 0), new ExplorerMove("e2e4", "e4", null, 0, 0, 0).Percentages());
    }
}

using NativeLichess.Lichess.Engine;

namespace NativeLichess.Chess.Tests;

public class GameReviewTests
{
    private static PositionEval Cp(int cp, string? best = null, int? second = null) =>
        new(EngineScore.Centipawns(cp), best, second is int s ? EngineScore.Centipawns(s) : null, []);

    private static PositionEval Mate(int n, string? best = null) => new(EngineScore.MateIn(n), best, null, []);

    private static Game FromSan(string san, string? fen = null)
    {
        var game = fen is null ? new Game() : new Game(Position.FromFen(fen));
        foreach (string move in san.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            Assert.True(game.TryPlaySan(move), move);
        return game;
    }

    private static GameReview Review(Game game, params PositionEval?[] evals)
    {
        var review = new GameReview(game);
        for (int ply = 0; ply < evals.Length; ply++)
            if ((evals[ply] ?? PositionEval.ForFinished(game.Positions[ply])) is PositionEval e) review.SetEval(ply, e);
        return review;
    }

    [Fact]
    public void LabelsBestMovesAndABlunderIntoMate()
    {
        var game = FromSan("e4 e5 Qh5 Nc6 Bc4 Nf6 Qxf7#");
        var review = Review(game,
            Cp(30, "e2e4"), Cp(30, "e7e5"), Cp(30, "g1f3"), Cp(10, "g7g6"),
            Cp(20, "f1c4"), Cp(20, "g7g6"), Mate(1, "h5f7"), null);

        Assert.True(review.IsComplete);
        Assert.Equal(MoveLabel.Best, review.Label(0));
        Assert.Equal(MoveLabel.Best, review.Label(1));
        Assert.Equal(MoveLabel.Excellent, review.Label(2)); // Qh5 instead of Nf3: a little worse
        Assert.Equal(MoveLabel.Best, review.Label(4));
        Assert.Equal(MoveLabel.Blunder, review.Label(5));
        Assert.Equal(MoveLabel.Best, review.Label(6));
        Assert.Equal("Nf6 is a blunder. White now has mate in 1. g6 was best.", review.Explain(5));
        Assert.Equal(1, review.Count(MoveLabel.Blunder, Color.Black));
        Assert.Equal(0, review.Count(MoveLabel.Blunder, Color.White));
        Assert.True(review.Accuracy(Color.White) > 95);
        Assert.True(review.Accuracy(Color.Black) < review.Accuracy(Color.White));
    }

    [Fact]
    public void MissingTheOpponentsBlunderIsAMiss()
    {
        var game = FromSan("e4 e5 Qh5 Nc6 Bc4 Nf6 d3");
        var review = Review(game,
            Cp(30, "e2e4"), Cp(30, "e7e5"), Cp(10, "g1f3"), Cp(10, "g7g6"),
            Cp(20, "f1c4"), Cp(20, "g7g6"), Mate(1, "h5f7"), Cp(50, "f6h5"));

        Assert.Equal(MoveLabel.Miss, review.Label(6));
        Assert.Equal("d3 misses the chance Black just gave. White had a forced mate. Qxf7# was best.", review.Explain(6));
    }

    [Fact]
    public void TheOnlyGoodMoveIsGreat()
    {
        var game = FromSan("e4 e5 Nf3");
        // Nf3 is best, and the next best move would have been far worse.
        var review = Review(game, Cp(30, "e2e4"), Cp(30, "e7e5"), Cp(40, "g1f3", second: -300), Cp(40));
        Assert.Equal(MoveLabel.Great, review.Label(2));
        Assert.Equal("Nf3 is a great move: the only good one here.", review.Explain(2));
    }

    [Fact]
    public void AGoodSacrificeIsBrilliant()
    {
        const string fen = "r1bq1rk1/pppn1ppp/4p3/3pP3/1b1P4/2NB1N2/PPP2PPP/R2QK2R w KQ - 0 1";
        var before = Position.FromFen(fen);
        var bxh7 = before.ParseSan("Bxh7+")!.Value;
        Assert.True(GameReview.IsSacrifice(before, bxh7, before.Play(bxh7)));

        var nf3 = Position.Initial.ParseSan("Nf3")!.Value;
        Assert.False(GameReview.IsSacrifice(Position.Initial, nf3, Position.Initial.Play(nf3)));

        var game = FromSan("Bxh7+", fen);
        var review = Review(game, Cp(150, "d3h7"), Cp(160));
        Assert.Equal(MoveLabel.Brilliant, review.Label(0));

        // Morphy's 16.Qb8+ in the Opera Game: the game was already won, but the queen sacrifice is the way to mate.
        var opera = FromSan("e4 e5 Nf3 d6 d4 Bg4 dxe5 Bxf3 Qxf3 dxe5 Bc4 Nf6 Qb3 Qe7 Nc3 c6 Bg5 b5 Nxb5 cxb5 Bxb5+ Nbd7 O-O-O Rd8 Rxd7 Rxd7 Rd1 Qe6 Bxd7+ Nxd7 Qb8+ Nxb8 Rd8#");
        var evals = new PositionEval?[opera.PlyCount + 1];
        evals[30] = new PositionEval(EngineScore.MateIn(2), "b3b8", EngineScore.Centipawns(900), []);
        evals[31] = Mate(1, "d1d8");
        Assert.Equal(MoveLabel.Brilliant, Review(opera, evals).Label(30));

        // The same sacrifice when it doesn't work is just a blunder.
        var bad = Review(FromSan("Bxh7+", fen), Cp(150, "e1g1"), Cp(-250));
        Assert.Equal(MoveLabel.Blunder, bad.Label(0));
    }

    [Fact]
    public void ReviewKnowsWhenTheGameChanged()
    {
        var game = FromSan("e4 e5 Nf3");
        var review = new GameReview(game);
        Assert.Equal(3, review.MatchingPlies(game));
        game.TruncateTo(2);
        game.TryPlaySan("Bc4");
        Assert.Equal(2, review.MatchingPlies(game));
        Assert.Equal(0.0, review.Progress);
    }

    [Fact]
    public void ParsesEngineOutputFromWhitesPointOfView()
    {
        var line = UciEngine.ParseInfo("info depth 20 seldepth 31 multipv 2 score cp -35 nodes 1000 nps 1 pv e7e5 g1f3", Color.Black);
        Assert.NotNull(line);
        Assert.Equal(2, line!.Rank);
        Assert.Equal(20, line.Depth);
        Assert.Equal(35, line.Score.Cp);
        Assert.Equal(["e7e5", "g1f3"], line.Pv);

        var mate = UciEngine.ParseInfo("info depth 9 score mate 3 pv h5f7", Color.White);
        Assert.Equal(3, mate!.Score.Mate);
        Assert.Equal(-3, UciEngine.ParseInfo("info depth 9 score mate 3 pv h5f7", Color.Black)!.Score.Mate);
        Assert.Null(UciEngine.ParseInfo("info string NNUE evaluation using nn-1.nnue", Color.White));
        Assert.Null(UciEngine.ParseInfo("info depth 1 currmove e2e4 currmovenumber 1", Color.White));
    }

    /// <summary>Runs the real Stockfish if it's in the repo's engine folder (see engine/README.md).</summary>
    [Fact]
    public async Task StockfishFindsMateInOne()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "NativeLichess.slnx"))) dir = Path.GetDirectoryName(dir);
        string path = Path.Combine(dir ?? "", "engine", "stockfish.exe");
        if (!File.Exists(path)) return;

        await using var engine = await UciEngine.StartAsync(path, threads: 1, hashMb: 16);
        Assert.Contains("Stockfish", engine.Name);
        var position = FromSan("e4 e5 Qh5 Nc6 Bc4 Nf6").Current;
        var result = await engine.AnalyseAsync(position, 200, multiPv: 2);
        Assert.Equal("h5f7", result.BestMove);
        Assert.Equal(1, result.Lines[0].Score.Mate);
        Assert.Equal(2, result.Lines.Count);

        // Cancelling stops the search.
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.AnalyseAsync(Position.Initial, 10_000, 1, cts.Token));
        var after = await engine.AnalyseAsync(Position.Initial, 50);
        Assert.NotNull(after.BestMove);
    }
}
